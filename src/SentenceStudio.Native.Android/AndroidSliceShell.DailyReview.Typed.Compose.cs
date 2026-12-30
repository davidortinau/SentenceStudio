using AndroidX.Compose;
using AndroidX.Compose.Runtime;
using SentenceStudio.Native;
using SentenceStudio.Services.DailyReview;

namespace SentenceStudio.Native.Android;

/// <summary>
/// The steps whose answer is typed, a word or a sentence: what is asked on one side, the answer large
/// on the other. A missed word stands over the right one, and the right one is typed under them. The
/// field binds a Compose TextFieldValue state, so typing (including Korean composition) never goes
/// through a presenter publish.
/// </summary>
internal sealed partial class AndroidSliceShell
{
    private ActivityPage DailyReviewTypedPage(NativeDailyReviewState state, DailyReviewStep step, bool two, AndroidVisualPalette palette)
    {
        var sentence = step.Kind == DailyReviewStepKind.Sentence;
        var buttons = DailyReviewButtons(state, step);
        if (two)
        {
            // Over the keyboard of a phone on its side there is room for two lines: what was wrong and right, then
            // the field with its buttons beside it. The window decides, not the keyboard, so the field stays in its place.
            var flat = state.Types && NativeAdaptiveLayout.ActivityIsShort(WindowHeightDp, WindowFontScale);
            return new(
                _ => new([.. DailyReviewNotices(state, palette), DailyReviewProgressBars(state, flat, palette)],
                    [DailyReviewAsked(state, step, two, flat, palette)], DailyReviewExplained(state, step, two, flat, palette)),
                room => new([], flat ? DailyReviewFlatAnswer(state, step, room, buttons, palette)
                    : DailyReviewAnswered(state, step, room, 84, two, palette), []), flat ? [] : buttons, Flat: flat);
        }
        return new(room =>
        {
            var isShort = room.Height < ShortActivity * WindowFontScale;
            var isTight = isShort && (state.Answer.MustRetype || ActivityStacks && state.Types);
            List<ComposableNode> Top(bool tight) =>
            [
                .. DailyReviewNotices(state, palette), DailyReviewProgressBars(state, tight, palette),
                DailyReviewAsked(state, step, two, tight, palette),
            ];
            return new(
                // A sentence needs the lines once it is begun; only this part follows the text.
                sentence && state.Types && isShort && !isTight
                    ? [new Composed(_ => ActivityGroup(Top(!string.IsNullOrWhiteSpace(DailyReviewDraft.Value.Text))))]
                    : Top(isTight),
                DailyReviewAnswered(state, step, room, room.Width >= NativeAdaptiveLayout.ActivityColumnWidth - 2 * AndroidVisualTheme.PagePadding ? 104 : 58, two, palette),
                DailyReviewExplained(state, step, two, isTight, palette));
        }, null, buttons);
    }

    // ---- What is asked ------------------------------------------------------------------------

    /// <param name="tight">Short of room, the question is one line: the word and its ending, or the meaning alone.</param>
    private ComposableNode DailyReviewAsked(NativeDailyReviewState state, DailyReviewStep step, bool two, bool tight, AndroidVisualPalette palette)
    {
        var sentence = step.Kind == DailyReviewStepKind.Sentence;
        var form = sentence || step.Kind == DailyReviewStepKind.TypeForm;
        var asked = form ? step.Word : step.Prompt;
        // As large as its longest word allows, and smaller in one column, where the answer is under it.
        var longest = asked.Split(' ').Max(word => word.Length);
        double size = tight ? 22 : two ? form ? 48 : longest > 9 || asked.Length > 24 ? 36 : 56 : asked.Length > 24 ? 24 : 34;
        List<ComposableNode> lines = [ActivitySized(NativeDailyReviewAccess.Prompt, asked, size, palette.Text, FontWeight.Bold)];
        if (!tight || step.Kind == DailyReviewStepKind.TypeForm)
            lines.Add(ActivitySized(NativeDailyReviewAccess.Instruction, step.Kind == DailyReviewStepKind.TypeForm
                ? DailyReviewWords.Format("DailyReview_WithEnding", step.Ending ?? string.Empty)
                : DailyReviewWords.Instruction(step, LanguageName(state.Language)), two && !tight ? 22 : 18, palette.Text));
        if ((!tight || sentence) && form && (sentence ? step.Meaning : DailyReviewWords.Hint(step)) is { Length: > 0 } hint)
            lines.Add(ActivitySmall(NativeDailyReviewAccess.Hint, hint, palette));
        ComposableNode text;
        if (tight && !ActivityStacks)
        {
            // One under another when the line is too narrow for them.
            var row = new FlowRow { Modifier.FillMaxWidth() };
            foreach (var line in lines)
                row.Add(new Box { Modifier.Align(Alignment.Vertical.CenterVertically).Padding(end: 8), line });
            text = row;
        }
        else
        {
            var column = new Column(Arrangement.SpacedBy(4)) { Modifier.FillMaxWidth() };
            foreach (var line in lines)
                column.Add(line);
            text = column;
        }
        return DailyReviewWithHear(state, text, palette);
    }

    /// <summary>What the learner can take from the answer: where it differs, the rule when that is the reason, or that it is right.</summary>
    private List<ComposableNode> DailyReviewExplained(NativeDailyReviewState state, DailyReviewStep step, bool two, bool tight,
        AndroidVisualPalette palette)
    {
        double size = two ? tight ? 15 : 20 : 18;
        if (state.NotInThere)
            return [MessageBlock($"{DailyReviewWords.Format("DailyReview_NotInThere", step.Word)}. {DailyReviewWords["DailyReview_NotInThereBody"]}",
                NativeMessageKind.Warning, palette, NativeDailyReviewAccess.Feedback, compact: true)];
        if (DailyReviewWords.Feedback(step, state.Answer) is not { } feedback)
            return step.Kind == DailyReviewStepKind.Recall && DailyReviewWords.Hint(step) is { Length: > 0 } hint
                ? [ActivitySmall(NativeDailyReviewAccess.Hint, hint, palette)] : [];
        if (step.Kind == DailyReviewStepKind.Sentence || state.Answer.Verdict != DailyReviewVerdict.Wrong)
            return DailyReviewVerdictLines(state, feedback, size, palette);
        var compared = DailyReviewText.Compare(step, state.Answer);
        var lines = new List<ComposableNode>();
        var why = DailyReviewWords.Reason(step, compared);
        // Short of room the rule goes before what the marked squares show already.
        if (DailyReviewWords.Difference(compared) is { } difference && (!tight || why is null))
            lines.Add(ActivitySized(NativeDailyReviewAccess.Feedback + ".title", difference, size, palette.Text, FontWeight.SemiBold));
        if (why is { } reason)
            lines.Add(ActivitySized(NativeDailyReviewAccess.Feedback + ".body", reason, size, palette.Text));
        return lines;
    }

    // ---- The answer ---------------------------------------------------------------------------

    private List<ComposableNode> DailyReviewAnswered(NativeDailyReviewState state, DailyReviewStep step, ActivityRoom room,
        double wanted, bool two, AndroidVisualPalette palette)
    {
        const string id = NativeDailyReviewAccess.Input;
        var answer = state.Answer;
        if (step.Kind == DailyReviewStepKind.Sentence)
        {
            var size = ActivityDp(two ? 40 : 30);
            if (DailyReviewText.Corrected(step, answer) is { } corrected)
                return CorrectedSentence(id, answer.Input, answer.Model!, corrected, size, palette);
            if (state.Types)
                return [DailyReviewLine(state, true, size, palette)];
            return PlainSentence(id, answer.Input, answer.Verdict == DailyReviewVerdict.Wrong ? answer.Model : null, size, palette);
        }
        if (answer.Verdict == DailyReviewVerdict.None)
            return [DailyReviewLine(state, false, Math.Min(ActivityDp(56), room.Width / SyllablesOnALine), palette)];
        var scale = WindowFontScale;
        if (answer.Verdict == DailyReviewVerdict.Right)
            return [SquaresOrLine(id, [.. AnswerComparison.Cells(answer.Input).Select(cell => new AnswerCell(cell, true))],
                AnswerComparison.InSquares(answer.Input), wanted * 1.4 * scale, room.Width, SquareTone.Right,
                DailyReviewWords.Format("DailyReview_YouWroteSpoken", answer.Input), palette)];

        return MissedAnswerRows(id, new(answer.Input, DailyReviewText.Nearest(step, answer.Input), DailyReviewText.Compare(step, answer)), room, wanted, two,
            answer.MustRetype ? (dp, width) => DailyReviewLine(state, false, Math.Min(dp, width / SyllablesOnALine), palette) : null, palette);
    }

    /// <summary>A typed step on a phone on its side: a missed answer beside the right one, and the field beside its buttons.</summary>
    private List<ComposableNode> DailyReviewFlatAnswer(NativeDailyReviewState state, DailyReviewStep step, ActivityRoom room,
        List<ComposableNode> buttons, AndroidVisualPalette palette)
    {
        const string id = NativeDailyReviewAccess.Input;
        const double side = 44;
        var answer = state.Answer;
        // One button for the right answer typed again, unless the learner may say theirs was correct; two before that.
        var buttonsWidth = Math.Min(room.Width * 0.5, (answer.MustRetype && !state.CanOverride ? 112 : 280) * Math.Max(1, WindowFontScale));
        var beside = new Column(Arrangement.SpacedBy(4)) { Modifier.Width((float)buttonsWidth) };
        foreach (var button in buttons)
            beside.Add(button);
        var line = new Row(Arrangement.SpacedBy(12), Alignment.Vertical.CenterVertically)
        {
            Modifier.FillMaxWidth().TestTag(id + ".again.row"),
            new Box
            {
                Modifier.Weight(1f),
                DailyReviewLine(state, step.Kind == DailyReviewStepKind.Sentence,
                    answer.MustRetype ? 32 : Math.Min(40, (room.Width - buttonsWidth - 12) / SyllablesOnALine), palette),
            },
            beside,
        };
        if (!answer.MustRetype)
            return [line];
        // Their marks say which is which, and so do their spoken names.
        var compared = DailyReviewText.Compare(step, answer);
        var correct = DailyReviewText.Nearest(step, answer.Input);
        var both = new Row(Arrangement.SpacedBy(20), Alignment.Vertical.CenterVertically) { Modifier.FillMaxWidth() };
        var across = compared is null ? room.Width : (room.Width - 20) / 2;
        if (compared is not null)
            both.Add(SquaresOrLine(id + ".wrote", compared.Wrote, compared.FitsSquares, side, across, SquareTone.Wrong,
                DailyReviewWords.Format("DailyReview_YouWroteSpoken", answer.Input), palette));
        both.Add(SquaresOrLine(id + ".correct", compared is not null ? compared.Correct : [.. AnswerComparison.Cells(correct).Select(cell => new AnswerCell(cell, true))],
            compared?.FitsSquares ?? AnswerComparison.InSquares(correct), side, across, SquareTone.Right,
            DailyReviewWords.Format("DailyReview_CorrectAnswerSpoken", correct), palette));
        return [both, line];
    }

    private ComposableNode DailyReviewLine(NativeDailyReviewState state, bool sentence, double dp, AndroidVisualPalette palette) =>
        TypingLine(NativeDailyReviewAccess.Input, state.Answer.MustRetype ? DailyReviewWords["DailyReview_TypeTheAnswer"]
                : DailyReviewWords.Format(sentence ? "DailyReview_YourSentence" : "DailyReview_YourAnswer", LanguageName(state.Language)),
            _dailyReviewField, DailyReviewDraft, wraps: sentence, again: state.Answer.MustRetype, enabled: !state.IsGrading, dp, DailyReviewTextChanged,
            CheckDailyReview, palette);
}
