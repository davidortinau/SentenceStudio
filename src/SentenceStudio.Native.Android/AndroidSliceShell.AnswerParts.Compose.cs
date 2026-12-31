using AndroidX.Compose;
using AndroidX.Compose.Runtime;
using SentenceStudio.Native;
using SentenceStudio.Services.DailyReview;
using ComposeButton = AndroidX.Compose.Button;

namespace SentenceStudio.Native.Android;

/// <summary>
/// What the activities show of an answer (iOS AnswerParts): a missed word over the right one, a sentence
/// over its corrected one, and the choices before and after one is taken.
/// </summary>
internal sealed partial class AndroidSliceShell
{
    /// <summary>One of the answers to choose from: a word being learned, what it means, and what it was.</summary>
    private sealed record AnswerChoice(string? Word, string? Meaning, bool IsRight, bool IsChosen);

    /// <summary>A missed answer and the right one. <see cref="Compared"/> is null when nothing was written.</summary>
    private sealed record MissedAnswer(string Input, string Correct, AnswerComparison? Compared);

    /// <summary>Under this height one column is short of room, as over the keyboard: the question is one line.</summary>
    private const double ShortActivity = 400;

    /// <summary>
    /// What was written over what is correct, and under them the line where the right one is typed, until
    /// it is. The rows share their columns, so a wrong syllable stands over the right one.
    /// </summary>
    /// <param name="line">The line, for a text size and a width; null once the right answer is typed.</param>
    private List<ComposableNode> MissedAnswerRows(string id, MissedAnswer missed, ActivityRoom room, double wanted, bool two,
        Func<double, double, ComposableNode>? line, AndroidVisualPalette palette)
    {
        var scale = WindowFontScale;
        var (input, correct, compared) = missed;
        IReadOnlyList<AnswerCell> right = compared is not null ? compared.Correct
            : [.. AnswerComparison.Cells(correct).Select(cell => new AnswerCell(cell, true))];
        var squares = compared?.FitsSquares ?? AnswerComparison.InSquares(correct);
        // Answers marked whole are compared by reading them, so the longer one sets the size of both.
        var ems = right.Any(cell => cell.Text.Length > 1) ? Math.Max(LineEms(right), LineEms(compared?.Wrote ?? [])) : 0;
        var stacked = ActivityStacks;
        var bare = stacked && line is not null && room.Height < ShortActivity * scale;
        var labelWidth = stacked ? 0 : (int)(84 * Math.Max(1, scale));
        var width = room.Width - labelWidth - (stacked ? 0 : 12);
        // Two rows and the line under them stay in view over the keyboard, down to the smallest square; so do
        // the three rows it becomes.
        wanted = Math.Min(wanted * scale, Math.Max(SmallestSquare * Math.Clamp(scale, 1, 1.3), two && line is null
            ? (room.Height - 56) / 3 : (room.Height - (two ? 100 : 200) * Math.Max(1, scale)) / 2));
        var lines = new List<ComposableNode>();
        if (compared is not null)
            lines.Add(Labelled("wrote", "DailyReview_YouWrote", SquaresOrLine(id + ".wrote", compared.Wrote, squares, wanted, width, SquareTone.Wrong,
                DailyReviewWords.Format("DailyReview_YouWroteSpoken", input), palette, ems)));
        lines.Add(Labelled("correct", "DailyReview_CorrectAnswer", SquaresOrLine(id + ".correct", right, squares, wanted, width, SquareTone.Right,
            DailyReviewWords.Format("DailyReview_CorrectAnswerSpoken", correct), palette, ems)));
        lines.Add(Labelled("again", "DailyReview_WriteIt", line is not null ? line(Math.Max(32, wanted * 0.6), width)
            : SquaresOrLine(id, [.. right.Where(cell => cell.Text.Length > 0).Select(cell => cell with { Differs = true })], squares, wanted, width,
                SquareTone.Right, DailyReviewWords["DailyReview_Correct"], palette, ems)));
        return lines;

        ComposableNode Labelled(string name, string key, ComposableNode row)
        {
            var label = ActivitySmall($"{id}.{name}.label", DailyReviewWords[key], palette);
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
    /// <param name="oneButton">There is one button beside the field, not two.</param>
    /// <param name="line">The field, for a text size.</param>
    private List<ComposableNode> FlatAnswer(string id, MissedAnswer? missed, ActivityRoom room, List<ComposableNode> buttons, bool oneButton,
        Func<double, ComposableNode> line, AndroidVisualPalette palette)
    {
        const double side = 44;
        // Beside a missed answer the field holds one word, so both buttons keep their words on one line.
        var buttonsWidth = Math.Min(room.Width * (missed is null ? 0.5 : 0.58), (oneButton ? 112 : missed is null ? 280 : 304) * Math.Max(1, WindowFontScale));
        var beside = new Column(Arrangement.SpacedBy(4)) { Modifier.Width((float)buttonsWidth) };
        foreach (var button in buttons)
            beside.Add(button);
        var row = new Row(Arrangement.SpacedBy(12), Alignment.Vertical.CenterVertically)
        {
            Modifier.FillMaxWidth().TestTag(id + ".again.row"),
            new Box { Modifier.Weight(1f), line(missed is not null ? 32 : Math.Min(40, (room.Width - buttonsWidth - 12) / SyllablesOnALine)) },
            beside,
        };
        if (missed is not { Compared: var compared, Correct: var correct })
            return [row];
        // Their marks say which is which, and so do their spoken names.
        var both = new Row(Arrangement.SpacedBy(20), Alignment.Vertical.CenterVertically) { Modifier.FillMaxWidth() };
        var across = compared is null ? room.Width : (room.Width - 20) / 2;
        if (compared is not null)
            both.Add(SquaresOrLine(id + ".wrote", compared.Wrote, compared.FitsSquares, side, across, SquareTone.Wrong,
                DailyReviewWords.Format("DailyReview_YouWroteSpoken", missed.Input), palette));
        both.Add(SquaresOrLine(id + ".correct", compared is not null ? compared.Correct : [.. AnswerComparison.Cells(correct).Select(cell => new AnswerCell(cell, true))],
            compared?.FitsSquares ?? AnswerComparison.InSquares(correct), side, across, SquareTone.Right,
            DailyReviewWords.Format("DailyReview_CorrectAnswerSpoken", correct), palette));
        return [both, row];
    }

    /// <summary>The learner's sentence over the corrected one, with what changed marked in both.</summary>
    private List<ComposableNode> CorrectedSentence(string id, string wrote, string correct, SentenceComparison compared, double dp, AndroidVisualPalette palette) =>
    [
        SentenceCaption(id, "DailyReview_YouWrote", palette), SquareSentence(id, compared.Wrote, dp, SquareTone.Wrong, wrote, palette),
        SentenceCaption(id, "DailyReview_Corrected", palette), SquareSentence(id + ".corrected", compared.Correct, dp, SquareTone.Right, correct, palette),
    ];

    /// <summary>The learner's sentence with nothing marked, and an example of one when there is one to show.</summary>
    private List<ComposableNode> PlainSentence(string id, string wrote, string? example, double dp, AndroidVisualPalette palette)
    {
        var lines = new List<ComposableNode>();
        if (wrote.Length > 0)
            lines.Add(ActivityFixed(id, wrote, dp, palette.Text, FontWeight.SemiBold));
        if (example is { Length: > 0 })
            lines.AddRange([SentenceCaption(id, "DailyReview_ExampleTitle", palette), ActivityFixed(id + ".example", example, dp * 0.8, palette.Text, FontWeight.SemiBold)]);
        return lines;
    }

    private ComposableNode SentenceCaption(string id, string key, AndroidVisualPalette palette) => ActivitySmall($"{id}.{key}", DailyReviewWords[key], palette);

    private static Icon MarkIcon(string tag, bool right, Color color, double size) =>
        new(right ? Icons.Default.CheckCircle : Icons.Default.Close, null)
        {
            Modifier = Modifier.Size((int)size).TestTag(tag),
            Tint = color,
        };

    /// <summary>Right, wrong or neither, by symbol and words as well as colour, and what follows from it.</summary>
    private List<ComposableNode> VerdictLines(string id, bool? isRight, string title, string? body, double size, AndroidVisualPalette palette)
    {
        var icon = isRight switch
        {
            true => MarkIcon(id + ".mark", true, palette.Success, 22),
            false => MarkIcon(id + ".mark", false, palette.Danger, 22),
            null => new Icon(Icons.Default.Info, null)
            {
                Modifier = Modifier.Size(22).TestTag(id + ".mark"), Tint = palette.SecondaryText,
            },
        };
        List<ComposableNode> lines =
        [
            new Row(Arrangement.SpacedBy(6), Alignment.Vertical.CenterVertically)
            {
                Modifier.FillMaxWidth().TestTag(id),
                icon,
                ActivitySized(id + ".title", title, size, palette.Text, FontWeight.SemiBold),
            },
        ];
        if (body is { Length: > 0 })
            lines.Add(ActivitySized(id + ".body", body, size * 0.9, palette.Text));
        return lines;
    }

    // ---- Choices ------------------------------------------------------------------------------

    private static string JoinSaid(string separator, params string?[] parts) =>
        string.Join(separator, parts.Where(part => !string.IsNullOrWhiteSpace(part)));

    /// <summary>
    /// A full-width choice. Answered, it is disabled but keeps its colours: that is when the learner
    /// reads it. Its line marks a choice.
    /// </summary>
    private static ComposableNode ActivityChoice(string id, List<ComposableNode> row, string spoken, Action action,
        AndroidVisualPalette palette, bool enabled = true, bool? selected = null, double minHeight = 56) =>
        new Composed(composer =>
        {
            var chosen = selected == true;
            var button = new ComposeButton(action, enabled: enabled)
            {
                Modifier = Modifier.FillMaxWidth().HeightIn(min: (float)minHeight)
                    .Border(chosen ? 3 : 1, chosen ? palette.Primary : palette.Border, AndroidVisualTheme.ControlRadius)
                    .TestTag(id)
                    .Semantics(semantics =>
                    {
                        semantics.ContentDescription(spoken);
                        if (selected is { } value)
                            semantics.Selected(value);
                    }),
                Shape = Shape.RoundedCorners(AndroidVisualTheme.ControlRadius),
                Colors = composer.ButtonColors(containerColor: palette.Elevated, contentColor: palette.Text,
                    disabledContainerColor: palette.Elevated, disabledContentColor: palette.Text),
                ContentPadding = new PaddingValues(12, 4),
            };
            var content = new Row(Arrangement.SpacedBy(12), Alignment.Vertical.CenterVertically) { Modifier.FillMaxWidth() };
            foreach (var part in row)
                content.Add(part);
            button.Add(content);
            return button;
        });

    /// <summary>
    /// The choices, "{id}.{index}". They show one language until one is taken; then each says what it was,
    /// which is where a mix-up shows.
    /// </summary>
    /// <param name="asksWord">The words are chosen from; otherwise the meanings are.</param>
    private List<ComposableNode> AnswerChoices(string id, IReadOnlyList<AnswerChoice> choices, bool asksWord, bool answered, ActivityRoom room, bool two,
        Action<int> choose, AndroidVisualPalette palette)
    {
        // Beside the question the choices share the height.
        var height = two ? (room.Height - 32) / choices.Count - 12 : 56;
        return [.. choices.Select((choice, index) => AnswerOption($"{id}.{index}", choice, asksWord, answered, room, two, height, () => choose(index), palette))];
    }

    private ComposableNode AnswerOption(string id, AnswerChoice choice, bool asksWord, bool answered, ActivityRoom room, bool two, double height,
        Action choose, AndroidVisualPalette palette)
    {
        var (word, meaning, isRight, chosen) = choice;
        var tone = !answered ? SquareTone.Plain : isRight ? SquareTone.Right : chosen ? SquareTone.Wrong : SquareTone.Plain;
        var said = new List<ComposableNode>();
        if (word is { Length: > 0 } && (asksWord || answered))
            said.Add(SquaresOrText(id + ".word", word, two ? 56 : 44, room.Width * (ActivityStacks ? 0.8 : 0.5), tone, word, palette));
        if (!asksWord || answered)
            said.Add(ActivitySized(id + ".text", meaning ?? string.Empty, answered ? two ? 20 : 18 : two ? 28 : 22,
                palette.Text, FontWeight.SemiBold));
        List<ComposableNode> row = [ActivityBeside(Modifier.Weight(1f), 12, [.. said])];
        // What an answered choice was, by symbol and words as well as colour.
        var mark = !answered ? null : isRight ? DailyReviewWords["DailyReview_Correct"]
            : chosen ? DailyReviewWords["DailyReview_YourChoice"] : null;
        if (mark is not null)
        {
            if (two)
                row.Add(ActivitySized(id + ".mark.text", mark, ActivityLabelSize, palette.Text, FontWeight.SemiBold));
            row.Add(MarkIcon(id + ".mark", isRight, isRight ? palette.Success : palette.Danger, 24));
        }
        var spoken = JoinSaid(", ", asksWord ? word : meaning, answered ? asksWord ? meaning : word : null, mark);
        return ActivityChoice(id, row, spoken, choose, palette,
            !answered, chosen && !answered, Math.Max(56, height));
    }

    /// <summary>
    /// A choice in a plain list, with what it is in the other language under it once it is answered. A line
    /// parts it from the next one; the right one has a solid border and a wrong one a dashed one.
    /// </summary>
    /// <param name="hidden">Only the place of it: nothing in it is seen or read yet, and a tap shows the choices.</param>
    /// <param name="outcome">What became of the answer, on the choice that was taken: TalkBack is on it.</param>
    private ComposableNode ListedChoice(string id, string said, string? other, bool right, bool wrong, bool answered, bool hidden, bool chosen,
        string spoken, string? outcome, bool enabled, bool two, double height, Action choose, AndroidVisualPalette palette) => new Composed(composer =>
        {
            var mark = right ? DailyReviewWords["DailyReview_CorrectAnswer"] : wrong ? DailyReviewWords["DailyReview_YourChoice"] : null;
            var line = right ? palette.Success : wrong ? palette.Danger : palette.Primary;
            var place = Modifier.FillMaxWidth().HeightIn(min: (float)height).TestTag(id);
            if (mark is not null)
                place = place.DrawBehind(SquareBox(line.WithOpacity(0.14f), line, 3, dashed: wrong, corner: 8));
            else if (chosen && !answered && !hidden)
                place = place.Border(2, line, 8);
            var button = new ComposeButton(choose, enabled: enabled)
            {
                Modifier = hidden ? place.ClearAndSetSemantics(string.Empty) : place.Semantics(semantics =>
                {
                    semantics.ContentDescription(JoinSaid(", ", spoken, other));
                    semantics.Selected(chosen);
                    if (JoinSaid(". ", mark, outcome == mark ? null : outcome) is { Length: > 0 } state)
                        semantics.StateDescription(state);
                }),
                Shape = Shape.RoundedCorners(8),
                Colors = composer.ButtonColors(containerColor: Color.Transparent, contentColor: palette.Text,
                    disabledContainerColor: Color.Transparent, disabledContentColor: palette.Text),
                ContentPadding = new PaddingValues(12, 6),
            };
            var words = new Column(Arrangement.SpacedBy(2))
            {
                Modifier.Weight(1f),
                ActivitySized(id + ".text", hidden ? " " : said, answered ? two ? 26 : 20 : two ? 28 : 22, palette.Text, FontWeight.SemiBold),
            };
            if (other is { Length: > 0 })
                words.Add(ActivitySized(id + ".other", other, two ? 20 : ActivityLabelSize, palette.SecondaryText));
            var row = new Row(Arrangement.SpacedBy(8), Alignment.Vertical.CenterVertically) { Modifier.FillMaxWidth(), words };
            if (mark is not null)
            {
                var marked = new Row(Arrangement.SpacedBy(8), Alignment.Vertical.CenterVertically)
                {
                    ActivitySized(id + ".mark.text", mark, ActivityLabelSize, line, FontWeight.SemiBold),
                    new Icon(right ? Icons.Default.Check : Icons.Default.Close, null) { Modifier = Modifier.Size(20).TestTag(id + ".mark"), Tint = line },
                };
                // Beside large text it would leave the words no room.
                if (ActivityStacks)
                    words.Add(marked);
                else
                    row.Add(marked);
            }
            button.Add(row);
            var ruled = new Column { Modifier.FillMaxWidth(), button };
            if (!answered)
                ruled.Add(new HorizontalDivider { Color = palette.Border });
            return ruled;
        });

    // ---- Sound --------------------------------------------------------------------------------

    /// <summary>The round button that plays a word or sentence.</summary>
    private static ComposableNode HearButton(string id, string label, bool loading, bool playing, bool enabled, Action action, AndroidVisualPalette palette)
    {
        var button = new IconButton(action, enabled: enabled)
        {
            Modifier = Modifier.Size(AndroidVisualTheme.ControlHeight)
                .Border(1, palette.Border, AndroidVisualTheme.ControlHeight / 2)
                .TestTag(id)
                .Semantics(semantics =>
                {
                    semantics.ContentDescription(label);
                    semantics.Selected(playing);
                }),
        };
        button.Add(loading
            ? new CircularProgressIndicator { Modifier = Modifier.Size(20) }
            : new Icon(playing ? Resource.Drawable.ic_stop : Resource.Drawable.ic_volume_up, null)
            {
                Modifier = Modifier.Size(22),
                Tint = enabled ? palette.Text : palette.SecondaryText.WithOpacity(0.5f),
            });
        return button;
    }
}
