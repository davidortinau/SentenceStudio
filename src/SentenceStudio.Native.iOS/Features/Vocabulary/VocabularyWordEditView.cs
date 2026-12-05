using System.Globalization;
using Microsoft.SwiftUI;
using SentenceStudio.Common;
using SentenceStudio.Data;
using SentenceStudio.Native;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Shared.Models;
using Views = Microsoft.SwiftUI.SwiftUI;

namespace SentenceStudio.Native.iOS.Features.Vocabulary;

internal sealed record VocabularyEditActions(
    Action<string, string> Change,
    Action<string, bool> ToggleResource,
    Action Save, Action Cancel, Action Retry, Action PlayAudio,
    Action<SwiftView> RegisterSave,
    Action FindDuplicates, Action RequestDelete,
    VocabularyExampleActions Examples,
    Action<VocabularyEditSection, SwiftView>? RegisterSection = null,
    Action<VocabularyLearnerAction>? Mark = null,
    Action? Discard = null,
    Action? CheckTranslation = null,
    Action? UseSuggestedTranslation = null,
    Action<SwiftView>? RegisterCheckTranslation = null,
    Action<SwiftView?>? RegisterUseSuggestedTranslation = null);

/// <summary>Source ReferenceSentencesSection's actions (a sentence by its ID, a suggestion by its key).</summary>
internal sealed record VocabularyExampleActions(
    Action<VocabularyExampleField, string> ChangeNew, Action<SpeechRegister> SetNewRegister,
    Action Add, Action Generate,
    Action<string, VocabularyExampleField, string> ChangeSuggestion, Action<string> Keep,
    Action<string> Discard,
    Action<string> StartEdit, Action<VocabularyExampleField, string> ChangeEdit,
    Action<SpeechRegister> SetEditRegister, Action SaveEdit, Action CancelEdit,
    Action<string> ToggleCore, Action<string> ToggleFlag, Action<string> Delete,
    Action<string, SwiftView>? RegisterButton = null);

/// <summary>
/// The parts of the editor the coordinator changes in place: the Reference Sentences and
/// Resource Associations cards (each in its own slot, so the page keeps its scroll), the
/// encoding label, which counts the sentences, and the Vocabulary Terms card, which shows the
/// translation check.
/// </summary>
internal enum VocabularyEditSection { Examples, Resources, EncodingLabel, Progress, Terms }

internal static partial class VocabularyWordEditView
{
    internal static SwiftView Page(
        VocabularyBrowserEdit state, SourceUiStyle style,
        Func<string, string> text, VocabularyEditActions actions)
    {
        // Captain 2026-11-13: the native form pattern (departure 84), as the Resource form.
        var notices = new List<SwiftView>();
        var fields = new List<SwiftView>();
        if (state.Loading)
            notices.Add(Views.IndeterminateProgress(text("Common_Loading"))
                .WithAccessibilityIdentifier("native.vocabulary.edit.status"));
        if (state.ErrorKey is { } error)
            notices.Add(NativeForm.Notice(style, text(error), "native.vocabulary.edit.error",
                error: true));
        // "Save or undo your changes": both actions sit under the message, since beside the
        // list the editor has no Back to undo with ("There is no save or
        // cancel button to do this").
        if (state.ErrorKey == VocabularyBrowser.SaveBeforeOpeningAnotherKey
            && state is { Detail: not null, Draft: not null, Creating: false })
        {
            var saveNow = NativeForm.Action(style, Views.Button(
                    Views.Label(text("Common_Save"), "checkmark.circle"), actions.Save)
                .WithAccessibilityIdentifier("native.vocabulary.edit.unsaved.save"));
            saveNow.IsEnabled = state.CanSave;
            notices.Add(saveNow);
            if (actions.Discard is { } discard)
            {
                var undo = NativeForm.Action(style, Views.Button(
                        Views.Label(text("VocabWordEdit_DiscardChanges"), "arrow.uturn.backward"), discard)
                    .WithButtonRole(SwiftButtonRole.Destructive)
                    .WithAccessibilityIdentifier("native.vocabulary.edit.unsaved.discard"));
                undo.IsEnabled = !state.Saving && !state.Deleting;
                notices.Add(undo);
            }
        }
        if (state.DeleteError is { } deleteError)
            notices.Add(NativeForm.Notice(style, deleteError,
                "native.vocabulary.edit.delete.error", error: true));
        if (state.Detail is null || state.Draft is null)
        {
            if (!state.Loading)
                notices.Add(NativeForm.Action(style, Views.Button(text("Common_Retry"), actions.Retry)
                    .WithAccessibilityIdentifier("native.vocabulary.edit.retry")));
            notices.Add(NativeForm.Action(style, Views.Button(text("Common_Cancel"), actions.Cancel)
                .WithAccessibilityIdentifier("native.vocabulary.edit.cancel")));
            return PageContent([Views.Section(string.Empty, notices.ToArray())], style);
        }

        var detail = state.Detail;
        var draft = state.Draft;
        // Source VocabularyWordEdit add mode: Add (not Save), and no Find Duplicates, encoding
        // strength, sentences, progress, history or More menu until the word exists.
        var creating = state.Creating;
        var saveKey = creating ? "Common_Add" : "Common_Save";
        if (state.Saving)
            notices.Add(Views.IndeterminateProgress(text(saveKey))
                .WithAccessibilityIdentifier("native.vocabulary.edit.saving"));
        // The system dialog closes once Delete is chosen; this row shows the delete running.
        if (state.Deleting)
            notices.Add(Views.IndeterminateProgress(text("Common_Delete"))
                .WithAccessibilityIdentifier("native.vocabulary.edit.deleting"));
        if (notices.Count > 0)
            fields.Add(Views.Section(string.Empty, notices.ToArray()));

        fields.Add(Section(VocabularyEditSection.Terms,
            TermsCard(state, style, text, actions), actions));
        fields.AddRange(EncodingCard(detail, state, style, text, actions));
        // Source: Reference Sentences for an existing word.
        if (!creating)
            fields.Add(Section(VocabularyEditSection.Examples,
                ExamplesCard(state, style, text, actions.Examples), actions));
        if (draft.LexicalUnitType is LexicalUnitType.Phrase or LexicalUnitType.Sentence
            || detail.HasConstituentLinks)
        {
            var constituents = new List<SwiftView>();
            if (detail.HasConstituentLinks)
                constituents.Add(style.Text(Views.Text(
                        text("NativeVocabulary_ConstituentsLocked")),
                        SourceTextRole.Body2, SourceTextTone.Secondary)
                    .WithAccessibilityIdentifier(
                        "native.vocabulary.edit.constituents.warning"));
            if (detail.Constituents.Count == 0)
                constituents.Add(style.Text(Views.Text(
                        text("NativeVocabulary_NoConstituents")),
                        SourceTextRole.Body2, SourceTextTone.Secondary));
            else
                constituents.AddRange(detail.Constituents.Select(constituent =>
                    style.Text(Views.Text(
                            $"{constituent.TargetTerm} · {constituent.NativeTerm}"),
                            SourceTextRole.Body2)
                        .WithAccessibilityIdentifier(
                            $"native.vocabulary.edit.constituent.{constituent.Id}")));
            fields.Add(Card(style, "NativeVocabulary_Constituents", text,
                constituents.ToArray()));
        }
        if (!creating)
        {
            fields.Add(Section(VocabularyEditSection.Progress,
                ProgressCard(detail, state, style, text, actions), actions));
            fields.Add(HistoryCard(detail, style, text));
        }
        fields.Add(Section(VocabularyEditSection.Resources,
            ResourceCard(detail, state, style, text, actions), actions));
        // The toolbar Delete is disabled for a word the server would keep; this says why.
        if (!creating && VocabularyWordCommands.DeleteBlockedReason(detail, text) is { } deleteBlocked)
            fields.Add(Views.Section(string.Empty, style.Text(Views.Text(deleteBlocked),
                    SourceTextRole.Small, SourceTextTone.Secondary)
                .WithAccessibilityIdentifier("native.vocabulary.edit.delete.blocked")));
        // Captain 2026-11-10: one Save, the toolbar's primary action at every width, as plain
        // toolbar text (no filled button, no second Save in the More menu, none at the bottom).
        // Back leaves without saving, as the source's Cancel did.
        var save = Views.Button(text(saveKey), actions.Save)
            .WithAccessibilityIdentifier("native.vocabulary.edit.save");
        save.IsEnabled = state.CanSave;
        // VocabularyCoordinator.UpdateSaveButtons follows typing (one enable rule).
        actions.RegisterSave(save);
        if (creating)
            return Views.Toolbar(PageContent(fields, style), save)
                .WithAccessibilityIdentifier("native.vocabulary.edit.page");
        // Captain 2026-11-13 (the Skill and Resource editors, for every editor): Delete is a
        // trash icon beside Save, not in a More menu; Find Duplicates is the terms' row.
        var delete = Views.Button(Views.Label(text("Common_Delete"), "trash"),
                actions.RequestDelete)
            .WithAccessibilityIdentifier("native.vocabulary.edit.delete.request");
        delete.IsEnabled = state.CanDelete;
        // Save last: the trailing place of a confirming action.
        return Views.Toolbar(PageContent(fields, style), delete, save)
            .WithAccessibilityIdentifier("native.vocabulary.edit.page");
    }

    /// <summary>
    /// The Vocabulary Terms card: the two terms, then for an existing word Find Duplicates
    /// (source: in the card's header; in the Form a row after the terms it checks) and Check
    /// Translation (issue 495) with its result and the suggestion to use.
    /// </summary>
    internal static SwiftView TermsCard(
        VocabularyBrowserEdit state, SourceUiStyle style, Func<string, string> text,
        VocabularyEditActions actions)
    {
        var draft = state.Draft!;
        var rows = new List<SwiftView>
        {
            TargetField(state, style, text, actions),
            TextField("VocabWordEdit_NativeLanguageTerm",
                "VocabWordEdit_NativePlaceholder", "native.vocabulary.edit.native",
                draft.NativeTerm, nameof(draft.NativeTerm), state, style, text, actions)
        };
        rows.AddRange(TermsActionRows(state, style, text, actions));
        return Views.Section(text("VocabWordEdit_VocabularyTerms"), rows.ToArray());
    }

    /// <summary>The terms card's rows after its two term fields.</summary>
    private static IEnumerable<SwiftView> TermsActionRows(
        VocabularyBrowserEdit state, SourceUiStyle style, Func<string, string> text,
        VocabularyEditActions actions)
    {
        if (state.Creating)
            yield break;
        var findDuplicates = NativeForm.Action(style, Views.Button(Views.Label(
                    text("VocabWordEdit_FindDuplicates"), "doc.on.doc"), actions.FindDuplicates)
            .WithAccessibilityIdentifier("native.vocabulary.edit.duplicates"));
        findDuplicates.IsEnabled = state.CanFindDuplicates;
        yield return findDuplicates;
        if (actions.CheckTranslation is { } check)
            foreach (var row in TranslationCheckRows(state, style, text, check, actions))
                yield return row;
    }

    /// <summary>
    /// Draws the terms card's rows after its two term fields again in the mounted card, and
    /// leaves the fields themselves in place: a field that is replaced is a new SwiftUI view and
    /// loses the keyboard and the cursor, which a Check Translation result arriving while the
    /// learner types would otherwise take. A field whose text is not the draft's (Use Suggested
    /// Translation changed the draft) is set to it; typed text already is the draft, so it is
    /// not written again.
    /// </summary>
    internal static void RefillTermsActions(
        SwiftView slot, VocabularyBrowserEdit state, SourceUiStyle style,
        Func<string, string> text, VocabularyEditActions actions)
    {
        ShowDraftTerm(slot, "native.vocabulary.edit.target", state.Draft!.TargetTerm);
        ShowDraftTerm(slot, "native.vocabulary.edit.native", state.Draft.NativeTerm);
        while (slot.Children.Count > TermFieldCount)
        {
            var previous = slot.Children[TermFieldCount];
            slot.RemoveAt(TermFieldCount);
            previous.Dispose();
        }
        foreach (var row in TermsActionRows(state, style, text, actions))
            slot.Add(row);
    }

    private static void ShowDraftTerm(SwiftView slot, string id, string term)
    {
        if (FindInput(slot, id) is { } input
            && !string.Equals(input.Text, term, StringComparison.Ordinal))
            input.Text = term;
    }

    private static SwiftView? FindInput(SwiftView view, string id) =>
        view.AccessibilityIdentifier == id
            ? view
            : view.Children.Select(child => FindInput(child, id)).FirstOrDefault(found => found is not null);

    /// <summary>The target and native term fields, the first rows of the terms card.</summary>
    private const int TermFieldCount = 2;

    /// <summary>
    /// Check Translation, its result in words (the terms it checked, the verdict, the
    /// suggestion), the AI's reason, and Use Suggested Translation, which fills the field.
    /// </summary>
    private static IEnumerable<SwiftView> TranslationCheckRows(
        VocabularyBrowserEdit state, SourceUiStyle style, Func<string, string> text,
        Action check, VocabularyEditActions actions)
    {
        var useSuggestion = actions.UseSuggestedTranslation;
        var result = state.TranslationCheck ?? VocabularyTranslationCheckState.Empty;
        var nameKey = result.Checking
            ? "VocabWordEdit_CheckingTranslation" : "VocabWordEdit_CheckTranslation";
        var label = result.Checking
            ? Views.HStack(Views.IndeterminateProgress(text(nameKey)), Views.Text(text(nameKey)))
            : Views.Label(text(nameKey), "checkmark.seal");
        if (result.Checking)
            label.Spacing = SourceUiLayout.ItemGap;
        // One accessible name: the spinner and the text would otherwise both be read.
        var button = NativeForm.Action(style, Views.Button(label, check)
            .WithAccessibilityLabel(text(nameKey))
            .WithAccessibilityIdentifier("native.vocabulary.edit.translation.check"));
        button.IsEnabled = state.CanCheckTranslation;
        // It needs both terms: VocabularyCoordinator follows typing (as it does for Save).
        actions.RegisterCheckTranslation?.Invoke(button);
        yield return button;
        var offersSuggestion = result.Outcome == VocabularyTranslationCheckOutcome.Suggestion
            && useSuggestion is not null;
        // No Use row drawn: the coordinator forgets the last one.
        if (!offersSuggestion)
            actions.RegisterUseSuggestedTranslation?.Invoke(null);
        if (result.Message(text) is not { } message)
            yield break;
        yield return NativeForm.Notice(style, message,
                "native.vocabulary.edit.translation.result", result.IsError)
            .WithAccessibilityAnnouncement(message);
        if (result.Explanation is { } explanation)
            yield return style.Text(Views.Text(explanation),
                    SourceTextRole.Body2, SourceTextTone.Secondary)
                .WithAccessibilityIdentifier("native.vocabulary.edit.translation.explanation");
        if (offersSuggestion)
        {
            var use = NativeForm.Action(style, text("VocabWordEdit_UseSuggestedTranslation"),
                "arrow.down.doc", useSuggestion!, "native.vocabulary.edit.translation.use");
            // Only for the target term and language that were checked: VocabularyCoordinator
            // follows typing, so a suggestion for another term cannot be put on this one.
            use.IsEnabled = state.CanUseSuggestedTranslation;
            actions.RegisterUseSuggestedTranslation?.Invoke(use);
            yield return use;
        }
    }

    /// <summary>A card's Section, which the coordinator refills in place when only it changed.</summary>
    private static SwiftView Section(
        VocabularyEditSection section, SwiftView card, VocabularyEditActions actions)
    {
        actions.RegisterSection?.Invoke(section, card);
        return card;
    }

    private static SwiftView PageContent(
        List<SwiftView> sections, SourceUiStyle style) =>
        NativeForm.Page(style, sections, "native.vocabulary.edit.scroll",
            "native.vocabulary.edit.screen");

    private static SwiftView Card(
        SourceUiStyle style, string titleKey, Func<string, string> text,
        params SwiftView[] content) =>
        CardWithHeaderAction(style, titleKey, text, headerAction: null, content);

    // Not a Card overload: with a SwiftView? parameter first, Card(style, key, text, row, ...)
    // would bind its first row as the header action.
    /// <summary>A Section headed with the card's title; its action (if any) is the last row.</summary>
    private static SwiftView CardWithHeaderAction(
        SourceUiStyle style, string titleKey, Func<string, string> text,
        SwiftView? headerAction, params SwiftView[] content) =>
        Views.Section(text(titleKey), headerAction is null ? content : [.. content, headerAction]);

    private static SwiftView TargetField(
        VocabularyBrowserEdit state, SourceUiStyle style,
        Func<string, string> text, VocabularyEditActions actions)
    {
        var draft = state.Draft!;
        var field = Views.TextField(
                text("VocabWordEdit_TargetPlaceholder"),
                draft.TargetTerm,
                value => actions.Change(nameof(draft.TargetTerm), value))
            .WithAccessibilityLabel(text("VocabWordEdit_TargetLanguageTerm"))
            .WithAccessibilityIdentifier("native.vocabulary.edit.target");
        field.IsEnabled = !state.Saving;
        var play = Views.Button(Views.Image(
                    state.PlayingAudio ? "speaker.wave.3.fill" : "speaker.wave.2"),
                actions.PlayAudio)
            // Its own target: an automatic-style button would make the whole Form row play.
            .WithButtonStyle(SwiftButtonStyle.Plain)
            .WithForegroundColor(style.Appearance.PrimaryText.Light, style.Appearance.PrimaryText.Dark)
            .WithAccessibilityLabel(text("VocabWordEdit_PlayAudio"))
            .WithAccessibilityIdentifier("native.vocabulary.edit.audio");
        play.IsEnabled = !state.PlayingAudio && !state.Saving
            && !string.IsNullOrWhiteSpace(draft.TargetTerm);
        var row = Views.HStack(field, play);
        row.Spacing = SourceUiLayout.ItemGap;
        return Views.LabeledContent(text("VocabWordEdit_TargetLanguageTerm"), row)
            .WithAccessibilityIdentifier("native.vocabulary.edit.target.field");
    }

    private static SwiftView TextField(
        string titleKey, string placeholderKey, string id, string value,
        string property, VocabularyBrowserEdit state, SourceUiStyle style,
        Func<string, string> text, VocabularyEditActions actions)
    {
        var field = NativeForm.Field(text(titleKey), value, id,
            changed => actions.Change(property, changed), text(placeholderKey));
        field.IsEnabled = !state.Saving;
        return field;
    }

    private static IEnumerable<SwiftView> EncodingCard(
        NativeVocabularyDetail detail, VocabularyBrowserEdit state,
        SourceUiStyle style, Func<string, string> text,
        VocabularyEditActions actions)
    {
        var draft = state.Draft!;
        var fields = new List<SwiftView>();
        // Source: the strength of an existing word (a new one has no sentences to count), as a
        // value row: the label beside Basic, Good or Strong. The coordinator updates the value
        // in place as sentences are added or removed.
        if (!state.Creating)
        {
            var strength = Views.Text(EncodingText(detail.Word.EncodingLabel, text));
            actions.RegisterSection?.Invoke(VocabularyEditSection.EncodingLabel, strength);
            fields.Add(Views.LabeledContent(EncodingLabelText(text), strength)
                .WithAccessibilityIdentifier("native.vocabulary.edit.encoding"));
        }
        fields.Add(TextField("VocabWordEdit_Lemma",
            "VocabWordEdit_LemmaPlaceholder", "native.vocabulary.edit.lemma",
            draft.Lemma ?? string.Empty, nameof(draft.Lemma),
            state, style, text, actions));
        var languages = new[] { string.Empty }.Concat(Constants.Languages)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var selectedLanguage = Array.FindIndex(languages, value =>
            value.Equals(draft.Language ?? string.Empty,
                StringComparison.OrdinalIgnoreCase));
        if (selectedLanguage < 0)
            selectedLanguage = 0;
        var language = NativeForm.Choice(style, text("VocabWordEdit_Language"),
            languages.Select(value => value.Length == 0
                ? text("VocabWordEdit_NotSet") : value).ToArray(),
            selectedLanguage, "native.vocabulary.edit.language",
            index => actions.Change(nameof(draft.Language),
                languages[Math.Clamp(index, 0, languages.Length - 1)]));
        language.IsEnabled = !state.Saving;
        fields.Add(language);

        var types = draft.LexicalUnitType is LexicalUnitType.Unknown
                or LexicalUnitType.Idiom
            ? new[] { draft.LexicalUnitType, LexicalUnitType.Word,
                LexicalUnitType.Phrase, LexicalUnitType.Sentence }
            : new[] { LexicalUnitType.Word, LexicalUnitType.Phrase,
                LexicalUnitType.Sentence };
        var type = NativeForm.Choice(style, text("NativeResources_TypeFilter"),
                types.Select(value => text(value switch {
                    LexicalUnitType.Phrase => "Vocabulary_FilterTypePhrase",
                    LexicalUnitType.Sentence => "Vocabulary_FilterTypeSentence",
                    LexicalUnitType.Unknown => "VocabWordEdit_Unknown",
                    LexicalUnitType.Idiom => "NativeResources_LexicalIdiom",
                    _ => "Vocabulary_FilterTypeWord"
                })).ToArray(),
                Array.IndexOf(types, draft.LexicalUnitType), "native.vocabulary.edit.type",
                index => actions.Change(nameof(draft.LexicalUnitType),
                    types[Math.Clamp(index, 0, types.Length - 1)].ToString()));
        type.IsEnabled = !state.Saving && !detail.HasConstituentLinks;
        fields.Add(type);
        fields.Add(TextField("VocabWordEdit_Tags",
            "VocabWordEdit_TagsPlaceholder", "native.vocabulary.edit.tags",
            draft.Tags ?? string.Empty, nameof(draft.Tags), state, style,
            text, actions));
        var mnemonic = NativeForm.Editor(style, text("VocabWordEdit_MnemonicStory"),
            draft.MnemonicText, "native.vocabulary.edit.mnemonic",
            value => actions.Change(nameof(draft.MnemonicText), value), rows: 4);
        mnemonic.IsEnabled = !state.Saving;
        var memory = new List<SwiftView> { mnemonic };
        memory.Add(TextField("VocabWordEdit_MnemonicImageUrl",
            "VocabWordEdit_MnemonicImageUrl",
            "native.vocabulary.edit.image.url", draft.MnemonicImageUri ?? string.Empty,
            nameof(draft.MnemonicImageUri), state, style, text, actions));
        if (state.Photo is { } photo)
            memory.Add(Views.ImageFromBytes(
                    photo.Bytes, text("VocabWordEdit_MnemonicAlt"), 120)
                .WithAccessibilityIdentifier("native.vocabulary.edit.image.preview"));
        return [
            Card(style, "VocabWordEdit_EncodingMemoryAids", text, fields.ToArray()),
            Views.Section(text("VocabWordEdit_MnemonicStory"), memory.ToArray())
        ];
    }

    /// <summary>The word's encoding strength (Basic, Good or Strong), the value of its row.</summary>
    internal static string EncodingText(string label, Func<string, string> text) =>
        text(VocabularyExampleText.EncodingKey(label));

    /// <summary>The row's label: the source's "Encoding Strength:" without the colon, which a
    /// label beside its value does not need.</summary>
    private static string EncodingLabelText(Func<string, string> text) =>
        text("VocabWordEdit_EncodingStrength").TrimEnd(':', ' ');

    internal static SwiftView ProgressCard(
        NativeVocabularyDetail detail, VocabularyBrowserEdit state, SourceUiStyle style,
        Func<string, string> text, VocabularyEditActions actions)
    {
        var progress = detail.Progress;
        var status = text(detail.Word.IsKnown ? "VocabWordEdit_Known"
            : detail.Word.Status switch {
            LearningStatus.Known => "VocabWordEdit_Known",
            LearningStatus.Learning => "VocabWordEdit_Learning",
            _ => "VocabWordEdit_Unknown"
        });
        // NextReviewDate is a UTC instant; "due now / tomorrow" is the learner's local day.
        var next = progress?.NextReviewDate?.ToLocalTime() is not { } review
            ? text("VocabWordEdit_NotScheduled")
            : review.Date <= DateTime.Now.Date
                ? text("VocabWordEdit_DueNow")
                : review.Date == DateTime.Now.Date.AddDays(1)
                    ? text("VocabWordEdit_Tomorrow")
                    : review.Date <= DateTime.Now.Date.AddDays(7)
                        ? string.Format(CultureInfo.CurrentCulture,
                            text("VocabWordEdit_DaysAway"),
                            (review.Date - DateTime.Now.Date).Days)
                        : review.ToString("MMM d", CultureInfo.CurrentCulture);
        var rows = new List<SwiftView> {
            // docs/known-words-plan.md: the status and, for a Known word, who decided it.
            Value("VocabWordEdit_Status", detail.KnownSource switch {
                    SentenceStudio.Services.VocabularyKnownSource.Learner =>
                        $"{status} · {text("VocabWordEdit_KnownMarked")}",
                    SentenceStudio.Services.VocabularyKnownSource.Practice =>
                        $"{status} · {text("VocabWordEdit_EarnedThrough")}",
                    _ => status
                },
                "native.vocabulary.edit.progress.status", style, text)
        };
        // Source "Details": one value row per measure (the native form pattern), or the
        // invitation to start practicing.
        if (progress is null)
            rows.Add(Value("VocabWordEdit_Details", text("VocabWordEdit_StartPracticing"),
                "native.vocabulary.edit.progress.details", style, text));
        else
        {
            rows.Add(Value("NativeVocabQuiz_Details_CurrentStreak",
                progress.CurrentStreak.ToString("F1", CultureInfo.CurrentCulture),
                "native.vocabulary.edit.progress.streak", style, text));
            rows.Add(Value("NativeVocabQuiz_Details_ProductionInStreak",
                $"{progress.ProductionInStreak}/2",
                "native.vocabulary.edit.progress.production", style, text));
            rows.Add(Value("NativeVocabQuiz_Details_MasteryScore",
                progress.MasteryScore.ToString("P0", CultureInfo.CurrentCulture),
                "native.vocabulary.edit.progress.mastery", style, text));
        }
        rows.Add(Value("VocabWordEdit_NextReview", next,
            "native.vocabulary.edit.progress.review", style, text));
        // Source status buttons: Practice Again for a Known word, Mark Known otherwise (in
        // Learner-led only), and Start Over once the word has practice or a status.
        if (actions.Mark is { } mark)
        {
            if (state.Marking)
                rows.Add(Views.IndeterminateProgress(text("VocabWordEdit_Status"))
                    .WithAccessibilityIdentifier("native.vocabulary.edit.marking"));
            void Add(VocabularyLearnerAction action, string id, string symbol)
            {
                var button = NativeForm.Action(style, Views.Button(Views.Label(
                            text(VocabularyBrowser.ActionKey(action)), symbol), () => mark(action))
                    .WithAccessibilityIdentifier(id));
                button.IsEnabled = state.CanMark;
                rows.Add(button);
            }
            if (detail.CanPracticeAgain)
                Add(VocabularyLearnerAction.PracticeAgain,
                    "native.vocabulary.edit.practice-again", "arrow.counterclockwise");
            else if (detail.CanMarkKnown)
                Add(VocabularyLearnerAction.MarkKnown,
                    "native.vocabulary.edit.mark-known", "checkmark.circle");
            if (detail.CanStartOver)
                Add(VocabularyLearnerAction.StartOver,
                    "native.vocabulary.edit.start-over", "arrow.uturn.backward");
        }
        return Card(style, "VocabWordEdit_LearningProgress", text, rows.ToArray());
    }

    private static SwiftView HistoryCard(
        NativeVocabularyDetail detail, SourceUiStyle style,
        Func<string, string> text)
    {
        if (detail.History.Count == 0)
            return Card(style, "VocabWordEdit_HistoryTitle", text,
                style.Text(Views.Text(text("VocabWordEdit_HistoryEmpty")),
                        SourceTextRole.Body2, SourceTextTone.Secondary)
                    .WithAccessibilityIdentifier(
                        "native.vocabulary.edit.history.empty"));
        var attempts = detail.History.Count(item => !item.IsPassive);
        var exposures = detail.History.Count - attempts;
        var items = new List<SwiftView> {
            style.Text(Views.Text(string.Format(CultureInfo.CurrentCulture,
                    text("VocabWordEdit_HistorySummary"), attempts, exposures)),
                    SourceTextRole.Caption1, SourceTextTone.Secondary)
                .WithAccessibilityIdentifier("native.vocabulary.edit.history.count")
        };
        items.AddRange(detail.History.Select(item =>
            style.Text(Views.Text(
                    $"{text(item.IsPassive ? "VocabWordEdit_HistoryExposure"
                        : item.WasCorrect ? "VocabWordEdit_HistoryCorrect"
                            : "VocabWordEdit_HistoryIncorrect")} · "
                    + $"{(item.Activity.Length == 0
                        ? text("VocabWordEdit_HistoryPractice") : item.Activity)} "
                    + $"· {item.LearnedAt.ToLocalTime().ToString("MMM d, yyyy", CultureInfo.CurrentCulture)}"
                    + (string.IsNullOrWhiteSpace(item.ResourceTitle)
                        ? string.Empty : $" · {item.ResourceTitle}")),
                    SourceTextRole.Body2,
                    item.IsPassive ? SourceTextTone.Secondary : SourceTextTone.Body)
                .WithAccessibilityIdentifier(
                    $"native.vocabulary.edit.history.{item.Id}")));
        return Card(style, "VocabWordEdit_HistoryTitle", text, items.ToArray());
    }

    /// <summary>
    /// Captain 2026-11-10: the word's own resources only, each with Remove, and Add to
    /// Resource listing the others (the source lists every resource with a checkbox). A smart
    /// resource fills itself, so it is shown but not removed or offered. Changes wait for Save.
    /// </summary>
    internal static SwiftView ResourceCard(
        NativeVocabularyDetail detail, VocabularyBrowserEdit state,
        SourceUiStyle style, Func<string, string> text,
        VocabularyEditActions actions)
    {
        if (state.Creating)
            return NewWordResourceCard(detail, state, style, text, actions);
        var selected = state.SelectedResources;
        var fields = new List<SwiftView> {
            style.Text(Views.Text(string.Format(CultureInfo.CurrentCulture,
                        text("VocabWordEdit_SelectedCount"), selected.Count)),
                    SourceTextRole.Body2, SourceTextTone.Secondary)
                .WithAccessibilityIdentifier("native.vocabulary.edit.resources.count")
        };
        if (detail.AvailableResources.Count == 0)
            fields.Add(style.Text(Views.Text(text("VocabWordEdit_NoResources")),
                    SourceTextRole.Body2, SourceTextTone.Secondary)
                .WithAccessibilityIdentifier("native.vocabulary.edit.resources.none"));
        else if (selected.Count == 0)
            fields.Add(style.Text(Views.Text(text("VocabWordEdit_NoResourcesSelected")),
                    SourceTextRole.Body2, SourceTextTone.Secondary)
                .WithAccessibilityIdentifier("native.vocabulary.edit.resources.empty"));
        fields.AddRange(selected.Select(resource =>
        {
            var title = style.Text(Views.Text(resource.Title), SourceTextRole.Body1)
                .WithFlexibleWidth();
            // A smart resource fills itself: shown, marked, never removed.
            if (resource.IsSmartResource)
            {
                var smart = Views.HStack(title, style.Text(Views.Text(text("SmartResource")),
                        SourceTextRole.Caption1, SourceTextTone.Secondary))
                    .WithFlexibleWidth()
                    .WithAccessibilityIdentifier($"native.vocabulary.edit.resource.{resource.Id}");
                smart.Spacing = SourceUiLayout.ItemGap;
                return smart;
            }
            // Captain 2026-11-13 (the native pattern): swipe left to remove the word from it.
            if (state.Saving)
                return title.WithAccessibilityIdentifier(
                    $"native.vocabulary.edit.resource.{resource.Id}");
            var remove = Views.Button(Views.Label(string.Format(CultureInfo.CurrentCulture,
                        text("VocabWordEdit_RemoveFromResource"), resource.Title), "minus.circle"),
                    () => actions.ToggleResource(resource.Id, false))
                .WithButtonRole(SwiftButtonRole.Destructive)
                .WithTintColor(style.Appearance.Danger.Light, style.Appearance.Danger.Dark)
                .WithAccessibilityIdentifier(
                    $"native.vocabulary.edit.resource.{resource.Id}.remove");
            return Views.SwipeRow(title, [remove])
                .WithAccessibilityIdentifier($"native.vocabulary.edit.resource.{resource.Id}");
        }));
        var addable = state.AddableResources
            .Select(resource => Views.Button(resource.Title,
                    () => actions.ToggleResource(resource.Id, true))
                .WithAccessibilityIdentifier(
                    $"native.vocabulary.edit.resources.add.{resource.Id}"))
            .ToArray();
        if (addable.Length > 0)
        {
            var add = NativeForm.Action(style, Views.Menu(
                    Views.Label(text("VocabWordEdit_AddToResource"), "plus.circle"), addable)
                .WithAccessibilityIdentifier("native.vocabulary.edit.resources.add"));
            add.IsEnabled = !state.Saving;
            fields.Add(add);
        }
        return Card(style, "VocabWordEdit_ResourceAssociations", text,
            fields.ToArray());
    }

    /// <summary>
    /// Source add mode: every resource of the learner's with its checkbox (Captain 2026-11-10:
    /// the selected-only list is the edit form's). A smart resource fills itself, so its row is
    /// shown but not choosable.
    /// </summary>
    private static SwiftView NewWordResourceCard(
        NativeVocabularyDetail detail, VocabularyBrowserEdit state,
        SourceUiStyle style, Func<string, string> text, VocabularyEditActions actions)
    {
        var selected = state.Draft!.ResourceIds.ToHashSet(StringComparer.Ordinal);
        var fields = new List<SwiftView> {
            style.Text(Views.Text(string.Format(CultureInfo.CurrentCulture,
                        text("VocabWordEdit_SelectedCount"), selected.Count)),
                    SourceTextRole.Body2, SourceTextTone.Secondary)
                .WithAccessibilityIdentifier("native.vocabulary.edit.resources.count"),
            style.Text(Views.Text(text("VocabWordEdit_SelectResources")),
                SourceTextRole.Body2, SourceTextTone.Secondary)
        };
        if (detail.AvailableResources.Count == 0)
            fields.Add(style.Text(Views.Text(text("VocabWordEdit_NoResources")),
                    SourceTextRole.Body2, SourceTextTone.Secondary)
                .WithAccessibilityIdentifier("native.vocabulary.edit.resources.none"));
        else
            fields.AddRange(detail.AvailableResources.Select(resource =>
            {
                var toggle = Views.Toggle(resource.Title, selected.Contains(resource.Id),
                        isSelected => actions.ToggleResource(resource.Id, isSelected))
                    .WithAccessibilityIdentifier($"native.vocabulary.edit.resource.{resource.Id}");
                toggle.IsEnabled = !state.Saving && !resource.IsSmartResource;
                return toggle;
            }));
        return Card(style, "VocabWordEdit_ResourceAssociations", text, fields.ToArray());
    }

    private static SwiftView Value(
        string key, string value, string id,
        SourceUiStyle style, Func<string, string> text) =>
        Views.LabeledContent(text(key), Views.Text(value).WithAccessibilityIdentifier(id))
            .WithAccessibilityIdentifier($"{id}.row");
}
