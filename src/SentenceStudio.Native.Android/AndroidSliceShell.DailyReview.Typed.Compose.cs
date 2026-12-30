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
    /// <summary>Under this height one column is short of room, as over the keyboard: the question is one line.</summary>
    private const double ShortDailyReview = 400;

    private const double SyllablesOnALine = 6.5;

    private DailyReviewPage DailyReviewTypedPage(NativeDailyReviewState state, DailyReviewStep step, bool two, AndroidVisualPalette palette)
    {
        var sentence = step.Kind == DailyReviewStepKind.Sentence;
        var buttons = DailyReviewButtons(state, step);
        if (two)
        {
            // Over the keyboard of a phone on its side there is room for two lines: what was wrong and right, then
            // the field with its buttons beside it. The window decides, not the keyboard, so the field stays in its place.
            var flat = state.Types && NativeAdaptiveLayout.DailyReviewIsShort(WindowHeightDp, WindowFontScale);
            return new(
                _ => new([.. DailyReviewNotices(state, palette), DailyReviewProgressBars(state, flat, palette)],
                    [DailyReviewAsked(state, step, two, flat, palette)], DailyReviewExplained(state, step, two, flat, palette)),
                room => new([], flat ? DailyReviewFlatAnswer(state, step, room, buttons, palette)
                    : DailyReviewAnswered(state, step, room, 84, two, palette), []), flat ? [] : buttons, Flat: flat);
        }
        return new(room =>
        {
            var isShort = room.Height < ShortDailyReview * WindowFontScale;
            var isTight = isShort && (state.Answer.MustRetype || DailyReviewStacks && state.Types);
            List<ComposableNode> Top(bool tight) =>
            [
                .. DailyReviewNotices(state, palette), DailyReviewProgressBars(state, tight, palette),
                DailyReviewAsked(state, step, two, tight, palette),
            ];
            return new(
                // A sentence needs the lines once it is begun; only this part follows the text.
                sentence && state.Types && isShort && !isTight
                    ? [new Composed(_ => DailyReviewGroup(Top(!string.IsNullOrWhiteSpace(DailyReviewDraft.Value.Text))))]
                    : Top(isTight),
                DailyReviewAnswered(state, step, room, room.Width >= NativeAdaptiveLayout.DailyReviewColumnWidth - 2 * AndroidVisualTheme.PagePadding ? 104 : 58, two, palette),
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
        List<ComposableNode> lines = [DailyReviewSized(NativeDailyReviewAccess.Prompt, asked, size, palette.Text, FontWeight.Bold)];
        if (!tight || step.Kind == DailyReviewStepKind.TypeForm)
            lines.Add(DailyReviewSized(NativeDailyReviewAccess.Instruction, step.Kind == DailyReviewStepKind.TypeForm
                ? DailyReviewWords.Format("DailyReview_WithEnding", step.Ending ?? string.Empty)
                : DailyReviewWords.Instruction(step, LanguageName(state.Language)), two && !tight ? 22 : 18, palette.Text));
        if ((!tight || sentence) && form && (sentence ? step.Meaning : DailyReviewWords.Hint(step)) is { Length: > 0 } hint)
            lines.Add(DailyReviewSmall(NativeDailyReviewAccess.Hint, hint, palette));
        ComposableNode text;
        if (tight && !DailyReviewStacks)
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
                ? [DailyReviewSmall(NativeDailyReviewAccess.Hint, hint, palette)] : [];
        if (step.Kind == DailyReviewStepKind.Sentence || state.Answer.Verdict != DailyReviewVerdict.Wrong)
            return DailyReviewVerdictLines(state.Answer.Verdict, feedback, size, palette);
        var compared = DailyReviewText.Compare(step, state.Answer);
        var lines = new List<ComposableNode>();
        var why = DailyReviewWords.Reason(step, compared);
        // Short of room the rule goes before what the marked squares show already.
        if (DailyReviewWords.Difference(compared) is { } difference && (!tight || why is null))
            lines.Add(DailyReviewSized(NativeDailyReviewAccess.Feedback + ".title", difference, size, palette.Text, FontWeight.SemiBold));
        if (why is { } reason)
            lines.Add(DailyReviewSized(NativeDailyReviewAccess.Feedback + ".body", reason, size, palette.Text));
        return lines;
    }

    // ---- The answer ---------------------------------------------------------------------------

    private List<ComposableNode> DailyReviewAnswered(NativeDailyReviewState state, DailyReviewStep step, DailyReviewRoom room,
        double wanted, bool two, AndroidVisualPalette palette)
    {
        const string id = NativeDailyReviewAccess.Input;
        var answer = state.Answer;
        if (step.Kind == DailyReviewStepKind.Sentence)
        {
            var size = DailyReviewDp(two ? 40 : 30);
            ComposableNode Caption(string key) => DailyReviewSmall($"{id}.{key}", DailyReviewWords[key], palette);
            // The corrected sentence stands under the learner's, with the words that changed marked in both.
            if (DailyReviewText.Corrected(step, answer) is { } corrected)
                return
                [
                    Caption("DailyReview_YouWrote"), SquareSentence(id, corrected.Wrote, size, SquareTone.Wrong, answer.Input, palette),
                    Caption("DailyReview_Corrected"), SquareSentence(id + ".corrected", corrected.Correct, size, SquareTone.Right, answer.Model!, palette),
                ];
            if (state.Types)
                return [DailyReviewTypingLine(state, sentence: true, size, palette)];
            var shown = new List<ComposableNode>();
            if (answer.Input.Length > 0)
                shown.Add(DailyReviewFixed(id, answer.Input, size, palette.Text, FontWeight.SemiBold));
            if (answer is { Verdict: DailyReviewVerdict.Wrong, Model: { Length: > 0 } model })
                shown.AddRange([Caption("DailyReview_ExampleTitle"), DailyReviewFixed(id + ".example", model, size * 0.8, palette.Text, FontWeight.SemiBold)]);
            return shown;
        }
        if (answer.Verdict == DailyReviewVerdict.None)
            return [DailyReviewTypingLine(state, sentence: false, Math.Min(DailyReviewDp(56), room.Width / SyllablesOnALine), palette)];
        var scale = WindowFontScale;
        if (answer.Verdict == DailyReviewVerdict.Right)
            return [SquaresOrLine(id, [.. AnswerComparison.Cells(answer.Input).Select(cell => new AnswerCell(cell, true))],
                AnswerComparison.InSquares(answer.Input), wanted * 1.4 * scale, room.Width, SquareTone.Right,
                DailyReviewWords.Format("DailyReview_YouWroteSpoken", answer.Input), palette)];

        // The rows share their columns, so a wrong syllable stands over the right one.
        var compared = DailyReviewText.Compare(step, answer);
        var correct = DailyReviewText.Nearest(step, answer.Input);
        IReadOnlyList<AnswerCell> right = compared is not null ? compared.Correct
            : [.. AnswerComparison.Cells(correct).Select(cell => new AnswerCell(cell, true))];
        var squares = compared?.FitsSquares ?? AnswerComparison.InSquares(correct);
        var stacked = DailyReviewStacks;
        var bare = stacked && answer.MustRetype && room.Height < ShortDailyReview * scale;
        var labelWidth = stacked ? 0 : (int)(84 * Math.Max(1, scale));
        var width = room.Width - labelWidth - (stacked ? 0 : 12);
        // Two rows and the line under them stay in view over the keyboard, down to the smallest square; so do
        // the three rows it becomes.
        wanted = Math.Min(wanted * scale, Math.Max(SmallestSquare * Math.Clamp(scale, 1, 1.3), two && !answer.MustRetype
            ? (room.Height - 56) / 3 : (room.Height - (two ? 100 : 200) * Math.Max(1, scale)) / 2));
        var lines = new List<ComposableNode>();
        if (compared is not null)
            lines.Add(Labelled("wrote", "DailyReview_YouWrote", SquaresOrLine(id + ".wrote", compared.Wrote, squares, wanted, width, SquareTone.Wrong,
                DailyReviewWords.Format("DailyReview_YouWroteSpoken", answer.Input), palette)));
        lines.Add(Labelled("correct", "DailyReview_CorrectAnswer", SquaresOrLine(id + ".correct", right, squares, wanted, width, SquareTone.Right,
            DailyReviewWords.Format("DailyReview_CorrectAnswerSpoken", correct), palette)));
        lines.Add(Labelled("again", "DailyReview_WriteIt", answer.MustRetype
            ? DailyReviewTypingLine(state, sentence: false, Math.Min(Math.Max(32, wanted * 0.6), width / SyllablesOnALine), palette)
            : SquaresOrLine(id, [.. right.Where(cell => cell.Text.Length > 0).Select(cell => cell with { Differs = true })], squares, wanted, width,
                SquareTone.Right, DailyReviewWords["DailyReview_Correct"], palette)));
        return lines;

        ComposableNode Labelled(string name, string key, ComposableNode row)
        {
            var label = DailyReviewSmall($"{id}.{name}.label", DailyReviewWords[key], palette);
            // Large text over the keyboard: the rows and the line need the room of their labels.
            if (bare)
                return row;
            if (stacked)
                return new Column(Arrangement.SpacedBy(4)) { Modifier.FillMaxWidth().TestTag($"{id}.{name}.row"), label, row };
            return new Row(Arrangement.SpacedBy(12), Alignment.Vertical.CenterVertically)
            {
                Modifier.FillMaxWidth().TestTag($"{id}.{name}.row"),
                new Box { Modifier.Width(labelWidth), label },
                new Box { Modifier.Weight(1f), row },
            };
        }
    }

    /// <summary>A typed step on a phone on its side: a missed answer beside the right one, and the field beside its buttons.</summary>
    private List<ComposableNode> DailyReviewFlatAnswer(NativeDailyReviewState state, DailyReviewStep step, DailyReviewRoom room,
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
                DailyReviewTypingLine(state, step.Kind == DailyReviewStepKind.Sentence,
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

    /// <summary>
    /// Where the answer is typed: one line of large text on a rule, never squares. The room decides the
    /// size, never how long the right answer is; a sentence goes on to the next line. Only this scope and
    /// Check read the text, so a letter redraws nothing else. It takes the keyboard when it appears, and
    /// again when the right answer has to be typed.
    /// </summary>
    private ComposableNode DailyReviewTypingLine(NativeDailyReviewState state, bool sentence, double dp, AndroidVisualPalette palette)
    {
        var label = state.Answer.MustRetype ? DailyReviewWords["DailyReview_TypeTheAnswer"]
            : DailyReviewWords.Format(sentence ? "DailyReview_YourSentence" : "DailyReview_YourAnswer", LanguageName(state.Language));
        var (field, draft) = (_dailyReviewField, DailyReviewDraft);
        var enabled = !state.IsGrading;
        var input = new Composed(composer =>
        {
            var focus = composer.Remember(() => new FocusRequester());
            var typed = draft.Value.Text ?? string.Empty;
            composer.Effect(AndroidEffectKey.Of("native.daily-review.draft", field, typed), _ =>
            {
                if (SyncDailyReviewDraft() && _dailyReview is { } presenter)
                    PublishDailyReview(presenter);
                return Task.CompletedTask;
            });
            // Grading turns the field off; a sentence sent back afterwards is typed on.
            composer.Effect(AndroidEffectKey.Of("native.daily-review.focus", field, enabled), _ =>
            {
                if (enabled)
                    RequestFocusQuietly(focus);
                return Task.CompletedTask;
            });
            var keyboard = KeyboardOptionsCompanion.Default;
            return new BasicTextField(draft.Value, value => TypeDailyReview(draft, value), enabled: enabled, singleLine: !sentence)
            {
                Modifier = Modifier.FillMaxWidth().HeightIn(min: (float)(dp * 1.3)).FocusRequester(focus).TestTag(NativeDailyReviewAccess.Input)
                    .Semantics(semantics => semantics.ContentDescription(label)),
                TextStyle = new TextStyle
                {
                    Color = palette.Text, FontSize = DailyReviewSp(dp), LineHeight = DailyReviewSp(dp * 1.3), LetterSpacing = new Sp(0), FontWeight = FontWeight.SemiBold,
                },
                CursorBrush = Brush.SolidColor(palette.Primary),
                KeyboardOptions = keyboard.Copy(
                    keyboard.Capitalization, Java.Lang.Boolean.False,
                    AndroidX.Compose.KeyboardType.Text,
                    AndroidX.Compose.ImeAction.Done,
                    keyboard.PlatformImeOptions, keyboard.ShowKeyboardOnFocus,
                    keyboard.HintLocales),
                KeyboardActions = KeyboardActionsHelper.Create(onDone: CheckDailyReview),
            };
        });
        var line = new Column(Arrangement.SpacedBy(4))
        {
            Modifier.FillMaxWidth().TestTag(NativeDailyReviewAccess.Input + ".line"),
            input,
            new Box { Modifier.FillMaxWidth().Height(2).Background(palette.Primary).TestTag(NativeDailyReviewAccess.Input + ".rule") },
        };
        // Another container for the retyped answer makes it another field, with its own keyboard connection.
        return state.Answer.MustRetype ? new Column { Modifier.FillMaxWidth(), line } : new Box { Modifier.FillMaxWidth(), line };
    }
}
