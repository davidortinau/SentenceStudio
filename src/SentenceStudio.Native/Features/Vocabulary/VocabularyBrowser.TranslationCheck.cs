using Microsoft.Extensions.Logging;
using SentenceStudio.Services;

namespace SentenceStudio.Native.Features.Vocabulary;

/// <summary>How the last translation check of the open word ended.</summary>
internal enum VocabularyTranslationCheckOutcome { None, Accurate, Suggestion, Failed }

/// <summary>
/// The word editor's Check Translation (issue 495): whether a check runs, and the last result
/// with the terms and the language it was asked about (the learner may have typed since, so
/// the result names them itself), the suggested translation and the AI's one-sentence reason.
/// </summary>
internal sealed record VocabularyTranslationCheckState(
    bool Checking, VocabularyTranslationCheckOutcome Outcome,
    string CheckedTarget, string CheckedNative, string? Suggestion, string? Explanation,
    string CheckedLanguage)
{
    internal static VocabularyTranslationCheckState Empty { get; } =
        new(false, VocabularyTranslationCheckOutcome.None, string.Empty, string.Empty, null, null,
            string.Empty);

    /// <summary>The language a check names for a draft: the word's own, Korean when it has none.</summary>
    internal static string LanguageOf(NativeVocabularyEditDraft draft) =>
        string.IsNullOrWhiteSpace(draft.Language) ? "Korean" : draft.Language.Trim();

    /// <summary>
    /// The suggestion is for the entry the editor shows now: its target term and language are
    /// still the ones that were checked. After either changes (while the check ran or since),
    /// the result stays to read but cannot be put on the other term.
    /// </summary>
    internal bool SuggestionAppliesTo(NativeVocabularyEditDraft? draft) =>
        Outcome is VocabularyTranslationCheckOutcome.Suggestion && Suggestion is not null
        && draft is not null
        && string.Equals(CheckedTarget, (draft.TargetTerm ?? string.Empty).Trim(), StringComparison.Ordinal)
        && string.Equals(CheckedLanguage, LanguageOf(draft), StringComparison.Ordinal);

    internal bool IsError => Outcome is VocabularyTranslationCheckOutcome.Failed;

    /// <summary>
    /// The result in words, shared by the heads so they cannot drift; null when there is none.
    /// The verdict is in the words, never in colour alone.
    /// </summary>
    internal string? Message(Func<string, string> text) => Outcome switch
    {
        VocabularyTranslationCheckOutcome.Accurate => string.Format(
            System.Globalization.CultureInfo.CurrentCulture,
            text("VocabWordEdit_TranslationLooksRight"), CheckedNative, CheckedTarget),
        VocabularyTranslationCheckOutcome.Suggestion => string.Format(
            System.Globalization.CultureInfo.CurrentCulture,
            text("VocabWordEdit_TranslationSuggestion"), CheckedNative, CheckedTarget, Suggestion),
        VocabularyTranslationCheckOutcome.Failed => text("VocabWordEdit_CheckTranslationFailed"),
        _ => null
    };
}

internal partial class VocabularyBrowser
{
    private VocabularyTranslationCheckState _translationCheck = VocabularyTranslationCheckState.Empty;

    /// <summary>Both terms are there to check, the word exists, and nothing holds the editor.</summary>
    private bool CanCheckTranslationNow(out string owner, out string wordId) =>
        CanChangeExamples(out owner, out wordId) && !_translationCheck.Checking
        && _draft is { } draft && !string.IsNullOrWhiteSpace(draft.TargetTerm)
        && !string.IsNullOrWhiteSpace(draft.NativeTerm);

    /// <summary>
    /// Asks whether the Native Language Term translates the Target Language Term, as the editor
    /// shows them now (typed or stored), in the word's language (Korean when it has none); the
    /// store names the learner's own language from the owner's profile. Nothing is saved. No
    /// usable reply, or a failure, says so.
    /// </summary>
    internal async Task CheckTranslationAsync()
    {
        if (!CanCheckTranslationNow(out var owner, out var wordId) || _draft is not { } draft)
            return;
        var generation = Volatile.Read(ref _formGeneration);
        var target = draft.TargetTerm.Trim();
        var native = draft.NativeTerm.Trim();
        var targetLanguage = VocabularyTranslationCheckState.LanguageOf(draft);
        _translationCheck = VocabularyTranslationCheckState.Empty with { Checking = true };
        Notify(VocabularyChanges.TranslationCheck);
        VocabularyTranslationCheckResult? result = null;
        try
        {
            result = await OffUiAsync(() => _store.CheckOwnedTranslationAsync(
                owner, target, native, targetLanguage, _lifetimeToken));
        }
        catch (OperationCanceledException) when (_disposed)
        {
            return;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Native translation check failed.");
        }
        if (!IsSameOpenWord(generation, wordId))
            return;
        _translationCheck = VocabularyTranslationCheckState.Empty;
        if (!TryOwner(out _))
            return;
        _translationCheck = result switch
        {
            null => _translationCheck with { Outcome = VocabularyTranslationCheckOutcome.Failed },
            { IsAccurate: true } => new(false, VocabularyTranslationCheckOutcome.Accurate,
                target, native, null, result.Explanation, targetLanguage),
            _ => new(false, VocabularyTranslationCheckOutcome.Suggestion,
                target, native, result.SuggestedTranslation, result.Explanation, targetLanguage)
        };
        Notify(VocabularyChanges.TranslationCheck);
    }

    /// <summary>
    /// Puts the suggested translation in the Native Language Term field, as if typed: the
    /// word's own Save stores it, and leaving without saving keeps the old one. Only for the
    /// entry that was checked: a suggestion for another target term or language is not applied.
    /// </summary>
    internal void UseSuggestedTranslation()
    {
        if (_translationCheck is not { Outcome: VocabularyTranslationCheckOutcome.Suggestion,
                Suggestion: { } suggestion }
            || !CanChangeExamples(out _, out _) || _draft is not { } draft
            || !_translationCheck.SuggestionAppliesTo(draft))
            return;
        _draft = draft with { NativeTerm = suggestion };
        _editErrorKey = null;
        _translationCheck = VocabularyTranslationCheckState.Empty;
        // The field does not show the new text until its card is drawn again.
        Notify(VocabularyChanges.DraftText | VocabularyChanges.TranslationCheck);
    }

    /// <summary>A word opened, or the editor closed: nothing of the last word's check stays.</summary>
    private void ResetTranslationCheck() =>
        _translationCheck = VocabularyTranslationCheckState.Empty;
}
