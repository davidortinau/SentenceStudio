using System.Globalization;
using SentenceStudio.Services;
using SentenceStudio.Services.DTOs;

namespace SentenceStudio.WebUI.Services;

/// <summary>How the last translation check of the open word ended.</summary>
public enum WordEditTranslationCheckOutcome { None, Accurate, Suggestion, Failed }

/// <summary>
/// The web word editor's Check Translation (issue 508), the counterpart of the native editor's
/// (issue 495). It asks with <see cref="VocabularyTranslationCheck.BuildPrompt"/> and reads the
/// reply with <see cref="VocabularyTranslationCheck.ToResult"/>, so every client asks and
/// decides the same way. It writes nothing: a suggestion reaches the page's native term field
/// only through <see cref="TryUseSuggestion"/>, and the word's own Save stores it.
/// </summary>
public sealed class WordEditTranslationCheck
{
    private readonly Func<string, Task<TranslationCheckDto?>> _sendPrompt;

    public WordEditTranslationCheck(Func<string, Task<TranslationCheckDto?>> sendPrompt) =>
        _sendPrompt = sendPrompt ?? throw new ArgumentNullException(nameof(sendPrompt));

    public bool Checking { get; private set; }
    public WordEditTranslationCheckOutcome Outcome { get; private set; }
    public string CheckedTarget { get; private set; } = string.Empty;
    public string CheckedNative { get; private set; } = string.Empty;
    public string CheckedLanguage { get; private set; } = string.Empty;
    public string? Suggestion { get; private set; }
    public string? Explanation { get; private set; }

    /// <summary>The language a check names for a word: its own, Korean when it has none.</summary>
    public static string LanguageOf(string? wordLanguage) =>
        string.IsNullOrWhiteSpace(wordLanguage) ? "Korean" : wordLanguage.Trim();

    public static bool CanCheck(string? targetTerm, string? nativeTerm) =>
        !string.IsNullOrWhiteSpace(targetTerm) && !string.IsNullOrWhiteSpace(nativeTerm);

    /// <summary>
    /// Asks whether <paramref name="nativeTerm"/> translates <paramref name="targetTerm"/>. No
    /// usable reply, or a failure anywhere (the learner's language lookup included), ends as
    /// <see cref="WordEditTranslationCheckOutcome.Failed"/>, and the check can be run again.
    /// </summary>
    public Task CheckAsync(
        string targetTerm, string nativeTerm, string? wordLanguage, string? learnerLanguage,
        Func<Exception, Task>? onFailure = null) =>
        CheckAsync(targetTerm, nativeTerm, wordLanguage, () => Task.FromResult(learnerLanguage), onFailure);

    /// <summary>
    /// As above, looking up the learner's language inside the check. <see cref="Checking"/> is
    /// set before the first await, so a page that renders when its handler first yields shows
    /// the check as busy for the lookup and the AI request alike.
    /// </summary>
    public async Task CheckAsync(
        string targetTerm, string nativeTerm, string? wordLanguage, Func<Task<string?>> learnerLanguage,
        Func<Exception, Task>? onFailure = null)
    {
        ArgumentNullException.ThrowIfNull(learnerLanguage);
        if (Checking || !CanCheck(targetTerm, nativeTerm))
            return;
        var target = targetTerm.Trim();
        var native = nativeTerm.Trim();
        var language = LanguageOf(wordLanguage);
        Reset();
        Checking = true;
        VocabularyTranslationCheckResult? result = null;
        try
        {
            var learner = await learnerLanguage();
            var prompt = VocabularyTranslationCheck.BuildPrompt(
                target, native, language,
                string.IsNullOrWhiteSpace(learner) ? "English" : learner.Trim());
            result = VocabularyTranslationCheck.ToResult(await _sendPrompt(prompt), native);
        }
        catch (Exception ex)
        {
            if (onFailure is not null)
                await onFailure(ex);
        }
        Checking = false;
        CheckedTarget = target;
        CheckedNative = native;
        CheckedLanguage = language;
        Explanation = result?.Explanation;
        (Outcome, Suggestion) = result switch
        {
            null => (WordEditTranslationCheckOutcome.Failed, null),
            { IsAccurate: true } => (WordEditTranslationCheckOutcome.Accurate, null),
            _ => (WordEditTranslationCheckOutcome.Suggestion, result.SuggestedTranslation)
        };
    }

    /// <summary>
    /// The suggestion is for the entry the editor shows now: its target term and language are
    /// still the ones that were checked. After either changes the result stays to read but
    /// cannot be put on the other term.
    /// </summary>
    public bool SuggestionAppliesTo(string? targetTerm, string? wordLanguage) =>
        Outcome is WordEditTranslationCheckOutcome.Suggestion && Suggestion is not null
        && string.Equals(CheckedTarget, (targetTerm ?? string.Empty).Trim(), StringComparison.Ordinal)
        && string.Equals(CheckedLanguage, LanguageOf(wordLanguage), StringComparison.Ordinal);

    /// <summary>
    /// The suggestion for the native term field, which the learner saves with the word; null
    /// (and nothing changes) when there is none for this entry.
    /// </summary>
    public string? TryUseSuggestion(string? targetTerm, string? wordLanguage)
    {
        if (!SuggestionAppliesTo(targetTerm, wordLanguage))
            return null;
        var suggestion = Suggestion;
        Reset();
        return suggestion;
    }

    public void Reset()
    {
        Checking = false;
        Outcome = WordEditTranslationCheckOutcome.None;
        CheckedTarget = CheckedNative = CheckedLanguage = string.Empty;
        Suggestion = Explanation = null;
    }

    public bool IsError => Outcome is WordEditTranslationCheckOutcome.Failed;

    /// <summary>The verdict in words, never in colour alone; null when there is no result.</summary>
    public string? Message(Func<string, string> text) => Outcome switch
    {
        WordEditTranslationCheckOutcome.Accurate => string.Format(CultureInfo.CurrentCulture,
            text("VocabWordEdit_TranslationLooksRight"), CheckedNative, CheckedTarget),
        WordEditTranslationCheckOutcome.Suggestion => string.Format(CultureInfo.CurrentCulture,
            text("VocabWordEdit_TranslationSuggestion"), CheckedNative, CheckedTarget, Suggestion),
        WordEditTranslationCheckOutcome.Failed => text("VocabWordEdit_CheckTranslationFailed"),
        _ => null
    };
}
