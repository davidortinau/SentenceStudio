using AndroidX.Compose;
using AndroidX.Compose.Runtime;
using SentenceStudio.Native;
using SentenceStudio.Services.DailyReview;

namespace SentenceStudio.Native.Android;

/// <summary>
/// What a Daily Review or Conjugation screen holds (iOS DailyReviewComponent), on the screen the
/// activities share (AndroidSliceShell.ActivityScreen.Compose.cs).
/// </summary>
internal sealed partial class AndroidSliceShell
{
    private static readonly ActivityScreenIds DailyReviewScreen =
        new(NativeDailyReviewAccess.Screen, NativeDailyReviewAccess.Subject, NativeDailyReviewAccess.Action);

    private ComposableNode RenderDailyReview(AndroidVisualPalette palette)
    {
        var state = DailyReview;
        var title = Localize(ActivityTitleKey(_activityRoute));
        var header = ScreenHeader(title, palette, back: true, backAutomationId: NativeDailyReviewAccess.Back);
        if (header is TopAppBar bar)
            bar.Title = Heading(title, palette, 22,
                Modifier.TestTag(NativeDailyReviewAccess.Title).Semantics(semantics => semantics.Heading()));
        // A session left at a typed step says so already on its start screen.
        var types = state is { Types: true, IsStarting: false } && !_dailyReviewSwapping;
        return RenderActivityScreen(DailyReviewScreen, header, two => DailyReviewContent(state, two, palette), types,
            $"{state.Phase}:{state.IsStarting}:{state.Step?.Id}:{state.ShowsPlaces}:{state.Answer.Verdict}:{_dailyReviewSwapping}", palette);
    }

    // ---- Content ------------------------------------------------------------------------------

    private ActivityPage DailyReviewContent(NativeDailyReviewState state, bool two, AndroidVisualPalette palette)
    {
        static ActivityPage Plain(List<ComposableNode> items, List<ComposableNode> buttons) => new(_ => new(items, [], []), null, buttons);
        switch (state.Phase)
        {
            case NativePhase.Idle or NativePhase.Loading:
                const string wait = NativeDailyReviewAccess.Loading;
                return ActivityWaitingChapter(wait, [], Localize("Common_Loading"), null, new([],
                    [WaitBar(wait + ".after.label", 0.25f, ActivityDp(ActivityLabelSize), palette), WaitBar(wait + ".after.title", 0.6f, ActivityDp(two ? 28 : 21), palette),
                        WaitBar(wait + ".after.body", 0.8f, ActivityDp(ActivityLabelSize), palette)], []), two, palette);
            case NativePhase.Empty:
                var empty = DailyReviewWords.Empty(state.Mode == DailyReviewMode.Conjugation, state.Language);
                var title = ActivitySized(NativeDailyReviewAccess.Empty, empty.Title, 22, palette.Text, FontWeight.SemiBold);
                title.Modifier = Modifier.TestTag(NativeDailyReviewAccess.Empty).Semantics(semantics => semantics.Heading());
                return Plain([title, ActivitySmall(NativeDailyReviewAccess.Empty + ".why", empty.Body, palette)],
                    [DailyReviewBackToStudy()]);
            case NativePhase.Ready when state.Review is { } review:
                if (state.Start is { } start)
                    return DailyReviewStartPage(state, start, two, palette);
                if (review.Finished)
                    return DailyReviewFinishPage(state, two, palette);
                if (state.ShowsPlaces)
                    return DailyReviewAgainPage(state, state.Step!, two, palette);
                return _dailyReviewSwapping ? DailyReviewShownPage(state, state.Step!, two, palette) : state.Step!.Kind switch
                {
                    DailyReviewStepKind.Recall or DailyReviewStepKind.TypeForm or DailyReviewStepKind.Sentence =>
                        DailyReviewTypedPage(state, state.Step, two, palette),
                    DailyReviewStepKind.Offer => DailyReviewOfferPage(state, state.Step, two, palette),
                    _ => DailyReviewShownPage(state, state.Step, two, palette),
                };
            default:
                return Plain([MessageBlock(Localize(state.ErrorKey ?? NativeText.UnexpectedError),
                    NativeMessageKind.Error, palette, NativeDailyReviewAccess.Error)], state.Phase == NativePhase.Error
                    ? [
                        Action(Localize(NativeText.Retry), NativeDailyReviewAccess.Next,
                            () => DailyReviewCommand((presenter, token) => presenter.RetryAsync(token)), true),
                        DailyReviewBackToStudy(primary: false),
                    ]
                    : [DailyReviewBackToStudy()]);
        }
    }

    /// <summary>What went wrong with saving or sound, over whatever is on screen.</summary>
    private static List<ComposableNode> DailyReviewNotices(NativeDailyReviewState state, AndroidVisualPalette palette)
    {
        var notices = new List<ComposableNode>();
        if (state.SaveFailed)
            notices.Add(MessageBlock(DailyReviewWords["DailyReview_SaveFailed"], NativeMessageKind.Warning,
                palette, NativeDailyReviewAccess.Notice + ".save", compact: true));
        if (state.Notice is { } notice)
            notices.Add(MessageBlock(notice.Format(Localize), notice.Kind, palette, NativeDailyReviewAccess.Notice, compact: true));
        return notices;
    }

    // ---- Shared by the steps ------------------------------------------------------------------

    // One bar for each stage, each with its share done; its words are the line under it.
    private ComposableNode DailyReviewProgressBars(NativeDailyReviewState state, bool bare, AndroidVisualPalette palette)
    {
        if (state.Progress is not { } progress)
            return new Box();
        var line = DailyReviewWords.Progress(progress);
        var bars = new Row(Arrangement.SpacedBy(6))
        {
            Modifier.FillMaxWidth(),
        };
        foreach (var (_, fraction) in progress.Stages)
        {
            var track = new Box
            {
                Modifier.Weight(1f).Height(5).Background(palette.Border, Shape.RoundedCorners(3)),
            };
            if (fraction > 0)
                track.Add(new Box
                {
                    Modifier.FillMaxWidth((float)Math.Clamp(fraction, 0, 1)).Height(5)
                        .Background(palette.Primary, Shape.RoundedCorners(3)),
                });
            bars.Add(track);
        }
        var column = new Column(Arrangement.SpacedBy(4))
        {
            Modifier.FillMaxWidth().TestTag(NativeDailyReviewAccess.Progress)
                .ClearAndSetSemantics(semantics => semantics.ContentDescription(line)),
            bars,
        };
        if (!bare)
            column.Add(StudyCaption(line, palette, NativeDailyReviewAccess.Progress + ".line"));
        return column;
    }

    private ComposableNode DailyReviewHear(NativeDailyReviewState state, string audible, AndroidVisualPalette palette) =>
        HearButton(NativeDailyReviewAccess.Hear, DailyReviewWords.Format("DailyReview_Hear", audible), state.Sound == NativeDailyReviewSound.Loading,
            state.Sound == NativeDailyReviewSound.Example, !state.IsRecording, () => DailyReviewCommand((presenter, token) => presenter.HearAsync(token)), palette);

    /// <summary>Lines with the button that plays them at their end.</summary>
    private ComposableNode DailyReviewWithHear(NativeDailyReviewState state, ComposableNode lines, AndroidVisualPalette palette) =>
        state.Audible is not { } audible ? lines : new Row(Arrangement.SpacedBy(12), Alignment.Vertical.CenterVertically)
        {
            Modifier.FillMaxWidth(),
            new Box { Modifier.Weight(1f), lines },
            DailyReviewHear(state, audible, palette),
        };

    private List<ComposableNode> DailyReviewVerdictLines(NativeDailyReviewState state, DailyReviewFeedback feedback, double size,
        AndroidVisualPalette palette) => VerdictLines(NativeDailyReviewAccess.Feedback,
            state.Answer.Verdict switch { DailyReviewVerdict.Right => true, DailyReviewVerdict.Wrong => false, _ => null },
            feedback.Title, feedback.Body, size, palette);

    // ---- Buttons ------------------------------------------------------------------------------

    private ComposableNode DailyReviewBackToStudy(bool primary = true) =>
        Action(DailyReviewWords["DailyReview_BackToStudy"], NativeDailyReviewAccess.Done, ExitActivity, !Busy.Value, primary);

    private List<ComposableNode> DailyReviewButtons(NativeDailyReviewState state, DailyReviewStep step)
    {
        ComposableNode Next(string key, bool enabled = true) => Action(DailyReviewWords[key],
            NativeDailyReviewAccess.Next, () => DailyReviewCommand((presenter, token) => presenter.NextAsync(token)), enabled);
        ComposableNode Secondary(string key, string id, Func<NativeDailyReviewPresenter, CancellationToken, Task<NativeDailyReviewState>> command) =>
            Action(DailyReviewWords[key], id, () => DailyReviewCommand(command), !state.IsGrading, primary: false);
        // Check follows the field on its own, so the other letters redraw nothing.
        ComposableNode CheckTyped() => new Composed(_ => Action(DailyReviewWords["DailyReview_Check"], NativeDailyReviewAccess.Check,
            CheckDailyReview, !string.IsNullOrWhiteSpace(DailyReviewDraft.Value.Text)));
        switch (step.Kind)
        {
            case DailyReviewStepKind.WhatChanged:
                return [Next("DailyReview_Next")];
            // Skip is always there, and goes on as Next does: nothing here is judged.
            case DailyReviewStepKind.Say:
                return state.HasRecording || state.IsRecording
                    ? ActivityPair(DailyReviewScreen, Secondary("DailyReview_Skip", NativeDailyReviewAccess.Next + ".skip", (presenter, token) => presenter.NextAsync(token)),
                        Next("DailyReview_Next", !state.IsRecording))
                    : [Secondary("DailyReview_Skip", NativeDailyReviewAccess.Next, (presenter, token) => presenter.NextAsync(token))];
        }
        if (state.IsAnswered)
        {
            // Retyping the right answer: Check takes it, and Continue follows.
            var forward = state.Answer.MustRetype ? CheckTyped() : Next("DailyReview_Continue", state.CanGoOn);
            return state.CanOverride
                ? ActivityPair(DailyReviewScreen, Secondary("VocabQuiz_IWasCorrect", NativeDailyReviewAccess.Override,
                    (presenter, token) => presenter.OverrideAsync(token)), forward)
                : [forward];
        }
        var dontKnow = Secondary("DailyReview_DontKnow", NativeDailyReviewAccess.DontKnow, (presenter, token) => presenter.DontKnowAsync(token));
        if (step.Kind == DailyReviewStepKind.SpotForms)
            return ActivityPair(DailyReviewScreen, dontKnow, Action(DailyReviewWords["DailyReview_Check"], NativeDailyReviewAccess.Check,
                () => DailyReviewCommand((presenter, token) => presenter.CheckAsync(token)), !state.Answer.Chosen.IsEmpty));
        ComposableNode Different() => Action(DailyReviewWords["DailyReview_DifferentWord"], NativeDailyReviewAccess.Different,
            () => Publish(() => _dailyReviewSwapping = true), !state.IsGrading, primary: false);
        if (!state.Types)
            return state.CanSwap ? ActivityPair(DailyReviewScreen, Different(), dontKnow) : [dontKnow];
        var typed = ActivityPair(DailyReviewScreen, dontKnow, state.IsGrading
            ? Action(DailyReviewWords["DailyReview_Grading"], NativeDailyReviewAccess.Check, () => { }, false) : CheckTyped());
        // With too few words to choose from, the new word's first question is a typed one.
        return state.CanSwap ? [.. typed, Different()] : typed;
    }
}
