using AndroidX.Compose;
using AndroidX.Compose.Runtime;
using AndroidX.Compose.UI.Text.Input;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Native;
using SentenceStudio.Services.DailyReview;
using SentenceStudio.Shared.Services;

namespace SentenceStudio.Native.Android;

/// <summary>
/// Cloze (iOS ClozeComponent), on the screen the activities share: the sentence with its blank and what it
/// means on one side, the word typed or chosen on the other. The sentences, answers and recording are the presenter's.
/// </summary>
internal sealed partial class AndroidSliceShell
{
    private static readonly ActivityScreenIds ClozeScreen = new(NativeClozeAccess.Screen, NativeClozeAccess.Subject, NativeClozeAccess.Action);

    private static readonly ClozeText ClozeWords = new(Localize);

    private NativeClozePresenter? _cloze;

    internal NativeClozeState Cloze { get; private set; } = new(NativePhase.Loading);

    /// <summary>The answer being typed; the blank of the sentence shows it too. A Compose TextFieldValue keeps Korean composition local.</summary>
    internal MutableState<TextFieldValue> ClozeAnswer { get; } = new(ComposeExtensions.NewTextFieldValue(string.Empty));

    /// <summary>The right word typed again after a miss: another field, with its own text.</summary>
    internal MutableState<TextFieldValue> ClozeRetype { get; } = new(ComposeExtensions.NewTextFieldValue(string.Empty));

    private async Task OpenClozeAsync(NativeActivityLaunch launch, CancellationToken cancellationToken)
    {
        if (ActivityServices is not { } services)
            return;
        var presenter = services.GetRequiredService<NativeClozePresenter>();
        presenter.StateChanged += OnClozeChanged;
        _cloze = presenter;
        Publish(() =>
        {
            Cloze = new(NativePhase.Loading);
            ClearClozeDrafts();
        });
        var state = await presenter.OpenAsync(launch, cancellationToken);
        Publish(() => ShowCloze(presenter, state));
    }

    private async Task ExitClozeAsync(CancellationToken cancellationToken)
    {
        if (_cloze is { } presenter)
            await presenter.ExitAsync(cancellationToken);
    }

    private void ReleaseCloze()
    {
        if (_cloze is { } presenter)
        {
            presenter.StateChanged -= OnClozeChanged;
            presenter.Dispose();
        }
        _cloze = null;
    }

    private void OnClozeChanged(NativeClozeState state)
    {
        if (_cloze is { } presenter)
            Publish(() => ShowCloze(presenter, state));
    }

    private void ShowCloze(NativeClozePresenter presenter, NativeClozeState state)
    {
        if (!ReferenceEquals(_cloze, presenter))
            return;
        // Another sentence, or none: what was typed for the last one goes.
        if (state.Generation != Cloze.Generation)
            ClearClozeDrafts();
        if (state.Phase is not (NativePhase.Idle or NativePhase.Loading))
            _clozeWaitingSince = null;
        Cloze = state;
    }

    private void ClearClozeDrafts() =>
        ClozeAnswer.Value = ClozeRetype.Value = ComposeExtensions.NewTextFieldValue(string.Empty);

    /// <summary>Commands do not take the shell's busy gate: the wait after a right answer must not disable Back. The presenter serializes them.</summary>
    private void ClozeCommand(Func<NativeClozePresenter, CancellationToken, Task<NativeClozeState>> command)
    {
        if (_cloze is { } presenter)
            _ = RunClozeAsync(presenter, command);
    }

    private async Task RunClozeAsync(NativeClozePresenter presenter,
        Func<NativeClozePresenter, CancellationToken, Task<NativeClozeState>> command)
    {
        try
        {
            var state = await command(presenter, _lifetime.Token);
            Publish(() => ShowCloze(presenter, state));
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            ShowFailure(ex);
        }
    }

    /// <summary>The presenter's own state says which field counts: a second Return after a miss finds the empty one, not the missed answer.</summary>
    private void SubmitCloze() => ClozeCommand((presenter, token) =>
    {
        presenter.SetTypedAnswer((presenter.State.MustRetype ? ClozeRetype : ClozeAnswer).Value.Text);
        return presenter.SubmitAsync(token);
    });

    private void NextCloze() => ClozeCommand((presenter, token) => presenter.NextAsync(token));

    private void ToggleClozeMode() => ClozeCommand((presenter, token) => presenter.ToggleModeAsync(token));

    // ---- The screen ---------------------------------------------------------------------------

    private ComposableNode RenderCloze(AndroidVisualPalette palette)
    {
        var state = Cloze;
        return RenderActivityScreen(ClozeScreen, ScreenHeader(Localize(NativeClozeText.Title), palette, back: true, backAutomationId: NativeClozeAccess.Back),
            two => ClozePage(state, two, palette), state.Types,
            // An answered choice leaves the page where the learner has it.
            ClozeIsTyped(state) ? $"{state.Phase}:{state.Generation}:{state.IsGraded}:{state.MustRetype}" : $"{state.Phase}:{state.Generation}", palette);
    }

    private ActivityPage ClozePage(NativeClozeState state, bool two, AndroidVisualPalette palette)
    {
        switch (state.Phase)
        {
            case NativePhase.Idle or NativePhase.Loading:
                return ClozeWaitPage(two, palette);
            case NativePhase.Ready when state.Total > 0:
                return ClozeSentencePage(state, two, palette);
            case NativePhase.Summary:
                return ClozeSummaryPage(state, two, palette);
        }
        // Nothing to ask, sentences that could not be written, or no owner: only going back is left.
        var error = Localize(state.ErrorKey ?? NativeClozeText.NoSentences);
        return ActivityPlain(
            [state.Phase == NativePhase.Empty ? ActivityTitle(NativeClozeAccess.Empty, error, 22, palette.Text)
                : MessageBlock(error, NativeMessageKind.Error, palette, NativeClozeAccess.Error, compact: true)],
            [Action(Localize(NativeClozeText.GoBack), NativeClozeAccess.EmptyBack, ExitActivity, !Busy.Value)]);
    }

    /// <summary>What went wrong with saving or sound, over whatever is on screen.</summary>
    private static List<ComposableNode> ClozeNotices(NativeClozeState state, AndroidVisualPalette palette)
    {
        var notices = new List<ComposableNode>();
        if (state.ErrorKey is { } error)
            notices.Add(MessageBlock(Localize(error), NativeMessageKind.Error, palette, NativeClozeAccess.Error, compact: true));
        if (state.Notice is { } notice)
            notices.Add(MessageBlock(notice.Format(Localize), notice.Kind, palette, NativeClozeAccess.Notice, compact: true));
        return notices;
    }

    private static bool ClozeIsTyped(NativeClozeState state) => state.Answered?.Typed ?? state.InputMode == NativeClozeInputMode.Text;

    // ---- The wait -----------------------------------------------------------------------------

    private static readonly TimeSpan ClozeIsSlow = TimeSpan.FromSeconds(8);

    /// <summary>When the wait for sentences began; a fold in the middle of it does not begin it again.</summary>
    private DateTimeOffset? _clozeWaitingSince;

    /// <summary>
    /// While the sentences are written: the screen they will be on, with where the text will stand. It takes
    /// some seconds, so it says what is being done, and after a while that it goes on.
    /// </summary>
    private ActivityPage ClozeWaitPage(bool two, AndroidVisualPalette palette)
    {
        const string id = NativeClozeAccess.Loading;
        var since = _clozeWaitingSince ??= DateTimeOffset.UtcNow;
        var points = ActivityDp(two ? 32 : 28);
        var making = ActivitySized(id + ".text", ClozeWords.Answers.Format("Sentence_Making", NativeClozePresenter.SentenceCount), two ? 22 : 19, palette.Text, FontWeight.SemiBold);
        making.Modifier = Modifier.Weight(1f).TestTag(id + ".text");
        List<ComposableNode> said =
        [
            RoundProgress(id + ".marks", [.. Enumerable.Repeat(VocabQuizMark.Ahead, NativeClozePresenter.SentenceCount)], string.Empty, bare: true, palette),
            new Row(Arrangement.SpacedBy(12), Alignment.Vertical.CenterVertically)
            {
                Modifier.FillMaxWidth().TestTag(id).Semantics(mergeDescendants: true, _ => { }),
                new CircularProgressIndicator { Modifier = Modifier.Size(24) },
                making,
            },
            new Composed(composer =>
            {
                var slow = composer.Remember(() => new MutableState<bool>(DateTimeOffset.UtcNow - since >= ClozeIsSlow));
                composer.Effect(AndroidEffectKey.Of(id + ".slow", since.UtcTicks), async cancellationToken =>
                {
                    if (ClozeIsSlow - (DateTimeOffset.UtcNow - since) is { Ticks: > 0 } left)
                        await Task.Delay(left, cancellationToken);
                    slow.Value = true;
                });
                return ActivitySmall(id + ".slow", slow.Value ? ClozeWords["Sentence_MakingSlow"] : " ", palette);
            }),
        ];
        List<ComposableNode> asked = [ComingText(id + ".sentence.0", 0.92f, points, palette), ComingText(id + ".sentence.1", 0.6f, points, palette),
            ComingText(id + ".meaning", 0.74f, ActivityDp(ActivityLabelSize), palette)];
        List<ComposableNode> answer = [ComingText(id + ".line", 0.45f, 40, palette), new Box { Modifier.FillMaxWidth().Height(2).Background(palette.Border) }];
        List<ComposableNode> check = [KeptPlace(Action(ClozeWords["DailyReview_Check"], id + ".check", () => { }, false))];
        return two ? new(_ => new(said, asked, []), _ => new([], answer, []), check) : new(_ => new([.. said, .. asked], answer, []), null, check);
    }

    /// <summary>Where a line of text will stand. It grows lighter and darker; without motion it stays still.</summary>
    /// <param name="share">Of the width there is.</param>
    private static ComposableNode ComingText(string id, float share, double height, AndroidVisualPalette palette) => new Composed(composer =>
    {
        const double seconds = 1.8;
        double Lit() => 0.62 - 0.28 * Math.Cos(DateTimeOffset.UtcNow.TimeOfDay.TotalSeconds / seconds * 2 * Math.PI);
        var moves = global::Android.Animation.ValueAnimator.AreAnimatorsEnabled();
        var lit = composer.Remember(() => new MutableState<float>(moves ? (float)Lit() : 0.6f));
        composer.Effect(AndroidEffectKey.Of(id, moves), async cancellationToken =>
        {
            while (moves)
            {
                await Task.Delay(50, cancellationToken);
                lit.Value = (float)Lit();
            }
        });
        return new Box { Modifier.FillMaxWidth(share).Height((float)height).Background(palette.Border.WithOpacity(lit.Value), Shape.RoundedCorners(6)).TestTag(id) };
    });

    // ---- A sentence ---------------------------------------------------------------------------

    private ActivityPage ClozeSentencePage(NativeClozeState state, bool two, AndroidVisualPalette palette)
    {
        var typed = ClozeIsTyped(state);
        var verdict = state.Answered is { } answered ? ClozeWords.Verdict(answered) : null;
        var buttons = ClozeButtons(state, palette);
        List<ComposableNode> Top(bool tight)
        {
            List<ComposableNode> top = [.. ClozeNotices(state, palette),
                RoundProgress(NativeClozeAccess.Progress, state.Marks, ClozeWords.Progress(state.Index + 1, state.Total), tight, palette)];
            if (verdict is null)
            {
                if (!tight)
                    top.Add(SteadyTitle(NativeClozeAccess.Instruction, ClozeWords.Question(typed), two, palette.Text));
            }
            // A typed miss says it with the rows; the sentence takes the room.
            else if (verdict.IsRight || !typed)
                top.Add(SteadyTitle(NativeClozeAccess.Feedback, verdict.Title, two, verdict.IsRight ? palette.Success : palette.Text));
            return top;
        }
        if (two)
        {
            // Over the keyboard of a phone on its side there is room for two lines, as in the quiz.
            var flat = state.Types && NativeAdaptiveLayout.ActivityIsShort(WindowHeightDp, WindowFontScale);
            return new(_ => new(Top(flat), ClozeAbout(state, two, flat, palette), ClozeExplained(state, verdict, two, flat, palette)),
                room => new([], !typed ? ClozeChoices(state, verdict, room, two, palette)
                    : flat ? FlatAnswer(NativeClozeAccess.Answer, ClozeMissed(state), room, buttons, oneButton: state.MustRetype, dp => ClozeLine(state, dp, palette), palette)
                    : ClozeTyped(state, room, two, palette), []), flat ? [] : buttons, Flat: flat, Steady: !typed);
        }
        // The choices stand on the buttons, and what is said of the answer has the space over them.
        if (!typed)
            return new(room => new([.. Top(tight: false), .. ClozeAbout(state, two, tight: false, palette), SteadyExplained(ClozeExplained(state, verdict, two, tight: false, palette))], [], ClozeChoices(state, verdict, room, two, palette)), null, buttons);
        return new(room =>
        {
            // Over the keyboard the sentence, the rows, the line and Check all have to stay in view.
            var tight = state.Types && room.Height < ShortActivity * WindowFontScale;
            return new([.. Top(tight), .. ClozeAbout(state, two, tight, palette)],
                ClozeTyped(state, room, two, palette), ClozeExplained(state, verdict, two, tight, palette));
        }, null, buttons);
    }

    private List<ComposableNode> ClozeAbout(NativeClozeState state, bool two, bool tight, AndroidVisualPalette palette)
    {
        // Short of room the question grows less than the learner's text size, so the answer stays in view.
        double Size(double sp) => tight ? Math.Min(ActivityDp(sp), sp * 1.3) : ActivityDp(sp);
        // Missed, over the keyboard, the rows say the word: what the sentence means is enough beside them.
        List<ComposableNode> lines = tight && state.MustRetype && state.Translation.Length > 0 ? []
            : [ClozeSentence(state, Size(tight ? 24 : two ? 32 : 28), palette)];
        var means = state.Translation.Length > 0
            ? ActivityFixed(NativeClozeAccess.Translation, state.Translation, Size(ActivityLabelSize), palette.SecondaryText) : null;
        // It gives the word away, so before a choice is made there is only its place.
        var hear = tight || ClozeIsTyped(state) && !state.IsGraded ? null : !state.IsGraded ? KeptPlace(new Spacer(Modifier.Size(AndroidVisualTheme.ControlHeight)))
            : HearButton(NativeClozeAccess.Hear, ClozeWords.Answers.Format("DailyReview_Hear", state.DisplaySentence), state.Sound == NativeClozeSound.Loading,
                state.Sound == NativeClozeSound.Playing, enabled: true, () => ClozeCommand((presenter, token) => presenter.HearAsync(token)), palette);
        // In one column the height is the answer's, so the button stands beside what the sentence means, as in the quiz.
        if (means is not null && hear is not null && !two && !ActivityStacks)
            lines.Add(new Row(Arrangement.SpacedBy(12), Alignment.Vertical.CenterVertically)
            {
                Modifier.FillMaxWidth().TestTag(NativeClozeAccess.Translation + ".row"), new Box { Modifier.Weight(1f), means }, hear,
            });
        else
            lines.AddRange(new ComposableNode?[] { means, hear }.OfType<ComposableNode>());
        return lines;
    }

    /// <summary>
    /// The sentence with its blank, which holds what is typed so far; once answered, with the right word in it.
    /// The blank is as wide for every word, so it does not tell how long the word is. One element to TalkBack.
    /// </summary>
    private ComposableNode ClozeSentence(NativeClozeState state, double dp, AndroidVisualPalette palette)
    {
        const string id = NativeClozeAccess.Sentence;
        var filled = state.Answered?.Sentence.Word;
        var spoken = filled is null ? state.DisplaySentence.Replace(NativeClozeChallenge.BlankMarker, Localize(NativeClozeText.Blank), StringComparison.Ordinal)
            : state.DisplaySentence;
        var flow = new FlowRow { Modifier.FillMaxWidth().TestTag(id).ClearAndSetSemantics(spoken) };
        var word = new List<ComposableNode>();
        var at = 0;
        for (var i = 0; i < state.Around.Length; i++)
        {
            if (i > 0)
                word.Add(filled is not null ? ClozeFilled($"{id}.{at++}", filled, ClozeIsTyped(state) ? null : ClozeBlankWidth(state, dp), dp, palette) : ClozeBlank($"{id}.{at++}", state, dp, palette));
            var parts = state.Around[i].Split(' ');
            for (var part = 0; part < parts.Length; part++)
            {
                if (part > 0)
                    EndWord();
                if (parts[part].Length > 0)
                    word.Add(Part(parts[part], palette.Text, FontWeight.SemiBold));
            }
        }
        EndWord();
        return flow;

        // On one baseline: a full stop after a Korean word comes from another font, with a line of another height.
        Text Part(string value, Color color, FontWeight weight)
        {
            var text = ActivityFixed($"{id}.{at++}", value, dp, color, weight);
            text.Modifier = text.Modifier!.AlignByBaseline();
            return text;
        }

        void EndWord()
        {
            if (word.Count == 0)
                return;
            // Not a row, where a word longer than the line would leave no room for what follows it.
            var whole = new FlowRow { Modifier.AlignByBaseline().Padding(end: (int)(dp * 0.28), bottom: 4) };
            foreach (var part in word)
                whole.Add(part);
            flow.Add(whole);
            word.Clear();
        }
    }

    /// <summary>
    /// The right word in the sentence. After a choice it stands on the rule of the blank, as wide as that was,
    /// so the rest of the sentence stays where it is.
    /// </summary>
    private Text ClozeFilled(string id, string word, float? blank, double dp, AndroidVisualPalette palette)
    {
        var rule = 2 * WindowDensity;
        var text = ActivityFixed(id, word, dp, palette.Success, FontWeight.Bold);
        text.Modifier = blank is not { } width ? Modifier.TestTag(id).AlignByBaseline() : Modifier.TestTag(id).AlignByBaseline().WidthIn(min: width)
            .DrawBehind(scope => scope.DrawRect(palette.Success, new Offset(0, scope.Size.Height - rule), new AndroidX.Compose.Size(scope.Size.Width, rule)));
        return text;
    }

    /// <summary>
    /// The blank is as wide for every word. With the choices on screen it has room for the widest of them,
    /// which says nothing about the right one, and no choice then moves the rest of the sentence.
    /// </summary>
    private static float ClozeBlankWidth(NativeClozeState state, double dp)
    {
        double Ems(string word) => word.Sum(letter => letter >= '\u1100' ? 0.96 : letter == ' ' ? 0.3 : 0.62);
        return (float)(dp * Math.Max(3.4, ClozeIsTyped(state) || state.Options.IsDefaultOrEmpty ? 0 : state.Options.Max(Ems)));
    }

    /// <summary>Only this follows the text, so a letter does not draw the rest of the sentence again.</summary>
    private ComposableNode ClozeBlank(string id, NativeClozeState state, double dp, AndroidVisualPalette palette)
    {
        var rule = 2 * WindowDensity;
        // One of the sentence's own letters, not to be seen, gives the empty blank the height of a typed one: its line stays where it is.
        var letter = state.Around.SelectMany(part => part).FirstOrDefault(char.IsLetter);
        return new Composed(_ =>
        {
            var typed = state.Types ? (ClozeAnswer.Value.Text ?? string.Empty).Trim() : string.Empty;
            var blank = typed.Length > 0 ? ActivityFixed(id, typed, dp, palette.PrimaryText, FontWeight.SemiBold)
                : ActivityFixed(id, letter == default ? " " : letter.ToString(), dp, Color.Transparent, FontWeight.SemiBold);
            blank.Modifier = Modifier.TestTag(id).AlignByBaseline().WidthIn(min: ClozeBlankWidth(state, dp))
                .DrawBehind(scope => scope.DrawRect(palette.PrimaryText, new Offset(0, scope.Size.Height - rule), new AndroidX.Compose.Size(scope.Size.Width, rule)));
            return blank;
        });
    }

    // ---- The answer ---------------------------------------------------------------------------

    private static MissedAnswer? ClozeMissed(NativeClozeState state) => state.Answered is { IsRight: false, Typed: true } missed
        ? new(missed.Answer, missed.Sentence.Word, AnswerComparison.Of(missed.Answer, missed.Sentence.Word)) : null;

    private List<ComposableNode> ClozeTyped(NativeClozeState state, ActivityRoom room, bool two, AndroidVisualPalette palette)
    {
        const string id = NativeClozeAccess.Answer;
        ComposableNode Line(double dp, double width) => ClozeLine(state, Math.Min(dp, width / SyllablesOnALine), palette);
        var wanted = two ? 76 : room.Width >= NativeAdaptiveLayout.ActivityColumnWidth - 2 * AndroidVisualTheme.PagePadding ? 104 : 58;
        if (state.Answered is not { } answered)
            return [Line(ActivityDp(56), room.Width)];
        if (ClozeMissed(state) is { } missed)
            return MissedAnswerRows(id, missed, room, wanted, two, state.MustRetype ? Line : null, palette);
        return [SquaresOrLine(id, [.. AnswerComparison.Cells(answered.Answer).Select(cell => new AnswerCell(cell, true))], AnswerComparison.InSquares(answered.Answer),
            wanted * 1.2 * WindowFontScale, room.Width, SquareTone.Right, ClozeWords.Answers.Format("DailyReview_YouWroteSpoken", answered.Answer), palette)];
    }

    /// <summary>TalkBack goes to the line when it appears, so for a missed answer it first says what was wrong.</summary>
    private ComposableNode ClozeLine(NativeClozeState state, double dp, AndroidVisualPalette palette)
    {
        var again = state.MustRetype;
        var label = !again || state.Answered is not { } missed ? ClozeWords.Question(typed: true)
            : JoinSaid(" ", ClozeWords.Answers.Format("DailyReview_YouWroteSpoken", missed.Answer), ClozeWords.Answers.Format("DailyReview_CorrectAnswerSpoken", missed.Sentence.Word),
                ClozeWords.Difference(missed), ClozeWords["VocabQuiz_TypeToGoOn"]);
        return TypingLine(NativeClozeAccess.Answer, label, $"{state.Generation}", again ? ClozeRetype : ClozeAnswer, wraps: false, again, state.Types, dp,
            () => { }, SubmitCloze, palette);
    }

    private List<ComposableNode> ClozeChoices(NativeClozeState state, VocabQuizVerdict? verdict, ActivityRoom room, bool two, AndroidVisualPalette palette)
    {
        var options = state.Options.IsDefault ? [] : state.Options;
        var height = ChoiceHeight(room, options.Length, two);
        return ChoiceList(NativeClozeAccess.Choice + "s", [.. options.Select((option, index) =>
        {
            var (right, wrong) = ClozeRound.MarkOf(option, state.Answered);
            var chosen = option == state.Answered?.Answer;
            return ListedChoice($"{NativeClozeAccess.Choice}.{index}", option, right, wrong, state.IsGraded, hidden: false, chosen, option,
                chosen ? verdict?.Title : null, enabled: !state.IsGraded, two, height, () => ClozeCommand((presenter, token) => presenter.ChooseAsync(option, token)), palette);
        })]);
    }

    private List<ComposableNode> ClozeExplained(NativeClozeState state, VocabQuizVerdict? verdict, bool two, bool tight, AndroidVisualPalette palette)
    {
        const string id = NativeClozeAccess.Feedback;
        if (verdict is null || state.Answered is not { } answered)
            return [];
        if (verdict is { Caption: { } caption, Detail: { } detail })
            return [ActivitySmall(id + ".caption", caption, palette), ActivityWords(id + ".detail", detail, two ? 22 : 19, palette.Text, FontWeight.SemiBold)];
        var lines = new List<ComposableNode>();
        if (ClozeWords.Difference(answered) is { } difference && !(tight && state.IsWrongAgain))
            lines.Add(ActivitySized(id, difference, two ? tight ? 17 : 20 : 18, palette.Text, FontWeight.SemiBold));
        if (state.MustRetype && (!tight || state.IsWrongAgain))
            lines.Add(TypeToGoOn(id + ".go-on", state.IsWrongAgain, palette));
        return lines;
    }

    private List<ComposableNode> ClozeButtons(NativeClozeState state, AndroidVisualPalette palette)
    {
        // Check follows the field on its own, so the other letters redraw nothing.
        ComposableNode Check() => new Composed(_ => Action(ClozeWords["DailyReview_Check"], NativeClozeAccess.Submit, SubmitCloze,
            !string.IsNullOrWhiteSpace((state.MustRetype ? ClozeRetype : ClozeAnswer).Value.Text)));
        if (state.MustRetype)
            return [Check()];
        if (state.IsGraded)
            return [FillingNext(NativeClozeAccess.Next, ClozeWords["DailyReview_Next"], state.FeedbackStartedAt, state.AutoAdvanceDurationMs, NextCloze, true, WindowDensity, palette)];
        return state.InputMode == NativeClozeInputMode.Text
            ? ActivityPair(ClozeScreen, Action(ClozeWords["Cloze_ShowChoices"], NativeClozeAccess.ShowChoices, ToggleClozeMode, true, primary: false), Check())
            : [Action(ClozeWords["Cloze_TypeInstead"], NativeClozeAccess.TypeInstead, ToggleClozeMode, true, primary: false)];
    }

    // ---- The end of the round -----------------------------------------------------------------

    private ActivityPage ClozeSummaryPage(NativeClozeState state, bool two, AndroidVisualPalette palette)
    {
        const string id = NativeClozeAccess.Summary;
        var said = ClozeWords.Summary(state.Results);
        List<ComposableNode> message = [ActivityMessage(id, said.Title, two, palette)];
        if (said.Body is { } body)
            message.Add(ActivityUnder(id + ".again", body, two, palette));
        var rows = new List<ComposableNode>();
        if (!said.Missed.IsEmpty)
            rows.Add(ActivityGroupTitle(id + ".missed.title", ClozeWords["Cloze_ReadAgain"], palette));
        for (var i = 0; i < said.Missed.Length; i++)
        {
            var (row, missed) = ($"{id}.missed.{i}", said.Missed[i]);
            if (i > 0)
                rows.Add(new HorizontalDivider { Color = palette.Border });
            rows.Add(new Column(Arrangement.SpacedBy(2))
            {
                Modifier.FillMaxWidth().TestTag(row).ClearAndSetSemantics(JoinSaid(" ", missed.Sentence, missed.Translation, missed.Answered)),
                ActivityWords(row + ".sentence", missed.Sentence, 20, palette.Text, FontWeight.SemiBold),
                ActivitySmall(row + ".translation", missed.Translation, palette),
                ActivitySized(row + ".answered", missed.Answered, ActivityLabelSize, palette.Danger),
            });
        }
        if (!said.Right.IsEmpty)
            rows.AddRange(
            [
                ActivityGroupTitle(id + ".right.title", ClozeWords.RightCount(said.Right.Length), palette),
                ActivityWords(id + ".right.words", string.Join(", ", said.Right), ActivityLabelSize, palette.Text),
            ]);
        return new(_ => new(ActivityChapterLabel(NativeClozeAccess.Title, said.Label, palette), message, []), _ => new([.. ClozeNotices(state, palette), .. rows], [], []),
            ActivityPair(ClozeScreen, Action(ClozeWords["Cloze_Finish"], NativeClozeAccess.Done, ExitActivity, !Busy.Value, primary: false),
                Action(ClozeWords.More(NativeClozePresenter.SentenceCount), NativeClozeAccess.ContinuePractice,
                    () => ClozeCommand((presenter, token) => presenter.ContinuePracticeAsync(token)), !Busy.Value)), Chapter: true);
    }
}
