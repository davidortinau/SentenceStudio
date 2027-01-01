using AndroidX.Compose;
using SentenceStudio.Services.DailyReview;
using ComposeSize = AndroidX.Compose.Size;

namespace SentenceStudio.Native.Android;

/// <summary>
/// A Korean word with one syllable to a square, as on manuscript paper (iOS WordSquares), so a wrong
/// syllable stands over the right one. Only shown, never typed into. One element to TalkBack, which
/// reads the word whole.
/// </summary>
internal sealed partial class AndroidSliceShell
{
    /// <summary>What a row of squares says: a word, a missed answer, the right one, or the part to look at.</summary>
    private enum SquareTone { Plain, Wrong, Right, Filled }

    private const int SquareGap = 4;

    /// <summary>The room beside an answer that is marked whole.</summary>
    private const int MarkInset = 12;

    /// <summary>The smallest square a syllable is still easy to tell apart in.</summary>
    private const double SmallestSquare = 48;

    /// <summary>
    /// The side of <paramref name="count"/> squares across <paramref name="width"/>: the wanted side,
    /// made smaller to fit. Null when they would be too small; the word is then a line of text.
    /// </summary>
    private static double? SquareSide(int count, double wanted, double width, double smallest = SmallestSquare)
    {
        var side = Math.Floor(Math.Min(wanted, (width - SquareGap * (count - 1)) / Math.Max(1, count)));
        return side >= Math.Floor(Math.Min(smallest, wanted)) ? side : null;
    }

    /// <summary>A whole word in one tone.</summary>
    private ComposableNode SquareWord(string key, string word, double side, SquareTone tone, string spoken, AndroidVisualPalette palette) =>
        SquareRow(key, [.. AnswerComparison.Cells(word).Select(cell => new AnswerCell(cell, tone != SquareTone.Plain))], side, tone, spoken, palette);

    private ComposableNode SquareRow(string key, IReadOnlyList<AnswerCell> cells, double side, SquareTone tone, string spoken, AndroidVisualPalette palette)
    {
        var row = new Row(Arrangement.SpacedBy(SquareGap)) { Modifier.TestTag(key).ClearAndSetSemantics(spoken) };
        for (var i = 0; i < cells.Count; i++)
            row.Add(Square($"{key}.{i}", cells[i], side, tone, palette));
        return row;
    }

    // The line carries the meaning as well as the colour: dashed is wrong or missing, solid and thick is right.
    private ComposableNode Square(string key, AnswerCell cell, double side, SquareTone tone, AndroidVisualPalette palette)
    {
        var marked = cell.Differs && tone != SquareTone.Plain;
        var filled = marked && tone == SquareTone.Filled;
        var line = filled ? palette.Primary : !marked ? palette.Border : tone == SquareTone.Wrong ? palette.Wrong : palette.Success;
        return new Column(Arrangement.Center, Alignment.Horizontal.CenterHorizontally)
        {
            Modifier.Size((float)side).DrawBehind(SquareBox(filled ? line : marked ? MarkFill(tone, line, palette) : palette.Background,
                line, marked ? side >= 80 ? 3 : 2 : 1, dashed: marked && !filled && (tone == SquareTone.Wrong || cell.Text.Length == 0))),
            ActivityFixed(key + ".text", cell.Text, side * 0.6, filled ? palette.OnPrimary : palette.Text, FontWeight.SemiBold),
        };
    }

    private static Color MarkFill(SquareTone tone, Color line, AndroidVisualPalette palette) =>
        tone == SquareTone.Wrong && palette.Wrong != palette.Danger ? palette.WrongSurface : line.WithOpacity(0.14f);

    private Action<DrawScope> SquareBox(Color fill, Color line, float width, bool dashed, int corner = 4)
    {
        var density = WindowDensity;
        return scope =>
        {
            var (stroke, round) = (width * density, new CornerRadius(corner * density));
            var (at, inside) = (new Offset(stroke / 2, stroke / 2), new ComposeSize(scope.Size.Width - stroke, scope.Size.Height - stroke));
            scope.DrawRoundRect(fill, round);
            if (!dashed)
            {
                scope.DrawRoundRect(line, round, at, inside, style: DrawingStyle.Stroke(stroke));
                return;
            }
            using var dash = PathEffect.Dash([6 * density, 4 * density]);
            scope.DrawRoundRect(line, round, at, inside, style: DrawingStyle.Stroke(stroke, dash));
        };
    }

    /// <summary>The same row as text, its changed parts boxed as the squares are.</summary>
    private ComposableNode SquareLine(string key, IReadOnlyList<AnswerCell> cells, double dp, SquareTone tone, string spoken, AndroidVisualPalette palette)
    {
        var row = new Row(Arrangement.SpacedBy(1)) { Modifier.TestTag(key).ClearAndSetSemantics(spoken) };
        for (int from = 0, to; from < cells.Count; from = to)
        {
            for (to = from + 1; to < cells.Count && cells[to].Differs == cells[from].Differs;)
                to++;
            var text = string.Concat(cells.Skip(from).Take(to - from).Select(cell => cell.Text));
            row.Add(Boxed($"{key}.{from}", text.Length == 0 ? " " : text, dp, cells[from].Differs, tone, dashed: text.Length == 0, palette,
                whole: from == 0 && to == cells.Count));
        }
        return row;
    }

    /// <summary>A sentence with what changed in it boxed: a whole word, or the part of one that differs. It goes on to the next line between words.</summary>
    private ComposableNode SquareSentence(string key, IReadOnlyList<SentenceWord> words, double dp, SquareTone tone, string spoken, AndroidVisualPalette palette)
    {
        var flow = new FlowRow { Modifier.FillMaxWidth().TestTag(key).ClearAndSetSemantics(spoken) };
        for (var i = 0; i < words.Count; i++)
        {
            if (words[i].Parts.Length == 0)
                continue;
            // Not a row, where a word longer than the line would leave no room for a part marked at its end.
            var word = new FlowRow { Modifier.Padding(end: (int)(dp * 0.28), bottom: 4) };
            for (var at = 0; at < words[i].Parts.Length; at++)
                word.Add(Boxed($"{key}.{i}.{at}", words[i].Parts[at].Text, dp, words[i].Parts[at].Differs, tone, dashed: false, palette));
            flow.Add(word);
        }
        return flow;
    }

    private Text Boxed(string key, string value, double dp, bool differs, SquareTone tone, bool dashed, AndroidVisualPalette palette, bool whole = false)
    {
        var text = ActivityFixed(key, value, dp, palette.Text, FontWeight.SemiBold);
        if (!differs || tone == SquareTone.Plain)
            return text;
        var line = tone == SquareTone.Wrong ? palette.Wrong : palette.Success;
        text.Modifier = Modifier.TestTag(key).DrawBehind(SquareBox(MarkFill(tone, line, palette), line, 2, dashed || tone == SquareTone.Wrong))
            // A few letters inside a word stay close to the rest of it.
            .Padding(horizontal: whole ? MarkInset : 3, vertical: whole ? 4 : 0);
        return text;
    }

    /// <summary>A word in squares, or in one line of text with the same marks when it is longer, has spaces or is not Korean.</summary>
    /// <param name="ems">How wide the widest of the rows is that are to have one text size; they then keep to the height of the squares they stand for.</param>
    private ComposableNode SquaresOrLine(string key, IReadOnlyList<AnswerCell> cells, bool squares, double wanted, double width,
        SquareTone tone, string spoken, AndroidVisualPalette palette, double ems = 0) =>
        squares && SquareSide(cells.Count, wanted, width) is { } side
            ? SquareRow(key, cells, side, tone, spoken, palette)
            : SquareLine(key, cells, Math.Clamp((width - 2 * MarkInset) / Math.Max(1, Math.Max(ems, LineEms(cells))), 20, ems > 0 ? Math.Min(ActivityDp(40), Math.Max(20, wanted * 0.72)) : ActivityDp(40)), tone, spoken, palette);

    /// <summary>How wide a row is as text, in its own size: a place for each cell, and a whole answer in one cell by its letters.</summary>
    private static double LineEms(IReadOnlyList<AnswerCell> cells) =>
        cells.All(cell => cell.Text.Length <= 1) ? cells.Count : cells.Sum(cell => cell.Text.Sum(letter => letter >= '\u1100' ? 1 : 0.6));

    /// <summary>A word to look at, in squares, or as text when it has spaces, is long or is not Korean.</summary>
    private ComposableNode SquaresOrText(string key, string word, double wanted, double width, SquareTone tone, string spoken, AndroidVisualPalette palette)
    {
        var grown = wanted * Math.Min(WindowFontScale, 1.5);
        return AnswerComparison.InSquares(word) && SquareSide(AnswerComparison.Cells(word).Length, grown, width) is { } side
            ? SquareWord(key, word, side, tone, spoken, palette)
            : ActivityFixed(key, word, grown * (word.Length > 14 ? 0.4 : 0.6), palette.Text, FontWeight.Bold);
    }
}
