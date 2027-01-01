using AndroidX.Compose;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Native;
using SentenceStudio.Shared.Services;

namespace SentenceStudio.Native.Android;

/// <summary>
/// Word Association (iOS WordAssociationComponent), on the screen the activities share: the word on one
/// side, what it brings to mind on the other, then how each answer goes with it. Checking and saving are
/// the presenter's.
/// </summary>
internal sealed partial class AndroidSliceShell
{
    private static readonly ActivityScreenIds AssociationScreen = new(NativeWordAssociationAccess.Screen, NativeWordAssociationAccess.Subject, NativeWordAssociationAccess.Action);

    private static readonly AssociationText AssociationWords = new(Localize);

    private readonly LineDraft _associationLine = new();

    private NativeWordAssociationPresenter? _wordAssociation;

    internal NativeWordAssociationState WordAssociation { get; private set; } = new(NativePhase.Loading);

    private async Task OpenWordAssociationAsync(NativeActivityLaunch launch, CancellationToken cancellationToken)
    {
        if (ActivityServices is not { } services)
            return;
        var presenter = services.GetRequiredService<NativeWordAssociationPresenter>();
        presenter.StateChanged += OnWordAssociationChanged;
        _wordAssociation = presenter;
        Publish(() =>
        {
            WordAssociation = new(NativePhase.Loading);
            _associationLine.Clear();
        });
        await presenter.OpenAsync(launch, cancellationToken);
        Publish(() => ShowWordAssociation(presenter));
    }

    private async Task ExitWordAssociationAsync(CancellationToken cancellationToken)
    {
        if (_wordAssociation is { } presenter)
            await presenter.ExitAsync(cancellationToken);
    }

    private void ReleaseWordAssociation()
    {
        if (_wordAssociation is { } presenter)
        {
            presenter.StateChanged -= OnWordAssociationChanged;
            presenter.Dispose();
        }
        _wordAssociation = null;
    }

    private void OnWordAssociationChanged(NativeWordAssociationState state)
    {
        if (_wordAssociation is { } presenter)
            Publish(() => ShowWordAssociation(presenter));
    }

    /// <summary>The presenter's state as it is now: a published one can be older than what was typed since. The one it leaves with is not drawn.</summary>
    private void ShowWordAssociation(NativeWordAssociationPresenter presenter)
    {
        if (!ReferenceEquals(_wordAssociation, presenter) || presenter.State is not { Destination: NativeDestination.Activity } state)
            return;
        WordAssociation = state;
        _associationLine.Follow(state.Draft);
    }

    private void AssociationCommand(Func<NativeWordAssociationPresenter, CancellationToken, Task> command)
    {
        if (_wordAssociation is not { } presenter)
            return;
        presenter.SetDraft(_associationLine.Give());
        _ = RunActivityAsync(token => command(presenter, token), () => ShowWordAssociation(presenter));
    }

    /// <summary>Return adds the answer too: an association has as many as come to mind, so checking is the button's.</summary>
    private void AddAssociation() => AssociationCommand((presenter, token) => presenter.AddClueAsync(token));

    // ---- The screen ---------------------------------------------------------------------------

    private ComposableNode RenderWordAssociation(AndroidVisualPalette palette)
    {
        var state = WordAssociation;
        return RenderActivityScreen(AssociationScreen,
            ScreenHeader(Localize(NativeWordAssociationText.Title), palette, back: true, backAutomationId: NativeWordAssociationAccess.Back),
            two => AssociationPage(state, two, palette), state.IsWriting, $"{state.Phase}:{state.Index}:{state.IsChecked}", palette);
    }

    private ActivityPage AssociationPage(NativeWordAssociationState state, bool two, AndroidVisualPalette palette)
    {
        var notices = ActivityNotices(NativeWordAssociationAccess.Notice, state.Notices, palette);
        switch (state)
        {
            case { Phase: NativePhase.Idle or NativePhase.Loading }:
                return ActivityWaiting(NativeWordAssociationAccess.Loading, Localize(NativeWordAssociationText.Loading), two, palette, ActivityAsks.Word);
            case { Phase: NativePhase.Ready, IsChecked: true }:
                return AssociationCheckedPage(state, notices, two, palette);
            case { Phase: NativePhase.Ready }:
                return AssociationLinePage(state, notices, two, palette);
            case { Phase: NativePhase.Summary }:
                return AssociationFinishPage(state, notices, two, palette);
        }
        var empty = state.Phase == NativePhase.Empty;
        return ActivityStopped(empty ? NativeWordAssociationAccess.Empty : NativeWordAssociationAccess.Error, empty,
            Localize(state.ErrorKey ?? NativeWordAssociationText.NoVocabulary), notices,
            [Action(Localize(NativeWordAssociationText.GoBack), NativeWordAssociationAccess.EmptyBack, ExitActivity, !Busy.Value)], palette);
    }

    private ComposableNode AssociationProgress(NativeWordAssociationState state, bool tight, AndroidVisualPalette palette) =>
        RoundProgress(NativeWordAssociationAccess.Progress, state.Marks, AssociationWords.Progress(state.Index + 1, state.WordCount), tight, palette);

    /// <summary>The word with what it means: under it, or beside it where there is little height.</summary>
    /// <param name="over">Over what it means.</param>
    private ComposableNode AssociationWord(NativeWordAssociationState state, ActivityRoom room, double side, bool two, ComposableNode? over, AndroidVisualPalette palette)
    {
        const string id = NativeWordAssociationAccess.Target;
        var beside = !two && state.TargetTerm.Length <= 3;
        var word = SquaresOrText(id, state.TargetTerm, side, beside && !ActivityStacks ? room.Width * 0.6 : room.Width, SquareTone.Plain, state.TargetTerm, palette);
        var said = new Column(Arrangement.SpacedBy(2)) { beside && !ActivityStacks ? Modifier.Weight(1f) : Modifier.FillMaxWidth() };
        if (over is not null)
            said.Add(over);
        if (state.NativeTerm is { Length: > 0 } meaning)
            said.Add(ActivitySmall(NativeWordAssociationAccess.NativeTerm, meaning, palette));
        return beside ? ActivityBeside(Modifier.FillMaxWidth(), 14, word, said) : new Column(Arrangement.SpacedBy(10)) { Modifier.FillMaxWidth(), word, said };
    }

    // ---- What comes to mind -------------------------------------------------------------------

    private ActivityPage AssociationLinePage(NativeWordAssociationState state, List<ComposableNode> notices, bool two, AndroidVisualPalette palette)
    {
        const string id = NativeWordAssociationAccess.Input;
        List<ComposableNode> Top(bool tight)
        {
            List<ComposableNode> top = [.. notices, AssociationProgress(state, tight, palette)];
            if (!tight)
                top.Add(ActivityTitle(NativeWordAssociationAccess.Instructions, AssociationWords["WordAssoc_Ask"], two ? 26 : 21, palette.Text));
            return top;
        }
        ComposableNode Line(double dp) => TypingLine(id, AssociationWords["WordAssoc_YourAnswer"], $"{state.Index}", _associationLine.Field, wraps: true, again: false,
            enabled: !state.IsGrading, dp, AssociationTyped, AddAssociation, palette);
        var add = new Composed(_ => Action(AssociationWords["WordAssoc_Add"], NativeWordAssociationAccess.Add, AddAssociation,
            (state with { Draft = _associationLine.Text }).CanAddClue, primary: false, fillWidth: false));
        var buttons = FollowingButtons(() => [AssociationMain(state with { Draft = _associationLine.Text })]);
        List<ComposableNode> Answer(double dp, bool tight) =>
        [
            ActivityBeside(Modifier.FillMaxWidth().TestTag(id + ".row"), 12, new Box { ActivityStacks ? Modifier.FillMaxWidth() : Modifier.Weight(1f), Line(dp) }, add),
            .. AssociationWaiting(state, two, tight, palette),
        ];
        if (two)
        {
            var flat = NativeAdaptiveLayout.ActivityIsShort(WindowHeightDp, WindowFontScale);
            return new(room => new(Top(flat), [AssociationWord(state, room, flat ? 58 : 88, two, null, palette)], []),
                room => new([], flat ? [.. FlatAnswer(id, null, room, [add, .. buttons], oneButton: false, Line, palette), .. AssociationWaiting(state, two, tight: true, palette)]
                    : Answer(SentenceDp(36), tight: false), []), flat ? [] : buttons, Flat: flat);
        }
        return new(room =>
        {
            var tight = room.Height < ShortActivity * WindowFontScale;
            return new([.. Top(tight), AssociationWord(state, room, 58, two, null, palette)], Answer(SentenceDp(28), tight), []);
        }, null, buttons, Flat: true);
    }

    private void AssociationTyped() => _wordAssociation?.SetDraft(_associationLine.Give());

    /// <summary>The answers that were added, each to be taken away again; before the first, what can be written.</summary>
    private List<ComposableNode> AssociationWaiting(NativeWordAssociationState state, bool two, bool tight, AndroidVisualPalette palette)
    {
        const string id = NativeWordAssociationAccess.Input;
        var waiting = state.Waiting;
        if (waiting.IsEmpty)
            return tight ? []
                : [ActivitySized(id + ".hint", AssociationWords["WordAssoc_Hint"], two ? 19 : ActivityLabelSize, palette.Text), ActivitySmall(id + ".double", AssociationWords["WordAssoc_HintDouble"], palette)];
        return [WordChips(NativeWordAssociationAccess.Clue + "s", waiting.Select(clue => new WordChip(clue.AccessibilityId + ".remove", clue.Text,
            AssociationWords.Answers.Format("WordAssoc_Remove", clue.Text), () => AssociationCommand((presenter, token) => presenter.RemoveClueAsync(clue.Index, token)), Removes: true)),
            20, !state.IsGrading, palette)];
    }

    private ComposableNode AssociationMain(NativeWordAssociationState state) => state switch
    {
        { IsGrading: true } => BusyAction(NativeWordAssociationAccess.Grade, AssociationWords["WordAssoc_Checking"]),
        { WaitingCount: > 0 and var waiting } => Action(AssociationWords.Check(waiting), NativeWordAssociationAccess.Grade, () => AssociationCommand((presenter, token) => presenter.GradeAsync(token)), true),
        { CanSkip: true } => Action(AssociationWords["WordAssoc_Skip"], NativeWordAssociationAccess.Skip, () => AssociationCommand((presenter, token) => presenter.SkipAsync(token)), true, primary: false),
        _ => NextAssociation(state),
    };

    private ComposableNode NextAssociation(NativeWordAssociationState state) =>
        Action(AssociationWords[state.IsLastWord ? "WordAssoc_SeeResult" : "WordAssoc_NextWord"], NativeWordAssociationAccess.Next,
            () => AssociationCommand((presenter, token) => presenter.NextAsync(token)), state.CanAdvance);

    // ---- The checked answers ------------------------------------------------------------------

    private ActivityPage AssociationCheckedPage(NativeWordAssociationState state, List<ComposableNode> notices, bool two, AndroidVisualPalette palette)
    {
        var answers = state.Checked;
        var lines = answers.Select(clue => AssociationWords.Line(clue.Grade!)).ToArray();
        var said = AssociationWords.Checked([.. answers.Select(clue => clue.Grade!)]);
        var title = ActivitySized(NativeWordAssociationAccess.WordScore, WholeWords(said), two ? 26 : 22, palette.Text, FontWeight.SemiBold);
        // TalkBack meets it first, so it says how every answer did; the rows can still be read one by one.
        title.Modifier = Modifier.TestTag(NativeWordAssociationAccess.WordScore)
            .ClearAndSetSemantics(semantics => semantics.Heading().ContentDescription($"{said}. {string.Join(" ", lines.Select(line => line.Said))}"));
        var rows = new List<ComposableNode>();
        for (var i = 0; i < lines.Length; i++)
        {
            if (i > 0)
                rows.Add(new HorizontalDivider { Color = palette.Border });
            rows.Add(AssociationRow(answers[i].AccessibilityId, lines[i], two, palette));
        }
        var buttons = ActivityPair(AssociationScreen, Action(AssociationWords["WordAssoc_AddMore"], NativeWordAssociationAccess.AddMore,
            () => AssociationCommand((presenter, token) => presenter.AddMoreAsync(token)), true, primary: false), NextAssociation(state));
        List<ComposableNode> top = [.. notices, AssociationProgress(state, tight: false, palette)];
        return two ? new(room => new([.. top, title], [AssociationWord(state, room, 88, two, null, palette)], []), _ => new([], rows, []), buttons)
            : new(room => new([.. top, AssociationWord(state, room, 58, two, title, palette)], rows, []), null, buttons);
    }

    /// <summary>An answer with its points, or that there is no link, and why. One element to TalkBack.</summary>
    private ComposableNode AssociationRow(string id, AssociationLine line, bool two, AndroidVisualPalette palette)
    {
        var color = line.IsRelated ? palette.Success : palette.Wrong;
        var row = new Column(Arrangement.SpacedBy(2))
        {
            Modifier.FillMaxWidth().TestTag(id).ClearAndSetSemantics(line.Said),
            ActivityBeside(Modifier.FillMaxWidth(), 12,
                new Box { ActivityStacks ? Modifier.FillMaxWidth() : Modifier.Weight(1f), SentenceOrMarked(id + ".text", line.Text, line.Marked, ActivityDp(two ? 24 : 21), SquareTone.Right, palette) },
                new Row(Arrangement.SpacedBy(6), Alignment.Vertical.CenterVertically)
                {
                    new Icon(line.IsRelated ? Icons.Default.Check : Icons.Default.Close, null) { Modifier = Modifier.Size(20), Tint = color },
                    ActivitySized(id + ".points", AssociationWords.PointCount(line.Points), ActivityLabelSize, color, FontWeight.SemiBold),
                }),
        };
        if (line.Why is { } why)
            row.Add(ActivitySmall(id + ".explanation", why, palette));
        return row;
    }

    // ---- The end of the round -----------------------------------------------------------------

    private ActivityPage AssociationFinishPage(NativeWordAssociationState state, List<ComposableNode> notices, bool two, AndroidVisualPalette palette)
    {
        const string id = NativeWordAssociationAccess.Summary;
        var said = AssociationWords.Finish(state.Words, state.Best);
        List<ComposableNode> message = [ActivityMessage(id, said.Title, two, palette)];
        if (said.Body is { } body)
            message.Add(ActivityUnder(id + ".body", body, two, palette));
        List<ComposableNode> rows = [.. notices];
        if (said.ListTitle is { } list)
            rows.Add(ActivityGroupTitle(id + ".list", list, palette));
        for (var i = 0; i < said.Words.Length; i++)
        {
            var (row, word) = ($"{id}.word.{i}", said.Words[i]);
            if (i > 0)
                rows.Add(new HorizontalDivider { Color = palette.Border });
            var answers = ActivitySmall(row + ".answers", WholeWords(word.Answers), palette);
            rows.Add(new Column(Arrangement.SpacedBy(2))
            {
                Modifier.FillMaxWidth().TestTag(row).ClearAndSetSemantics(SaidInTurn(word.Word, word.Points, word.Answers)),
                ActivityBeside(Modifier.FillMaxWidth(), 12,
                    new Box { ActivityStacks ? Modifier.FillMaxWidth() : Modifier.Weight(1f), ActivitySized(row + ".text", WholeWords(word.Word), 21, palette.Text, FontWeight.SemiBold) },
                    ActivitySized(row + ".points", word.Points, ActivityLabelSize, palette.Text, FontWeight.SemiBold)),
                answers,
            });
        }
        return new(_ => new(ActivityChapterLabel(NativeWordAssociationAccess.Title, said.Label, palette), message, []), _ => new(rows, [], []),
            ActivityPair(AssociationScreen, Action(AssociationWords["Cloze_Finish"], NativeWordAssociationAccess.Done, ExitActivity, !Busy.Value, primary: false),
                Action(AssociationWords.More(NativeWordAssociationPresenter.RoundSize), NativeWordAssociationAccess.PlayAgain,
                    () => AssociationCommand((presenter, token) => presenter.PlayAgainAsync(token)), !Busy.Value)), Chapter: true);
    }
}
