using System.Collections.Immutable;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.SwiftUI.Elements;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Services.DailyReview;
using SentenceStudio.Shared.Reading;
using SentenceStudio.Shared.Services;

namespace SentenceStudio.Native.iOS.Views.Activities;

/// <summary>
/// Cloze, in the screen the activities share: the sentence with its blank and what it means on one side,
/// the word typed or chosen on the other. The sentences, answers and recording are the presenter's.
/// </summary>
internal sealed class ClozeComponent : Component, IActivityPage, IActivityPractice
{
    private const double LabelSize = ActivityScreen.LabelSize;
    private const int CountdownMs = 100;
    private const int SlowAfterSeconds = 8;

    private readonly ActivityHost _host;
    private readonly NativeClozePresenter _presenter;
    private readonly ClozeText _text = new(AppController.Text);
    private readonly Announcer _announcer = new();
    private readonly ActivityScreen _screen;
    private readonly TypingLine _line;
    private NativeClozeState _state = new(NativePhase.Loading);
    private DateTimeOffset? _ticking;
    private DateTimeOffset? _waitingSince;
    private bool _lit;

    internal ClozeComponent(ActivityHost host)
    {
        _host = host;
        _screen = new(host, new(NativeClozeAccess.Screen, NativeClozeAccess.Subject, NativeClozeAccess.Action, NativeClozeAccess.Title));
        _line = new(host, NativeClozeAccess.Answer, () => _state.TypedAnswer, Typed, Submit);
        _presenter = host.Services.GetRequiredService<NativeClozePresenter>();
        _presenter.StateChanged += OnStateChanged;
    }

    public string TitleKey => NativeClozeText.Title;

    Component IActivityPage.Component => this;

    public bool HasPracticed => !_state.Results.IsDefaultOrEmpty;

    public bool IsRoundOver => _state.Phase == NativePhase.Summary;

    public async Task OpenAsync(NativeActivityLaunch launch, CancellationToken cancellationToken) =>
        _state = await _presenter.OpenAsync(launch, cancellationToken);

    public async Task ExitAsync(CancellationToken cancellationToken) =>
        _state = await _presenter.ExitAsync(cancellationToken);

    private void OnStateChanged(NativeClozeState state)
    {
        _state = state;
        // The keyboard comes with the line, and again when the word has to be typed after a miss.
        _line.FocusFor(state.Types ? $"{state.Generation}:{state.MustRetype}" : null);
        if (state.Phase == NativePhase.Loading && _waitingSince is null)
            _ = WaitAsync();
        if (state.FeedbackStartedAt is { } started && _ticking != started)
            _ = TickAsync(started);
        _host.Publish();
    }

    /// <summary>Draws the filling button on while the wait lasts.</summary>
    private async Task TickAsync(DateTimeOffset started)
    {
        _ticking = started;
        while (_state.FeedbackStartedAt == started && !_host.Lifetime.IsCancellationRequested)
        {
            await Task.Delay(CountdownMs);
            _host.Publish();
        }
    }

    // Commands do not take the controller's busy gate: the wait after a right answer must not disable Back.
    private void Fire(Func<CancellationToken, Task<NativeClozeState>> action) => _ = FireAsync(action);

    private async Task FireAsync(Func<CancellationToken, Task<NativeClozeState>> action)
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
            _host.Logger?.LogError(ex, "Cloze action failed.");
            _state = _state with { ErrorKey = NativeText.UnexpectedError };
        }
        _host.Publish();
    }

    private void Submit()
    {
        if (!string.IsNullOrWhiteSpace(_state.TypedAnswer))
            Fire(_presenter.SubmitAsync);
    }

    /// <summary>Takes what was typed. It is drawn again for each letter, which stands in the blank as well.</summary>
    private bool Typed(string text)
    {
        _presenter.SetTypedAnswer(text);
        _state = _presenter.State;
        return true;
    }

    private string Speech => ReadingText.PassageLanguageTag(_state.Language, null) ?? string.Empty;

    private AnswerParts Parts(AppStyle style) => new(_text.Answers, Speech, style);

    protected override Element Body() => _screen.Root(Layout(_state, _host.Style()));

    private Element Layout(NativeClozeState state, AppStyle style)
    {
        _screen.Steady = false;
        switch (state.Phase)
        {
            case NativePhase.Idle or NativePhase.Loading:
                return WaitLayout(style);
            case NativePhase.Ready when state.Total > 0:
                return SentenceLayout(state, style);
            case NativePhase.Summary:
                return SummaryLayout(state, style);
        }
        // Nothing to ask, sentences that could not be written, or no owner: only going back is left.
        var error = AppController.Text(state.ErrorKey ?? NativeClozeText.NoSentences);
        return _screen.Plain(
            [state.Phase == NativePhase.Empty ? style.Text(NativeClozeAccess.Empty, error, TextRole.Title2, heading: true)
                : style.InlineMessage(NativeClozeAccess.Error, error, NativeMessageKind.Error, AppController.Text, compact: true)],
            [style.Button(NativeClozeAccess.EmptyBack, AppController.Text(NativeClozeText.GoBack), _host.Exit, fullWidth: true)]);
    }

    /// <summary>
    /// While the sentences are written: the screen they will be on, with where the text will stand. It takes some
    /// seconds, so it says what is being done, and after a while that it goes on.
    /// </summary>
    private Element WaitLayout(AppStyle style)
    {
        const string id = NativeClozeAccess.Loading;
        var two = _screen.TwoPanes(style);
        var lit = _lit && !NativeMotion.IsReduced;
        var (asked, answer) = (_screen.SubjectWidth(style), _screen.AnswerWidth(style));
        var points = (two ? 32 : 28) * style.TextScale;
        Element Bar(string name, double share, double height, double width) => ActivityScreen.Coming($"{id}.{name}", share, height, width, lit);
        var slow = _waitingSince is { } since && DateTimeOffset.UtcNow - since > TimeSpan.FromSeconds(SlowAfterSeconds);
        return _screen.Practice(
            [
                RoundParts.Progress(id + ".marks", [.. Enumerable.Repeat(VocabQuizMark.Ahead, NativeClozePresenter.SentenceCount)], string.Empty, true, style),
                new HStack(id + ".said")
                {
                    Spacing = 10,
                    Children = [new Progress(id) { Title = string.Empty, AccessibilityText = AppController.Text(NativeClozeText.Loading) }, style.Sized(id + ".text", _text.Answers.Format("Sentence_Making", NativeClozePresenter.SentenceCount), (two ? 22 : 19) * style.TextScale, 600).FixedSize(false, true)],
                },
                ActivityScreen.Small(id + ".slow", slow ? _text["Sentence_MakingSlow"] : " ", style),
            ],
            [Bar("sentence.0", 0.92, points, asked), Bar("sentence.1", 0.6, points, asked), Bar("meaning", 0.74, LabelSize * style.TextScale, asked)],
            [Bar("line", 0.45, 40, answer), new VStack(id + ".rule") { Children = [] }.Frame(maxWidth: double.PositiveInfinity, minHeight: 2, maxHeight: 2).Background(AppColors.Border.ToColor())],
            [], [ActivityScreen.Kept(style.Button(id + ".check", _text["DailyReview_Check"], static () => { }, fullWidth: true))], style);
    }

    private async Task WaitAsync()
    {
        _waitingSince = DateTimeOffset.UtcNow;
        while (_state.Phase is NativePhase.Idle or NativePhase.Loading && !_host.Lifetime.IsCancellationRequested)
        {
            await Task.Delay(900);
            _lit = !_lit;
            _host.Publish();
        }
        _waitingSince = null;
    }

    /// <summary>What went wrong with saving or sound, over whatever is on screen.</summary>
    private static List<Element> Notices(NativeClozeState state, AppStyle style)
    {
        var notices = new List<Element>();
        if (state.ErrorKey is { } error)
            notices.Add(style.InlineMessage(NativeClozeAccess.Error, AppController.Text(error), NativeMessageKind.Error, AppController.Text, compact: true));
        if (state.Notice is { } notice)
            notices.Add(style.InlineMessage(NativeClozeAccess.Notice, notice.Format(AppController.Text), notice.Kind, AppController.Text, compact: true));
        return notices;
    }

    // ---- A sentence ---------------------------------------------------------------------------

    private Element SentenceLayout(NativeClozeState state, AppStyle style)
    {
        var two = _screen.TwoPanes(style);
        var answered = state.Answered;
        var typed = answered?.Typed ?? state.InputMode == NativeClozeInputMode.Text;
        // One column over the keyboard: the sentence, the rows, the line and Check all have to stay in view.
        var tight = state.Types && _screen.IsShort(style);
        var verdict = answered is null ? null : _text.Verdict(answered);
        // A line to type on is brought into view over the keyboard by its focus.
        _screen.Reveals = state.MustRetype && ActivityScreen.Stacks(style) ? NativeClozeAccess.Answer + ".line" : null;
        _screen.Question = state.Types && _screen.Reveals is null ? 0 : state.Generation;
        _screen.Steady = !typed;
        List<Element> top = [.. Notices(state, style), RoundParts.Progress(NativeClozeAccess.Progress, state.Marks, _text.Progress(state.Index + 1, state.Total), tight, style)];
        if (verdict is null)
        {
            if (!tight)
                top.Add(ActivityScreen.Title(NativeClozeAccess.Instruction, _text.Question(typed), two, style, lines: two ? 2 : 1));
        }
        // A typed miss says it with the rows; the sentence takes the room.
        else if (verdict.IsRight || !typed)
            top.Add(ActivityScreen.Title(NativeClozeAccess.Feedback, verdict.Title, two, style, verdict.IsRight ? AppColors.Success : null, Speech, two ? 2 : 1));
        return _screen.Practice(top, About(state, two, tight, style), typed ? TypedAnswer(state, two, style) : Choices(state, two, style),
            Explained(state, verdict, two, tight, style), Buttons(state, verdict, style), style);
    }

    private List<Element> About(NativeClozeState state, bool two, bool tight, AppStyle style)
    {
        var width = _screen.SubjectWidth(style);
        var retypes = tight && state.MustRetype;
        // Missed, over the keyboard, the rows say the word: what the sentence means is enough beside them.
        var points = (tight ? 24 : two ? 32 : 28) * (tight ? Math.Min(style.TextScale, 1.3) : style.TextScale);
        List<Element> lines = retypes && state.Translation.Length > 0 ? [] : [Sentence(state, points, width, style)];
        if (state.Translation.Length > 0)
            lines.Add(style.Sized(NativeClozeAccess.Translation, state.Translation, LabelSize * (tight ? Math.Min(style.TextScale, 1.3) : style.TextScale), color: AppColors.Secondary));
        var beside = _screen.Steady && !two && !ActivityScreen.Stacks(style) && lines.Count > 1;
        if ((state.Answered is not null || _screen.Steady) && !tight)
        {
            Element hear = AnswerParts.Circle(NativeClozeAccess.Hear, state.Sound switch
            {
                NativeClozeSound.Playing => "stop.fill", NativeClozeSound.Loading => "ellipsis", _ => "speaker.wave.2.fill",
            }, _text.Answers.Format("DailyReview_Hear", state.DisplaySentence), () => Fire(_presenter.HearAsync));
            // With choices its place is there before it is; in one column that is beside the meaning.
            if (state.Answered is null)
                hear = ActivityScreen.Kept(hear);
            if (beside)
                lines[^1] = new HStack(NativeClozeAccess.Translation + ".row") { Spacing = 10, Children = [lines[^1].FixedSize(false, true).Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading), hear] };
            else
                lines.Add(hear);
        }
        return lines;
    }

    /// <summary>
    /// The sentence with its blank, which holds what is typed so far; once answered, with the right word in it.
    /// The blank is as wide for every word, so it does not tell how long the word is. With choices it is as wide as the
    /// widest of them, also once it is filled, so the sentence keeps its lines.
    /// </summary>
    private Element Sentence(NativeClozeState state, double points, double width, AppStyle style)
    {
        var typed = state.Types ? state.TypedAnswer.Trim() : string.Empty;
        var filled = state.Answered?.Sentence.Word;
        var choosing = _screen.Steady && !state.Options.IsDefaultOrEmpty;
        var blankWidth = Math.Min(width, choosing ? state.Options.Max(option => WordSquares.Wide(option, points)) : points * 3.4);
        var words = new List<List<(string Text, bool Blank)>> { new() };
        for (var i = 0; i < state.Around.Length; i++)
        {
            if (i > 0)
                words[^1].Add((filled ?? typed, true));
            var parts = state.Around[i].Split(' ');
            for (var at = 0; at < parts.Length; at++)
            {
                if (at > 0)
                    words.Add([]);
                if (parts[at].Length > 0)
                    words[^1].Add((parts[at], false));
            }
        }
        var spoken = filled is null ? state.DisplaySentence.Replace(NativeClozeChallenge.BlankMarker, AppController.Text(NativeClozeText.Blank), StringComparison.Ordinal) : state.DisplaySentence;
        // A word wider than the line goes on to the next one inside its place.
        double Place(string text) => Math.Min(width, Math.Max(blankWidth, WordSquares.Wide(text, points)));
        double Wide((string Text, bool Blank) part) => part.Blank && (filled is null || choosing) ? Place(part.Text) : WordSquares.Wide(part.Text, points);
        return WordSquares.Flow(NativeClozeAccess.Sentence, words.Where(word => word.Count > 0).SelectMany((word, index) =>
        {
            // A word wider than the line, or a sentence written without spaces, goes on to the next line between its letters.
            var pieces = word.Sum(Wide) <= width ? [word]
                : word.SelectMany(part => part.Blank ? [part] : WordSquares.Pieces(part.Text).Select(piece => (piece, false))).Select(part => new List<(string Text, bool Blank)> { part }).ToList();
            return pieces.Select((piece, at) => (Width: piece.Sum(Wide), Glued: at > 0,
                Parts: piece.Select((part, i) => Part($"{NativeClozeAccess.Sentence}.{index}.{at}.{i}", part.Text, part.Blank)).ToArray()));
        }), points, width, spoken);

        Element Part(string id, string text, bool blank) => !blank ? style.Sized(id, text, points, 600, speechLanguage: Speech)
            : filled is not null && !choosing ? style.Sized(id, text, points, 700, AppColors.Success, Speech)
            : new VStack(id)
            {
                Spacing = 0,
                Alignment = HorizontalAlignment.Leading,
                Children =
                [
                    style.Sized(id + ".typed", text.Length == 0 ? " " : text, points, filled is null ? 600 : 700, filled is null ? AppColors.PrimaryText : AppColors.Success, Speech).FixedSize(false, true),
                    new VStack(id + ".rule") { Children = [] }.Frame(maxWidth: double.PositiveInfinity, minHeight: 2, maxHeight: 2).Background((filled is null ? AppColors.PrimaryText : AppColors.Success).ToColor()),
                ],
            }.Frame(width: Place(text));
    }

    // ---- The answer ---------------------------------------------------------------------------

    private List<Element> TypedAnswer(NativeClozeState state, bool two, AppStyle style)
    {
        var width = _screen.AnswerWidth(style);
        Element Line(double size, double room) => _line.Draw(_text.Question(typed: true), Speech, wraps: false, enabled: state.Types, size, room, style);
        var wanted = two ? 76 : style.ViewportWidth >= NativeAdaptiveLayout.ActivityColumnWidth ? 104 : 58;
        return state.Answered switch
        {
            null => [Line(56, width)],
            { IsRight: true } right => [Parts(style).Right(NativeClozeAccess.Answer, right.Answer, wanted * 1.2, width)],
            var missed => Parts(style).Missed(NativeClozeAccess.Answer, new(missed.Answer, missed.Sentence.Word, AnswerComparison.Of(missed.Answer, missed.Sentence.Word)),
                wanted, width, _screen.AnswerHeight(style), two, state.MustRetype ? Line : null),
        };
    }

    private List<Element> Choices(NativeClozeState state, bool two, AppStyle style)
    {
        var parts = Parts(style);
        return [.. (state.Options.IsDefault ? [] : state.Options).Select((option, index) =>
        {
            var (right, wrong) = ClozeRound.MarkOf(option, state.Answered);
            return parts.Listed($"{NativeClozeAccess.Choice}.{index}", option, right, wrong, hidden: false, option, enabled: !state.IsGraded, two,
                () => Fire(token => _presenter.ChooseAsync(option, token)), low: state.Options.Length > 4);
        })];
    }

    private List<Element> Explained(NativeClozeState state, VocabQuizVerdict? verdict, bool two, bool tight, AppStyle style)
    {
        if (verdict is null || state.Answered is not { } answered)
            return [];
        var size = (two ? 20 : 18) * style.TextScale;
        var lines = new List<Element>();
        // One column with choices has no room to spare: both are small and close together. They stay two texts, as the
        // sentence is read in its own language.
        if (verdict is { Caption: { } said, Detail: { } wrong } && _screen.Steady && !two)
            return [new VStack(NativeClozeAccess.Feedback + ".chosen")
            {
                Spacing = 2,
                Alignment = HorizontalAlignment.Leading,
                Children =
                [
                    ActivityScreen.Small(NativeClozeAccess.Feedback + ".caption", said, style),
                    style.Sized(NativeClozeAccess.Feedback + ".detail", wrong, LabelSize * style.TextScale, speechLanguage: Speech).FixedSize(false, true),
                ],
            }];
        if (verdict is { Caption: { } caption, Detail: { } detail })
            return [Parts(style).Small(NativeClozeAccess.Feedback + ".caption", caption), style.Sized(NativeClozeAccess.Feedback + ".detail", detail, (two ? 22 : 19) * style.TextScale, 600, speechLanguage: Speech)];
        if (_text.Difference(answered) is { } difference && !(tight && state.IsWrongAgain))
            lines.Add(style.Sized(NativeClozeAccess.Feedback, difference, size, 600));
        if (state.MustRetype && (!tight || state.IsWrongAgain))
            lines.Add(style.Sized(NativeClozeAccess.Feedback + ".go-on", _text["VocabQuiz_TypeToGoOn"], LabelSize * style.TextScale, state.IsWrongAgain ? 600 : 400,
                state.IsWrongAgain ? AppColors.Danger : AppColors.Secondary));
        return lines;
    }

    private Element[] Buttons(NativeClozeState state, VocabQuizVerdict? verdict, AppStyle style)
    {
        var announcement = verdict is null ? string.Empty
            : state.IsWrongAgain ? _text["VocabQuiz_TypeToGoOn"]
            : state.Answered is { IsRight: false, Typed: true } && !state.MustRetype ? _text["DailyReview_Correct"]
            : state.Answered is { IsRight: false, Typed: true } missed
                ? $"{_text.Answers.Format("DailyReview_YouWroteSpoken", missed.Answer)} {_text.Answers.Format("DailyReview_CorrectAnswerSpoken", missed.Sentence.Word)} {_text.Difference(missed)}".Trim()
                : $"{verdict.Title}. {verdict.Caption} {verdict.Detail}".Trim();
        Element Check() => style.Button(NativeClozeAccess.Submit, _text["DailyReview_Check"], Submit, enabled: !string.IsNullOrWhiteSpace(state.TypedAnswer),
            fullWidth: true, customAvailability: true, announcement: announcement, announcementRequest: _announcer.Request(announcement));
        if (state.MustRetype)
            return [Check()];
        if (state.IsGraded)
        {
            var title = _text["DailyReview_Next"];
            void Next() => Fire(_presenter.NextAsync);
            return [RoundParts.Waited(state.FeedbackStartedAt, state.AutoAdvanceDurationMs) is { } done
                ? RoundParts.Filling(NativeClozeAccess.Next, title, Next, true, done, announcement, _announcer.Request(announcement), style)
                : style.Button(NativeClozeAccess.Next, title, Next, fullWidth: true, announcement: announcement, announcementRequest: _announcer.Request(announcement))];
        }
        void Toggle() => Fire(_presenter.ToggleModeAsync);
        return state.InputMode == NativeClozeInputMode.Text
            ? [_screen.Pair(style, style.Button(NativeClozeAccess.ShowChoices, _text["Cloze_ShowChoices"], Toggle, AppButtonRole.Secondary, fullWidth: true), Check())]
            : [style.Button(NativeClozeAccess.TypeInstead, _text["Cloze_TypeInstead"], Toggle, AppButtonRole.Secondary, fullWidth: true)];
    }

    // ---- The end of the round -----------------------------------------------------------------

    private Element SummaryLayout(NativeClozeState state, AppStyle style)
    {
        const string id = NativeClozeAccess.Summary;
        var two = _screen.TwoPanes(style);
        var said = _text.Summary(state.Results);
        List<Element> message = [ActivityScreen.Message(id, said.Title, two, style)];
        if (said.Body is { } body)
            message.Add(ActivityScreen.Under(id + ".again", body, two, style));
        var rows = new List<Element>();
        if (!said.Missed.IsEmpty)
            rows.Add(ActivityScreen.Group(id + ".missed.title", _text["Cloze_ReadAgain"], style));
        for (var i = 0; i < said.Missed.Length; i++)
        {
            var (row, missed) = ($"{id}.missed.{i}", said.Missed[i]);
            rows.Add(new VStack(row)
            {
                Spacing = 2,
                Alignment = HorizontalAlignment.Leading,
                Children =
                [
                    style.Sized(row + ".sentence", missed.Sentence, 20 * style.TextScale, 600, speechLanguage: Speech).FixedSize(false, true),
                    style.Sized(row + ".translation", missed.Translation, LabelSize * style.TextScale, color: AppColors.Secondary).FixedSize(false, true),
                    style.Sized(row + ".answered", missed.Answered, LabelSize * style.TextScale, color: AppColors.Danger).FixedSize(false, true),
                ],
            }.AccessibilityElement(AccessibilityChildBehavior.Combine));
            if (i < said.Missed.Length - 1)
                rows.Add(new Divider(row + ".divider"));
        }
        if (!said.Right.IsEmpty)
            rows.AddRange(
            [
                ActivityScreen.Group(id + ".right.title", _text.RightCount(said.Right.Length), style),
                style.Sized(id + ".right.words", string.Join(", ", said.Right), LabelSize * style.TextScale, speechLanguage: Speech).FixedSize(false, true),
            ]);
        return _screen.Chapter(new(said.Label, message, []), Notices(state, style), rows, [],
            [_screen.Pair(style, style.Button(NativeClozeAccess.Done, _text["Cloze_Finish"], _host.Exit, AppButtonRole.Secondary, fullWidth: true),
                style.Button(NativeClozeAccess.ContinuePractice, _text.More(NativeClozePresenter.SentenceCount), () => Fire(_presenter.ContinuePracticeAsync), fullWidth: true))], style, lists: true);
    }

    public void Dispose()
    {
        _presenter.StateChanged -= OnStateChanged;
        _presenter.Dispose();
    }
}
