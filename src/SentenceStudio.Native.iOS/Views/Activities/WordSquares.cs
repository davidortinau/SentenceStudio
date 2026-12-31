using System.Globalization;
using System.Collections.Immutable;
using Microsoft.SwiftUI.Elements;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Services.DailyReview;

namespace SentenceStudio.Native.iOS.Views.Activities;

/// <summary>What a row of squares says: a word, a missed answer, the right one, or the part to look at.</summary>
internal enum SquareTone { Plain, Wrong, Right, Filled }

/// <summary>
/// A Korean word with one syllable to a square, as on manuscript paper (원고지), so a wrong syllable
/// stands over the right one. Only shown, never typed into. One element to VoiceOver, which reads
/// the word whole.
/// </summary>
internal static class WordSquares
{
    internal const double Gap = 4;

    /// <summary>The room beside an answer that is marked whole.</summary>
    internal const double MarkInset = 12;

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

    /// <summary>A whole word in one tone.</summary>
    internal static Element Word(string key, string word, double side, SquareTone tone, string spoken, AppStyle style) =>
        Row(key, [.. AnswerComparison.Cells(word).Select(cell => new AnswerCell(cell, tone != SquareTone.Plain))], side, tone, spoken, style);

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
                // A whole answer in one box has room around it; a few letters inside a word stay close to the rest.
                var (side, over) = from == 0 && to == cells.Count ? (MarkInset, 4d) : (3d, 0d);
                part = part.Padding(new EdgeInsets(over, side, over, side)).Background(shape.Fill(line.Opacity(0.14)))
                    .Overlay(tone == SquareTone.Wrong || text.Length == 0 ? shape.StrokeBorder(line, 2, 6, 4) : shape.StrokeBorder(line, 2));
            }
            parts.Add(part);
        }
        return new HStack(key) { Spacing = 1, Children = [.. parts] }
            .AccessibilityElement(AccessibilityChildBehavior.Ignore).AccessibilityLabel(spoken).AccessibilityIdentifier(key);
    }

    /// <summary>
    /// A sentence with what changed in it boxed: a whole word, or the part of one that differs. Its lines are
    /// broken here, between words and by about how wide they are, because a box cannot be part of a running text.
    /// </summary>
    internal static Element Sentence(string key, IReadOnlyList<SentenceWord> words, double points, double width, SquareTone tone, string spoken, string speech, AppStyle style)
    {
        var drawn = new List<(double, bool, Element[])>();
        for (var i = 0; i < words.Count; i++)
        {
            var word = words[i];
            if (word.Parts.Length == 0)
                continue;
            // Parts wrap each on its own, so a word longer than the line is marked whole.
            if (word.Parts.Length > 1 && Wide(word.Text, points) > width)
                word = new([new(word.Text, true)]);
            drawn.Add((Wide(word.Text, points) + word.Parts.Count(part => part.Differs) * 6, false, [.. word.Parts.Select((part, at) => Part($"{key}.{i}.{at}", part))]));
        }
        return Flow(key, drawn, points, width, spoken);

        Element Part(string id, AnswerCell part)
        {
            var drawn = style.Sized(id, part.Text, points, 600, speechLanguage: speech);
            if (!part.Differs)
                return drawn;
            var line = (tone == SquareTone.Wrong ? AppColors.Danger : AppColors.Success).ToColor();
            var shape = Shape.RoundedRectangle(4);
            return drawn.Padding(new EdgeInsets(0, 3, 0, 3)).Background(shape.Fill(line.Opacity(0.14)))
                .Overlay(tone == SquareTone.Wrong ? shape.StrokeBorder(line, 2, 6, 4) : shape.StrokeBorder(line, 2));
        }
    }

    /// <summary>About how wide a text is at a size: Hangul and the like are as wide as they are high.</summary>
    internal static double Wide(string text, double points) => text.Sum(c => c > 0x2E80 ? 0.92 : 0.58) * points;

    /// <summary>A text letter by letter, for a line to break between; a mark stays with the letter before it.</summary>
    internal static List<string> Pieces(string text)
    {
        var pieces = new List<string>();
        var letters = StringInfo.GetTextElementEnumerator(text);
        while (letters.MoveNext())
        {
            var letter = letters.GetTextElement();
            if (pieces.Count > 0 && char.IsPunctuation(letter, 0))
                pieces[^1] += letter;
            else
                pieces.Add(letter);
        }
        return pieces;
    }

    /// <summary>Words that are drawn in parts, on as many lines as they need. One element to VoiceOver.</summary>
    /// <param name="words">A glued one follows the one before it without a space.</param>
    internal static Element Flow(string key, IEnumerable<(double Width, bool Glued, Element[] Parts)> words, double points, double width, string spoken)
    {
        var space = points * 0.28;
        var lines = new List<List<List<Element>>> { new() };
        var used = 0.0;
        foreach (var (wide, glued, parts) in words)
        {
            var gap = used > 0 && !glued ? space : 0;
            if (used > 0 && used + gap + wide > width)
            {
                lines.Add([]);
                (used, gap) = (0, 0);
            }
            if (glued && used > 0)
                lines[^1][^1].AddRange(parts);
            else
                lines[^1].Add([.. parts]);
            used += gap + wide;
        }
        return new VStack(key)
        {
            Spacing = 4,
            Alignment = HorizontalAlignment.Leading,
            Children = [.. lines.Select((line, i) => (Element)new HStack($"{key}.line.{i}")
            {
                Spacing = space,
                Children = [.. line.Select((word, at) => word is [var whole] ? whole : new HStack($"{key}.word.{i}.{at}") { Spacing = 0, Children = [.. word] })],
            })],
        }.AccessibilityElement(AccessibilityChildBehavior.Ignore).AccessibilityLabel(spoken).AccessibilityIdentifier(key);
    }

    // The line carries the meaning as well as the colour: dashed is wrong or missing, solid and thick is right.
    private static Element Square(string key, AnswerCell cell, double side, SquareTone tone, AppStyle style)
    {
        var marked = cell.Differs && tone != SquareTone.Plain;
        var line = (marked ? tone == SquareTone.Wrong ? AppColors.Danger : AppColors.Success : AppColors.Border).ToColor();
        var shape = Shape.RoundedRectangle(4);
        if (marked && tone == SquareTone.Filled)
            return new VStack(key) { Spacing = 0, Children = [style.Sized(key + ".text", cell.Text, side * 0.6, 600, AppColors.OnPrimary)] }
                .Frame(width: side, height: side).Background(shape.Fill(AppColors.Primary.ToColor()));
        var thick = side >= 80 ? 3 : 2;
        // An empty square keeps a space, so it is as tall as the others.
        return new VStack(key) { Spacing = 0, Children = [style.Sized(key + ".text", cell.Text.Length == 0 ? " " : cell.Text, side * 0.6, 600)] }
            .Frame(width: side, height: side)
            .Background(shape.Fill(marked ? line.Opacity(0.14) : AppColors.Page.ToColor()))
            .Overlay(!marked ? shape.StrokeBorder(line)
                : tone == SquareTone.Wrong || cell.Text.Length == 0 ? shape.StrokeBorder(line, thick, 6, 4) : shape.StrokeBorder(line, thick));
    }
}
