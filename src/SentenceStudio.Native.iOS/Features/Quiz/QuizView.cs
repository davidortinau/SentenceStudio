using System.Collections.Immutable;
using System.Globalization;
using Microsoft.SwiftUI;
using SentenceStudio.Contracts.Plans;
using SentenceStudio.Native.iOS.Platform;
using SentenceStudio.Services.Progress;
using Views = Microsoft.SwiftUI.SwiftUI;

using SentenceStudio.Native.iOS.Styling;

namespace SentenceStudio.Native.iOS.Features.Quiz;

internal static class QuizView
{
    internal static SwiftView Page(
        SourceUiStyle style,
        NativeQuizState state,
        QuizViewInputs inputs,
        Func<string, string> text,
        QuizActions actions)
    {
        var answer = inputs.Answer;
        var correctionCompleted = inputs.CorrectionCompleted;
        var busy = inputs.Busy;
        var canRetry = inputs.CanRetry;
        var answerShouldFocus = inputs.AnswerShouldFocus;
        var sentenceInput = inputs.SentenceInput;
        var answerChanged = actions.AnswerChanged;
        var answerFocusChanged = actions.AnswerFocusChanged;
        var selectChoice = actions.SelectChoice;
        var playPrompt = actions.PlayPrompt;
        var playChoiceAudio = actions.PlayChoiceAudio;
        var submitText = actions.SubmitText;
        var submitCorrection = actions.SubmitCorrection;
        var overrideAsCorrect = actions.OverrideAsCorrect;
        var next = actions.Next;
        var resume = actions.Resume;
        var startFresh = actions.StartFresh;
        var continueRound = actions.ContinueRound;
        var done = actions.Done;
        var retry = actions.Retry;
        var openDetails = actions.OpenDetails;
        var toggleSentenceHints = actions.ToggleSentenceHints;
        var photoRendered = actions.PhotoRendered;
        var photoFailed = actions.PhotoFailed;
        var openPhoto = actions.OpenPhoto;
        var togglePhotoVisible = actions.TogglePhotoVisible;
        var sentenceChanged = actions.SentenceChanged;
        var submitSentence = actions.SubmitSentence;
        var cancelSentence = actions.CancelSentence;
        var continueAfterSentence = actions.ContinueAfterSentence;
        var promptAppeared = actions.PromptAppeared;
        var items = new List<SwiftView>();
        SwiftView? footer = null;
        var countsFooter = false;
        // Like the source quiz, no sync caption: pending writes are still recorded and
        // retried by the presenter, and connection failures show through ErrorKey
        // (Captain, 2026-11-06).
        if (state.Phase == NativePhase.Loading && state.Sentence is null)
        {
            items.Add(Views.IndeterminateProgress(text("Common_Loading"))
                .WithAccessibilityIdentifier("native.quiz.loading.spinner"));
            items.Add(style.Text(Views.Text(text("Common_Loading")),
                    SourceTextRole.Body1, SourceTextTone.Secondary)
                .WithAccessibilityIdentifier("native.quiz.status"));
            return QuizPage(items, style);
        }
        if (state.ErrorKey is not null)
        {
            // Issue 432: after Get fresh words with no other word to ask, the line is a notice
            // and not a fault, so it is not drawn as one.
            var notice = state.Phase == NativePhase.Empty
                && state.ErrorKey == NativeText.QuizNoFreshWords;
            // Compact: the line stands above a question and its answer field, which must
            // stay clear of the keyboard (issue 254).
            items.Add(style.EmptyOrError(notice, text(state.ErrorKey), text, compact: true)
                .WithAccessibilityIdentifier(
                    notice ? "native.quiz.no-fresh-words" : "native.quiz.error"));
        }

        switch (state.Phase)
        {
            case NativePhase.Loading when state.Sentence is not null:
                QuizSentenceView.Add(items, state, sentenceInput, busy, style, text,
                    sentenceChanged, submitSentence, cancelSentence,
                    continueAfterSentence);
                break;
            case NativePhase.ResumeChoice:
                var resumeContent = new List<SwiftView>
                {
                    style.Text(Views.Text(text("VocabQuiz_ResumePrompt")),
                        SourceTextRole.Title1, sourceHeading: true),
                };
                if (state.ErrorKey is null)
                    resumeContent.Add(style.PrimaryButton(
                            text(NativeText.Resume), resume)
                        .WithAccessibilityIdentifier("native.quiz.resume.continue"));
                resumeContent.Add(style.SecondaryButton(
                        text(NativeText.StartFresh), startFresh)
                    .WithAccessibilityIdentifier("native.quiz.start-fresh"));
                items.Add(style.Card(Views.VStack(resumeContent.ToArray())
                        .WithPadding(SourceUiLayout.LargeCardInset),
                        maxWidth: 520)
                    .WithAccessibilityIdentifier(NativeAccess.QuizResume));
                break;
            case NativePhase.Ready:
            case NativePhase.Feedback:
                if (state.Sentence is not null)
                {
                    QuizSentenceView.Add(items, state, sentenceInput, busy, style, text,
                        sentenceChanged, submitSentence, cancelSentence,
                        continueAfterSentence);
                    break;
                }
                // Issue 254 (Captain, 2026-11-20): "I was correct" shares Submit's row, so the
                // correction fits above the keyboard on a landscape phone.
                var besideSubmit = state is {
                    Phase: NativePhase.Feedback, Mode: "Text", RequiresCorrection: true }
                    ? QuizFeedbackView.Override(style, text, overrideAsCorrect) : null;
                QuizQuestionView.Add(items, state, answer, correctionCompleted,
                    busy, style, text, answerChanged,
                    answerFocusChanged, answerShouldFocus,
                    selectChoice, playPrompt, playChoiceAudio,
                    submitText, submitCorrection,
                    openDetails, toggleSentenceHints, photoRendered, photoFailed,
                    openPhoto, togglePhotoVisible, promptAppeared, besideSubmit,
                    actions.IsBusy);
                if (state.Phase == NativePhase.Feedback && besideSubmit is null)
                    QuizFeedbackView.Add(items, state, style, text, overrideAsCorrect, next);
                break;
            // Before the question's own save error: a sentence card keeps its question
            // (Prompt) in the state, so the case below would draw the question, with no
            // answer controls in Sentence mode, in place of the card (review of issue 359).
            case NativePhase.Error when state.Sentence is not null:
                QuizSentenceView.Add(items, state, sentenceInput, busy, style, text,
                    sentenceChanged, submitSentence, cancelSentence,
                    continueAfterSentence);
                if (canRetry)
                    items.Add(style.PrimaryButton(text(NativeText.Retry), retry)
                        .WithAccessibilityIdentifier("native.quiz.sentence.retry"));
                break;
            case NativePhase.Error when state.Prompt is not null
                && state.ErrorKey == NativeText.SaveFailed
                && state.Destination != NativeDestination.QuizSummary:
                QuizQuestionView.Add(items, state, answer, correctionCompleted,
                    busy, style, text,
                    answerChanged, answerFocusChanged, answerShouldFocus,
                    selectChoice, playPrompt, playChoiceAudio,
                    submitText, submitCorrection,
                    openDetails, toggleSentenceHints, photoRendered, photoFailed,
                    openPhoto, togglePhotoVisible, busyNow: actions.IsBusy);
                if (canRetry)
                    items.Add(style.PrimaryButton(text(NativeText.Retry), retry)
                        .WithAccessibilityIdentifier("native.quiz.retry"));
                break;
            case NativePhase.Summary:
            case NativePhase.Error when state.Destination == NativeDestination.QuizSummary:
                footer = QuizSummaryView.Add(items, state, canRetry, style, text,
                    continueRound, done, retry, actions.FreshWords);
                break;
            case NativePhase.Empty:
            case NativePhase.Error:
            case NativePhase.Blocked:
                if (state.ErrorKey is null)
                    items.Add(style.Text(Views.Text(text(NativeText.QuizUnavailable)),
                        SourceTextRole.Body1, SourceTextTone.Secondary));
                if (state.Destination == NativeDestination.QuizSummary)
                {
                    items.Add(style.Card(Views.VStack(
                        style.Text(Views.Text(text(NativeText.QuizSummary)),
                            SourceTextRole.Title1, sourceHeading: true),
                        style.Text(Views.Text($"{state.CorrectCount}/{state.TotalTurns}"),
                            SourceTextRole.Body1))
                        .WithPadding(SourceUiLayout.CardInset))
                        .WithAccessibilityIdentifier(NativeAccess.QuizSummary));
                }
                if (canRetry)
                    items.Add(Views.Button(text(NativeText.Retry), retry)
                        .WithAccessibilityIdentifier("native.quiz.retry"));
                break;
        }
        if (state.Prompt is not null && state.Sentence is null
            && state.Phase is (NativePhase.Ready
                or NativePhase.Feedback or NativePhase.Error)
            && state.Destination != NativeDestination.QuizSummary)
        {
            var counts = Views.HStack(
                    style.Text(Views.Text($"{state.CurrentTurn} / {state.TurnsInRound}"),
                            SourceTextRole.Body1, SourceTextTone.Secondary)
                        .WithAccessibilityIdentifier("native.quiz.progress")
                        .WithFlexibleWidth(),
                    style.Text(Views.Text(string.Format(CultureInfo.CurrentCulture,
                            text("VocabQuiz_CorrectCount"), state.CorrectCount)),
                            SourceTextRole.BadgeSmall)
                        .WithPadding(4, 12, 4, 12)
                        .WithForegroundColor("#FFFFFF", "#FFFFFF")
                        .WithRoundedSurface(style.Appearance.Success.Light,
                            style.Appearance.Success.Dark, 16)
                        .WithAccessibilityIdentifier("native.quiz.correct-count"))
                .WithFlexibleWidth()
                .WithPadding(12, 16, 12, 16)
                .WithBackgroundColor(style.Appearance.BodyBackground.Light,
                    style.Appearance.BodyBackground.Dark)
                .WithAccessibilityIdentifier("native.quiz.footer");
            if (state is {
                Phase: NativePhase.Feedback, RequiresCorrection: false,
                FeedbackStartedAt: not null, AutoAdvanceDurationMs: > 0 })
            {
                var countdown = style.Progress(Views.Progress(0,
                        state.AutoAdvanceDurationMs, 3, text(NativeText.QuizNext)),
                        completion: false)
                    .WithAccessibilityIdentifier(
                        "native.quiz.auto-advance.progress");
                footer = Views.VStack(
                        Views.Divider().WithAccessibilityIdentifier(
                            "native.quiz.footer.divider"), countdown, counts)
                    .WithBackgroundColor(style.Appearance.BodyBackground.Light,
                        style.Appearance.BodyBackground.Dark);
            }
            else
                footer = Views.VStack(
                        Views.Divider().WithAccessibilityIdentifier(
                            "native.quiz.footer.divider"), counts)
                    .WithBackgroundColor(style.Appearance.BodyBackground.Light,
                        style.Appearance.BodyBackground.Dark);
            countsFooter = true;
        }
        // A correction is typed with the keyboard up: the page opens at its end and keeps the
        // field and its buttons in view when it is taller than the room above the keyboard.
        // Issue 443: so does the typed turn's own page, because a wrong answer's correction is
        // drawn into it (CorrectInPlace) and the bridge cannot turn the anchor on for a
        // mounted scroll without building the scroll, and the field in it, again.
        return QuizPage(items, style, footer,
            keepEndVisible: state is {
                Phase: NativePhase.Feedback, Mode: "Text", RequiresCorrection: true }
                or { Phase: NativePhase.Ready, Mode: "Text", Sentence: null },
            inputs.KeyboardVisible,
            // Only the counts leave for the keyboard; the summary's footer holds its buttons.
            countsFooter ? actions.KeyboardVisibleChanged : null);
    }

    internal static SwiftView WithToolbarAndPhoto(
        SwiftView page, NativeQuizState state, NativeQuizPhotoAsset? photo,
        bool canOpenSentence, bool canTogglePhotoText, string photoTextTitle,
        string photoAccessibilityLabel, string photoCloseLabel,
        bool isPhotoPresented, Func<string, string> text,
        Action openSentence, Action togglePhotoText, Action dismissPhoto,
        Action<string, string> photoFailed, out SwiftView? photoCover,
        Action? markKnown = null)
    {
        var actions = new List<SwiftView>();
        // docs/known-words-plan.md (Captain 2026-11-14): a secondary toolbar item, offered for
        // every question in Learner-led and always enabled.
        if (markKnown is not null && state.CanMarkKnown)
            actions.Add(Views.Button(Views.Label(text("Vocabulary_MarkKnown"), "checkmark.circle"),
                    markKnown)
                .WithAccessibilityIdentifier("native.quiz.mark-known"));
        if (canOpenSentence)
            actions.Add(Views.Button(text("NativeVocabQuiz_UseInSentence"),
                    openSentence)
                .WithAccessibilityIdentifier("native.quiz.use-in-sentence"));
        if (canTogglePhotoText)
            actions.Add(Views.Button(photoTextTitle, togglePhotoText)
                .WithAccessibilityIdentifier("native.quiz.photo-text"));
        var content = actions.Count == 0 ? page
            : Views.Toolbar(page,
                Views.Menu(text("More"), actions.ToArray())
                    .WithAccessibilityIdentifier("native.quiz.menu"));
        if (photo is not { Bytes: { Length: > 0 } })
        {
            photoCover = null;
            return content;
        }

        var turnId = state.TurnId;
        var fullPhoto = Views.ZoomablePhoto(photo.Bytes,
                photoAccessibilityLabel,
                onFailed: code =>
                {
                    if (turnId is not null)
                        photoFailed(turnId, code);
                })
            .WithAccessibilityIdentifier("native.quiz.photo.zoom");
        var close = Views.Button(Views.Image("xmark"), dismissPhoto)
            .WithAccessibilityLabel(photoCloseLabel)
            .WithAccessibilityIdentifier("native.quiz.photo.close");
        photoCover = Views.FullScreenPhotoCover(
                content, fullPhoto, close, dismissPhoto)
            .WithAccessibilityIdentifier("native.quiz.photo.cover");
        photoCover.IsPresented = isPhotoPresented;
        return photoCover;
    }

    /// <summary>
    /// Issue 443: the page for a wrong typed answer's correction, drawn into the mounted page
    /// so that the answer field the learner is in stays mounted with every view above it (the
    /// bridge keeps a node's SwiftUI identity only under the same mounted parent), and the
    /// keyboard stays up from Submit to the correction. <paramref name="next"/> is the
    /// correction's page built as usual. Its content goes into the mounted content stack
    /// around the kept field (<see cref="QuizQuestionView.TurnIntoCorrection"/>); a More menu
    /// action the correction does not offer is dimmed where it is (a toolbar's actions cannot
    /// be changed once mounted). The counts footer is the same for both and is left alone.
    /// The scroll is left as it was mounted. Both pages keep their end in view
    /// (WithScrollAnchoredToBottom; the typed turn's page is built with it for this): the
    /// bridge (0.1.0-preview.77) draws that anchor through a branch, so turning it on here
    /// would rebuild the scroll and the field. With it, the banner that comes in above the
    /// field leaves the field and its buttons above the keyboard (issue 254). False, with
    /// nothing changed, when the two pages are not built alike (then the caller mounts
    /// <paramref name="next"/>); true when the mounted page now shows the correction, and
    /// <paramref name="next"/> is disposed.
    /// </summary>
    internal static bool CorrectInPlace(SwiftView mounted, SwiftView next)
    {
        const string content = "native.quiz.scroll.content";
        var mountedPath = PathTo(mounted, content);
        var nextPath = PathTo(next, content);
        if (mountedPath is null || nextPath is null)
            return false;
        var mountedToolbar = mountedPath.FirstOrDefault(view => view.Kind == "toolbar");
        var nextToolbar = nextPath.FirstOrDefault(view => view.Kind == "toolbar");
        var mountedActions = MenuActions(mountedToolbar);
        var nextActions = MenuActions(nextToolbar).Select(action => action.AccessibilityIdentifier)
            .ToHashSet(StringComparer.Ordinal);
        // Built alike: the same views above the content, but for a toolbar the correction no
        // longer needs, and no menu action the mounted toolbar does not already have.
        if (!mountedPath.Where(view => view.Kind != "toolbar").Select(view => view.Kind)
                .SequenceEqual(nextPath.Where(view => view.Kind != "toolbar").Select(view => view.Kind))
            || !nextActions.IsSubsetOf(mountedActions.Select(action => action.AccessibilityIdentifier))
            || !QuizQuestionView.TurnIntoCorrection(mountedPath[^1], nextPath[^1]))
            return false;
        foreach (var action in mountedActions)
            if (!nextActions.Contains(action.AccessibilityIdentifier))
                action.IsEnabled = false;
        next.Dispose();
        return true;
    }

    private static List<SwiftView> MenuActions(SwiftView? toolbar) =>
        toolbar?.Children.Skip(1).Where(item => item.Kind == "menu")
            .SelectMany(menu => menu.Children).Where(item => item.Kind == "button").ToList() ?? [];

    private static List<SwiftView>? PathTo(SwiftView view, string id)
    {
        if (view.AccessibilityIdentifier == id)
            return [view];
        foreach (var child in view.Children)
            if (PathTo(child, id) is { } path)
            {
                path.Insert(0, view);
                return path;
            }
        return null;
    }

    private static SwiftView QuizPage(
        List<SwiftView> items, SourceUiStyle style, SwiftView? footer = null,
        bool keepEndVisible = false, bool keyboardVisible = false,
        Action<bool>? keyboardVisibleChanged = null)
    {
        var content = Views.VStack(items.ToArray())
            .WithPadding(16, 16, 12, 16)
            .WithFlexibleWidth()
            .WithAccessibilityIdentifier("native.quiz.scroll.content");
        content.Spacing = SourceUiLayout.PageGap;
        // A drag into the keyboard puts it away: the sentence editor's Return adds a line.
        var page = Views.Scroll(content)
            .WithAccessibilityIdentifier("native.quiz.screen")
            .WithScrollDismissesKeyboard(SwiftScrollDismissesKeyboard.Interactively)
            .WithScrollAnchoredToBottom(keepEndVisible);
        if (footer is null)
            return style.Page(page);
        var inset = Views.BottomInset(page, footer);
        if (keyboardVisibleChanged is not null)
            QuizKeyboardFooter.Bind(inset, keyboardVisible, keyboardVisibleChanged);
        return style.Page(inset);
    }

}
