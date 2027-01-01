using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.SwiftUI.Elements;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Services.DailyReview;
using SentenceStudio.Shared.Reading;
using SentenceStudio.Shared.Services;

namespace SentenceStudio.Native.iOS.Views.Activities;

/// <summary>
/// Word Association, in the screen the activities share: the word on one side, what it brings to mind on
/// the other, then how each answer goes with it. Checking and saving are the presenter's.
/// </summary>
internal sealed class WordAssociationComponent : Component, IActivityPage
{
    private readonly ActivityHost _host;
    private readonly NativeWordAssociationPresenter _presenter;
    private readonly AssociationText _text = new(AppController.Text);
    private readonly Announcer _announcer = new();
    private readonly ActivityScreen _screen;
    private readonly TypingLine _line;
    private NativeWordAssociationState _state = new(NativePhase.Loading);

    internal WordAssociationComponent(ActivityHost host)
    {
        _host = host;
        _screen = new(host, new(NativeWordAssociationAccess.Screen, NativeWordAssociationAccess.Subject, NativeWordAssociationAccess.Action, NativeWordAssociationAccess.Title));
        _line = new(host, NativeWordAssociationAccess.Input, () => _state.Draft, Typed, Add);
        _presenter = host.Services.GetRequiredService<NativeWordAssociationPresenter>();
        _presenter.StateChanged += OnStateChanged;
    }

    public string TitleKey => NativeWordAssociationText.Title;

    public bool IsEmpty => _state.Phase == NativePhase.Empty;

    Component IActivityPage.Component => this;

    public async Task OpenAsync(NativeActivityLaunch launch, CancellationToken cancellationToken) =>
        _state = await _presenter.OpenAsync(launch, cancellationToken);

    public async Task ExitAsync(CancellationToken cancellationToken) =>
        _state = await _presenter.ExitAsync(cancellationToken);

    private void OnStateChanged(NativeWordAssociationState state)
    {
        _state = state;
        // The keyboard comes with each word's line, and again after answers that could not be checked.
        _line.FocusFor(state is { IsWriting: true, IsGrading: false } ? state.Index.ToString() : null);
        _host.Publish();
    }

    private void Fire(Func<CancellationToken, Task<NativeWordAssociationState>> action) => _ = FireAsync(action);

    private async Task FireAsync(Func<CancellationToken, Task<NativeWordAssociationState>> action)
    {
        try
        {
            _state = await action(_host.Lifetime);
        }
        catch (OperationCanceledException) when (_host.Lifetime.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            _host.Logger?.LogError(ex, "Word Association action failed.");
            _state = _state with { Notices = [new(NativeMessageKind.Error, NativeText.UnexpectedError)] };
        }
        _host.Publish();
    }

    private void Add()
    {
        if (_state.CanAddClue)
            Fire(_presenter.AddClueAsync);
    }

    private bool Typed(string text)
    {
        _presenter.SetDraft(text);
        _state = _presenter.State;
        return false;
    }

    private string Speech => ReadingText.PassageLanguageTag(_state.TargetLanguage, null) ?? string.Empty;

    protected override Element Body() => _screen.Root(Layout(_state, _host.Style()));

    private Element Layout(NativeWordAssociationState state, AppStyle style)
    {
        var notices = ActivityScreen.Notices(NativeWordAssociationAccess.Notice, state.Notices, style);
        switch (state)
        {
            case { Phase: NativePhase.Idle or NativePhase.Loading }:
                return _screen.Waiting(NativeWordAssociationAccess.Loading, AppController.Text(NativeWordAssociationText.Loading), style, ActivityAsks.Word);
            case { Phase: NativePhase.Ready, IsChecked: true }:
                return CheckedLayout(state, notices, style);
            case { Phase: NativePhase.Ready }:
                return WriteLayout(state, notices, style);
            case { Phase: NativePhase.Summary }:
                return FinishLayout(state, notices, style);
        }
        var error = AppController.Text(state.ErrorKey ?? NativeWordAssociationText.NoVocabulary);
        return _screen.Plain(
            [.. notices, state.Phase == NativePhase.Empty ? style.Text(NativeWordAssociationAccess.Empty, error, TextRole.Title2, heading: true)
                : style.InlineMessage(NativeWordAssociationAccess.Error, error, NativeMessageKind.Error, AppController.Text, compact: true)],
            [style.Button(NativeWordAssociationAccess.EmptyBack, AppController.Text(NativeWordAssociationText.GoBack), _host.Exit, fullWidth: true)]);
    }

    private Element Progress(NativeWordAssociationState state, bool tight, AppStyle style) =>
        RoundParts.Progress(NativeWordAssociationAccess.Progress, state.Marks, _text.Progress(state.Index + 1, state.WordCount), tight, style);

    /// <summary>The word with what it means: under it, or beside it where there is little height.</summary>
    /// <param name="over">Over what it means.</param>
    private Element Word(NativeWordAssociationState state, bool two, Element? over, AppStyle style)
    {
        var word = new AnswerParts(_text.Answers, Speech, style).Word(NativeWordAssociationAccess.Target, state.TargetTerm, two ? 88 : 58, _screen.SubjectWidth(style), SquareTone.Plain, state.TargetTerm);
        List<Element> said = over is null ? [] : [over];
        if (state.NativeTerm is { } meaning)
            said.Add(ActivityScreen.Small(NativeWordAssociationAccess.NativeTerm, meaning, style));
        var beside = new VStack(NativeWordAssociationAccess.Target + ".said") { Spacing = 2, Alignment = HorizontalAlignment.Leading, Children = [.. said] };
        return two || state.TargetTerm.Length > 3
            ? new VStack(NativeWordAssociationAccess.Target + ".word") { Spacing = 10, Alignment = HorizontalAlignment.Leading, Children = [word, beside] }
            : AnswerParts.Beside(NativeWordAssociationAccess.Target + ".word", 14, style, word, beside);
    }

    private Element WriteLayout(NativeWordAssociationState state, List<Element> notices, AppStyle style)
    {
        var two = _screen.TwoPanes(style);
        var tight = _screen.IsShort(style);
        _screen.Typing(NativeWordAssociationAccess.Input, state.Index + 1, style);
        List<Element> top = [.. notices, Progress(state, tight, style)];
        if (!tight)
            top.Add(style.Sized(NativeWordAssociationAccess.Instructions, _text["WordAssoc_Ask"], (two ? 26 : 21) * style.TextScale, 600));
        var width = _screen.AnswerWidth(style);
        var add = style.Button(NativeWordAssociationAccess.Add, _text["WordAssoc_Add"], Add, AppButtonRole.Secondary, state.CanAddClue, customAvailability: true);
        var label = _text["WordAssoc_YourAnswer"];
        List<Element> answer =
        [
            AnswerParts.Beside(NativeWordAssociationAccess.Input + ".row", 12, style,
                _line.Draw(label, Speech, wraps: true, enabled: !state.IsGrading, two ? 36 : 28, width - 80, style).Frame(maxWidth: double.PositiveInfinity), add),
        ];
        var waiting = state.Waiting;
        if (waiting.IsEmpty)
        {
            if (!tight)
                answer.Add(style.Sized(NativeWordAssociationAccess.Input + ".hint", _text["WordAssoc_Hint"], (two ? 19 : ActivityScreen.LabelSize) * style.TextScale).FixedSize(false, true));
            answer.Add(ActivityScreen.Small(NativeWordAssociationAccess.Input + ".double", _text["WordAssoc_HintDouble"], style));
        }
        else
            answer.Add(WordChips.Draw(NativeWordAssociationAccess.Clue + "s", waiting.Select(clue => new WordChip(clue.AccessibilityId + ".remove", clue.Text, _text.Answers.Format("WordAssoc_Remove", clue.Text),
                () => Fire(token => _presenter.RemoveClueAsync(clue.Index, token)), Removes: true)), 20, width, !state.IsGrading, Speech, style));
        return _screen.Practice(top, [Word(state, two, null, style)], answer, [], [Main(state, style)], style);
    }

    private Element Main(NativeWordAssociationState state, AppStyle style) => state switch
    {
        { IsGrading: true } => ActivityParts.BusyButton(NativeWordAssociationAccess.Grade, _text["WordAssoc_Checking"], style),
        { WaitingCount: > 0 and var waiting } => style.Button(NativeWordAssociationAccess.Grade, _text.Check(waiting), () => Fire(_presenter.GradeAsync), fullWidth: true),
        { CanSkip: true } => style.Button(NativeWordAssociationAccess.Skip, _text["WordAssoc_Skip"], () => Fire(_presenter.SkipAsync), AppButtonRole.Secondary, fullWidth: true),
        _ => Next(state, style),
    };

    private Element Next(NativeWordAssociationState state, AppStyle style, string announcement = "") =>
        style.Button(NativeWordAssociationAccess.Next, _text[state.IsLastWord ? "WordAssoc_SeeResult" : "WordAssoc_NextWord"], () => Fire(_presenter.NextAsync), enabled: state.CanAdvance,
            fullWidth: true, customAvailability: true, announcement: announcement, announcementRequest: _announcer.Request(announcement));

    private Element CheckedLayout(NativeWordAssociationState state, List<Element> notices, AppStyle style)
    {
        var two = _screen.TwoPanes(style);
        var answers = state.Checked;
        var lines = answers.Select(clue => _text.Line(clue.Grade!)).ToArray();
        var said = _text.Checked([.. answers.Select(clue => clue.Grade!)]);
        _screen.Shows(state.Index * 100 + answers.Length);
        var title = style.Sized(NativeWordAssociationAccess.WordScore, said, (two ? 26 : 22) * style.TextScale, 600);
        var width = _screen.AnswerWidth(style);
        var rows = new List<Element>();
        for (var i = 0; i < lines.Length; i++)
        {
            var (id, line) = (answers[i].AccessibilityId, lines[i]);
            var color = line.IsRelated ? AppColors.Success : AppColors.Wrong;
            var size = (two ? 24 : 21) * style.TextScale;
            // The points keep their place beside an answer that goes on to the next line.
            var room = ActivityScreen.Stacks(style) ? width : width - 110;
            var text = line.Marked is { } marked ? WordSquares.Sentence(id + ".text", marked, size, room, SquareTone.Right, line.Text, Speech, style)
                : style.Sized(id + ".text", line.Text, size, 600, speechLanguage: Speech).FixedSize(false, true);
            var points = new HStack(id + ".points")
            {
                Spacing = 6,
                Children = [AppStyle.Glyph(id + ".mark", line.IsRelated ? "checkmark" : "xmark", color, size: 14), style.Sized(id + ".points.text", _text.PointCount(line.Points), ActivityScreen.LabelSize * style.TextScale, 600, color)],
            }.FixedSize(true, false);
            List<Element> row = [AnswerParts.Beside(id + ".row", 12, style, text.Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading), points)];
            if (line.Why is { } why)
                row.Add(ActivityScreen.Small(id + ".explanation", why, style));
            rows.Add(new VStack(id) { Spacing = 2, Alignment = HorizontalAlignment.Leading, Children = [.. row] }
                .AccessibilityElement(AccessibilityChildBehavior.Ignore).AccessibilityLabel(line.Said).AccessibilityIdentifier(id));
            if (i < lines.Length - 1)
                rows.Add(new Divider(id + ".divider"));
        }
        var more = style.Button(NativeWordAssociationAccess.AddMore, _text["WordAssoc_AddMore"], () => Fire(_presenter.AddMoreAsync), AppButtonRole.Secondary, fullWidth: true);
        List<Element> top = [.. notices, Progress(state, false, style)];
        if (two)
            top.Add(title);
        return _screen.Practice(top, [Word(state, two, two ? null : title, style)], rows, [],
            [_screen.Pair(style, more, Next(state, style, $"{said}. {string.Join(" ", lines.Select(line => line.Said))}"))], style);
    }

    private Element FinishLayout(NativeWordAssociationState state, List<Element> notices, AppStyle style)
    {
        const string id = NativeWordAssociationAccess.Summary;
        var two = _screen.TwoPanes(style);
        var said = _text.Finish(state.Words, state.Best);
        _screen.Shows(state.WordCount * 100 + 99);
        List<Element> message = [ActivityScreen.Message(id, said.Title, two, style)];
        if (said.Body is { } body)
            message.Add(ActivityScreen.Under(id + ".body", body, two, style));
        var rows = new List<Element>();
        if (said.ListTitle is { } list)
            rows.Add(ActivityScreen.Group(id + ".list", list, style));
        for (var i = 0; i < said.Words.Length; i++)
        {
            var (row, word) = ($"{id}.word.{i}", said.Words[i]);
            if (i > 0)
                rows.Add(new Divider(row + ".divider"));
            rows.Add(new VStack(row)
            {
                Spacing = 2,
                Alignment = HorizontalAlignment.Leading,
                Children =
                [
                    AnswerParts.Beside(row + ".top", 12, style,
                        style.Sized(row + ".text", word.Word, 21 * style.TextScale, 600, speechLanguage: Speech).Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading),
                        style.Sized(row + ".points", word.Points, ActivityScreen.LabelSize * style.TextScale, 600)),
                    ActivityScreen.Small(row + ".answers", word.Answers, style),
                ],
            }.AccessibilityElement(AccessibilityChildBehavior.Combine));
        }
        return _screen.Chapter(new(said.Label, message, []), notices, rows, [],
            [_screen.Pair(style, style.Button(NativeWordAssociationAccess.Done, _text["Cloze_Finish"], _host.Exit, AppButtonRole.Secondary, fullWidth: true),
                style.Button(NativeWordAssociationAccess.PlayAgain, _text.More(NativeWordAssociationPresenter.RoundSize), () => Fire(_presenter.PlayAgainAsync), fullWidth: true))], style, lists: true);
    }

    public void Dispose()
    {
        _presenter.StateChanged -= OnStateChanged;
        _presenter.Dispose();
    }
}
