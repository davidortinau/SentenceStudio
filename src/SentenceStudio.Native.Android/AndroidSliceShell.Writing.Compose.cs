using AndroidX.Compose;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Native;
using SentenceStudio.Shared.Services;

namespace SentenceStudio.Native.Android;

/// <summary>
/// Writing (iOS WritingComponent), on the screen the activities share: words to use on one side and the
/// sentence on the other, then its feedback, and after three a finish with all of them. Grading and saving
/// are the presenter's.
/// </summary>
internal sealed partial class AndroidSliceShell
{
    private static readonly ActivityScreenIds WritingScreen = new(NativeWritingAccess.Screen, NativeWritingAccess.Subject, NativeWritingAccess.Action);

    private static readonly WritingText WritingWords = new(Localize);
    private const double RoomForFrom = 300;

    private readonly LineDraft _writingLine = new();

    private NativeWritingPresenter? _writing;

    internal NativeWritingState Writing { get; private set; } = new(NativePhase.Loading);

    private async Task OpenWritingAsync(NativeActivityLaunch launch, CancellationToken cancellationToken)
    {
        if (ActivityServices is not { } services)
            return;
        var presenter = services.GetRequiredService<NativeWritingPresenter>();
        presenter.StateChanged += OnWritingChanged;
        _writing = presenter;
        Publish(() =>
        {
            Writing = new(NativePhase.Loading);
            _writingLine.Clear();
        });
        await presenter.OpenAsync(launch, cancellationToken);
        Publish(() => ShowWriting(presenter));
    }

    private async Task ExitWritingAsync(CancellationToken cancellationToken)
    {
        if (_writing is { } presenter)
            await presenter.ExitAsync(cancellationToken);
    }

    private void ReleaseWriting()
    {
        if (_writing is { } presenter)
        {
            presenter.StateChanged -= OnWritingChanged;
            presenter.Dispose();
        }
        _writing = null;
    }

    private void OnWritingChanged(NativeWritingState state)
    {
        if (_writing is { } presenter)
            Publish(() => ShowWriting(presenter));
    }

    /// <summary>The presenter's state as it is now: a published one can be older than what was typed since. The one it leaves with is not drawn.</summary>
    private void ShowWriting(NativeWritingPresenter presenter)
    {
        if (!ReferenceEquals(_writing, presenter) || presenter.State is not { Destination: NativeDestination.Activity } state)
            return;
        Writing = state;
        _writingLine.Follow(state.Draft);
    }

    private void WritingCommand(Func<NativeWritingPresenter, CancellationToken, Task> command)
    {
        if (_writing is not { } presenter)
            return;
        presenter.SetDraft(_writingLine.Give());
        _ = RunActivityAsync(token => command(presenter, token), () => ShowWriting(presenter));
    }

    private void GradeWriting() => WritingCommand((presenter, token) => presenter.GradeAsync(token));

    /// <summary>The page is drawn again only when the meaning under the line is no longer the sentence's.</summary>
    private void WritingTyped()
    {
        if (_writing is not { } presenter)
            return;
        presenter.SetDraft(_writingLine.Give());
        if (Writing.Meaning is not null && presenter.State.Meaning is null)
            Publish(() => ShowWriting(presenter));
    }

    // ---- The screen ---------------------------------------------------------------------------

    private ComposableNode RenderWriting(AndroidVisualPalette palette)
    {
        var state = Writing;
        return RenderActivityScreen(WritingScreen, ScreenHeader(Localize(NativeWritingText.Title), palette, back: true, backAutomationId: NativeWritingAccess.Back),
            two => WritingPage(state, two, palette), state.IsWriting, $"{state.Phase}:{state.Number}:{state.IsWriting}", palette);
    }

    private ActivityPage WritingPage(NativeWritingState state, bool two, AndroidVisualPalette palette)
    {
        var notices = ActivityNotices(NativeWritingAccess.Notice, state.Notices, palette);
        switch (state)
        {
            case { Phase: NativePhase.Idle or NativePhase.Loading }:
                return ActivityWaiting(NativeWritingAccess.Loading, Localize(NativeWritingText.Loading), two, palette, ActivityAsks.Words);
            case { Phase: NativePhase.Ready, Feedback: { } feedback }:
                var another = Action(WritingWords["Sentence_WriteAnother"], NativeWritingAccess.WriteAnother,
                    () => WritingCommand((presenter, token) => presenter.WriteAnotherAsync(token)), true);
                return SentenceFeedbackPage(NativeWritingAccess.Feedback, WritingWords.Sentence.Feedback(feedback, LanguageName(state.TargetLanguage)),
                    [.. notices, WritingProgress(state, tight: false, palette)], null, state.CanEndSession ? ActivityPair(WritingScreen, FinishWriting(), another) : [another], two, palette);
            case { Phase: NativePhase.Ready }:
                return WritingLinePage(state, notices, two, palette);
            case { Phase: NativePhase.Summary }:
                return SentenceFinishPage(NativeWritingAccess.Summary, NativeWritingAccess.Title, WritingWords.Finish(state.Sentences), notices, null,
                    ActivityPair(WritingScreen, Action(WritingWords["Cloze_Finish"], NativeWritingAccess.Done, ExitActivity, !Busy.Value, primary: false),
                        Action(WritingWords["Writing_KeepWriting"], NativeWritingAccess.Continue,
                            () => WritingCommand((presenter, token) => presenter.ContinueAsync(token)), state.CanContinue)), two, palette);
        }
        var empty = state.Phase == NativePhase.Empty;
        return ActivityStopped(empty ? NativeWritingAccess.Empty : NativeWritingAccess.Error, empty, Localize(state.ErrorKey ?? NativeWritingText.NoVocabulary), notices,
            [Action(Localize(NativeWritingText.GoBack), NativeWritingAccess.EmptyBack, ExitActivity, !Busy.Value)], palette);
    }

    private ComposableNode WritingProgress(NativeWritingState state, bool tight, AndroidVisualPalette palette) =>
        RoundProgress(NativeWritingAccess.Progress, state.Marks, WritingWords.Progress(state.Number), tight, palette);

    private ComposableNode FinishWriting() =>
        Action(WritingWords["Cloze_Finish"], NativeWritingAccess.EndSession, () => WritingCommand((presenter, token) => presenter.EndSessionAsync(token)), true, primary: false);

    private ActivityPage WritingLinePage(NativeWritingState state, List<ComposableNode> notices, bool two, AndroidVisualPalette palette)
    {
        var asked = WritingWords.Sentence.Format("DailyReview_YourSentence", LanguageName(state.TargetLanguage));
        var buttons = FollowingButtons(() => WritingButtons(state with { Draft = _writingLine.Text }, alone: false));
        Text Title(bool tight) => ActivityTitle(NativeWritingAccess.ChooseVocab, WritingWords[tight ? "Writing_AskShort" : "Writing_Ask"], two ? tight ? 21 : 26 : tight ? 19 : 21, palette.Text);
        List<ComposableNode> Top(bool tight) => [.. notices, WritingProgress(state, tight, palette)];
        List<ComposableNode> From() => WritingWords.From(state.From) is { } from ? [ActivitySmall(NativeWritingAccess.From, from, palette)] : [];
        ComposableNode Line(double dp) => TypingLine(NativeWritingAccess.Input, asked, $"{state.Number}", _writingLine.Field, wraps: true, again: false,
            enabled: !state.IsGrading, dp, WritingTyped, GradeWriting, palette);
        var other = QuietAction(NativeWritingAccess.Shuffle, WritingWords["Writing_OtherWords"],
            () => WritingCommand((presenter, token) => presenter.ShuffleAsync(token)), !state.IsGrading, palette);
        ComposableNode Words(ComposableNode? after = null) => WordChips(NativeWritingAccess.Block + "s", (state.Blocks.IsDefault ? [] : state.Blocks).Select(block => new WordChip(
            block.AccessibilityId, block.Text, block.Text, () => WritingCommand((presenter, token) => presenter.UseBlockAsync(block.Index, token)))), 20, !state.IsGrading, palette, after);
        var meaning = WritingMeaning(state, two, palette);
        if (two)
        {
            var flat = NativeAdaptiveLayout.ActivityIsShort(WindowHeightDp, WindowFontScale);
            return new(_ => new([.. Top(flat), Title(flat), .. flat ? [] : From()], [Words()], [other]),
                room => new([], flat ? [.. FlatAnswer(NativeWritingAccess.Input, null, room, buttons, oneButton: false, Line, palette), .. meaning]
                    : [LabelledLine(NativeWritingAccess.Input, asked, Line(SentenceDp(38)), bare: false, palette), .. meaning], []), flat ? [] : buttons, Flat: flat);
        }
        return new(room =>
        {
            // Over the keyboard the words, the line and Check all have to stay in view.
            var tight = room.Height < ShortActivity * WindowFontScale;
            List<ComposableNode> about = !tight ? [Title(tight), .. From(), Words(), other]
                : ActivityStacks ? [Title(tight), Words(other)]
                // Over the keyboard of a phone there is room for where the words are from; over that of a low window there is not.
                : [new Row(Arrangement.SpacedBy(8), Alignment.Vertical.CenterVertically) { Modifier.FillMaxWidth(), new Box { Modifier.Weight(1f), Title(tight) }, other }, .. room.Height >= RoomForFrom * WindowFontScale ? From() : [], Words()];
            return new([.. Top(tight), .. about],
                [LabelledLine(NativeWritingAccess.Input, asked, Line(SentenceDp(28)), bare: tight, palette), .. meaning], []);
        }, null, buttons, Flat: true, Main: FollowingButtons(() => WritingButtons(state with { Draft = _writingLine.Text }, alone: true)));
    }

    /// <summary>What the sentence says in the other language, under it until it is changed.</summary>
    private List<ComposableNode> WritingMeaning(NativeWritingState state, bool two, AndroidVisualPalette palette) => state.Meaning is not { } meaning ? []
        :
        [
            ActivitySmall(NativeWritingAccess.Meaning + ".label", WritingWords.Says(LanguageName(meaning.InTarget ? state.TargetLanguage : state.NativeLanguage)), palette),
            ActivitySized(NativeWritingAccess.Meaning, meaning.Text, two ? 22 : 19, palette.Text, FontWeight.SemiBold),
        ];

    /// <param name="alone">There is room for the main one only.</param>
    private List<ComposableNode> WritingButtons(NativeWritingState state, bool alone)
    {
        var check = state.IsGrading ? BusyAction(NativeWritingAccess.Grade, WritingWords["DailyReview_Grading"])
            : Action(WritingWords["DailyReview_Check"], NativeWritingAccess.Grade, GradeWriting, state.CanGrade);
        if (alone || state.Meaning is not null || state.IsGrading)
            return [check];
        // With nothing written there is nothing to see in the other language, and after three sentences there is a finish to go to.
        if (state.CanEndSession && string.IsNullOrWhiteSpace(state.Draft))
            return ActivityPair(WritingScreen, FinishWriting(), check);
        var see = WritingWords.SeeIn(LanguageName(state.NativeLanguage));
        return ActivityPair(WritingScreen, state.IsTranslating ? BusyAction(NativeWritingAccess.Translate, see)
            : Action(see, NativeWritingAccess.Translate, () => WritingCommand((presenter, token) => presenter.TranslateAsync(token)), state.CanTranslate, primary: false), check);
    }
}
