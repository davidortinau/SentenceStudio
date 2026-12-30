using System.Collections.Immutable;
using Microsoft.SwiftUI.Elements;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Services.DailyReview;

namespace SentenceStudio.Native.iOS.Views.Activities;

/// <summary>What a row of squares says: a word, a missed answer, or the right one.</summary>
internal enum SquareTone { Plain, Wrong, Right }

/// <summary>
/// A Korean word with one syllable to a square, as on manuscript paper (원고지), so a wrong syllable
/// stands over the right one. Only shown, never typed into. One element to VoiceOver, which reads
/// the word whole.
/// </summary>
internal static class WordSquares
{
    internal const double Gap = 4;

    /// <summary>The smallest square a syllable is still easy to tell apart in.</summary>
    internal const double Smallest = 48;

    /// <summary>
    /// The side of <paramref name="count"/> squares across <paramref name="width"/>: the wanted side,
    /// made smaller to fit. Null when they would be too small; the word is then a line of text.
    /// </summary>
    internal static double? Side(int count, double wanted, double width)
    {
        var fits = Math.Floor((width - Gap * (count - 1)) / Math.Max(1, count));
        var side = Math.Min(wanted, fits);
        return side >= Math.Min(Smallest, wanted) ? side : null;
    }

    internal static Element Row(string key, ImmutableArray<AnswerCell> cells, double side, SquareTone tone, string spoken, AppStyle style) =>
        new HStack(key)
        {
            Spacing = Gap,
            Children = [.. cells.Select((cell, index) => Square($"{key}.{index}", cell, side, tone, style))],
        }.AccessibilityElement(AccessibilityChildBehavior.Ignore).AccessibilityLabel(spoken).AccessibilityIdentifier(key);

    /// <summary>The same row as text, its changed parts boxed as the squares are.</summary>
    internal static Element Line(string key, IReadOnlyList<AnswerCell> cells, double points, SquareTone tone, string spoken, string speech, AppStyle style)
    {
        var parts = new List<Element>();
        for (int from = 0, to; from < cells.Count; from = to)
        {
            for (to = from + 1; to < cells.Count && cells[to].Differs == cells[from].Differs;)
                to++;
            var text = string.Concat(cells.Skip(from).Take(to - from).Select(cell => cell.Text));
            var part = style.Sized($"{key}.{from}", text.Length == 0 ? " " : text, points, 600, speechLanguage: speech);
            if (cells[from].Differs && tone != SquareTone.Plain)
            {
                var line = (tone == SquareTone.Wrong ? AppColors.Danger : AppColors.Success).ToColor();
                var shape = Shape.RoundedRectangle(4);
                part = part.Background(shape.Fill(line.Opacity(0.14)))
                    .Overlay(tone == SquareTone.Wrong || text.Length == 0 ? shape.StrokeBorder(line, 2, 6, 4) : shape.StrokeBorder(line, 2));
            }
            parts.Add(part);
        }
        return new HStack(key) { Spacing = 1, Children = [.. parts] }
            .AccessibilityElement(AccessibilityChildBehavior.Ignore).AccessibilityLabel(spoken).AccessibilityIdentifier(key);
    }

    // The line carries the meaning as well as the colour: dashed is wrong or missing, solid and thick is right.
    private static Element Square(string key, AnswerCell cell, double side, SquareTone tone, AppStyle style)
    {
        var marked = cell.Differs && tone != SquareTone.Plain;
        var line = (marked ? tone == SquareTone.Wrong ? AppColors.Danger : AppColors.Success : AppColors.Border).ToColor();
        var shape = Shape.RoundedRectangle(4);
        var thick = side >= 80 ? 3 : 2;
        // An empty square keeps a space, so it is as tall as the others.
        return new VStack(key) { Spacing = 0, Children = [style.Sized(key + ".text", cell.Text.Length == 0 ? " " : cell.Text, side * 0.6, 600)] }
            .Frame(width: side, height: side)
            .Background(shape.Fill(marked ? line.Opacity(0.14) : AppColors.Page.ToColor()))
            .Overlay(!marked ? shape.StrokeBorder(line)
                : tone == SquareTone.Wrong || cell.Text.Length == 0 ? shape.StrokeBorder(line, thick, 6, 4) : shape.StrokeBorder(line, thick));
    }
}
