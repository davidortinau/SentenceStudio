using System.Collections.Immutable;
using Microsoft.SwiftUI.Elements;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Services.DailyReview;

namespace SentenceStudio.Native.iOS.Views.Activities;

/// <summary>One of the answers to choose from: a word being learned, what it means, and what it was.</summary>
internal sealed record AnswerChoice(string? Word, string? Meaning, bool IsRight, bool IsChosen);

/// <summary>A missed answer and the right one. <see cref="Compared"/> is null when nothing was written.</summary>
internal sealed record MissedAnswer(string Input, string Correct, AnswerComparison? Compared);

/// <summary>
/// What the activities show of an answer: a missed word over the right one, a sentence over its corrected
/// one, and the choices before and after one is taken.
/// </summary>
/// <param name="speech">The language tag of the words being learned.</param>
internal sealed class AnswerParts(DailyReviewText text, string speech, AppStyle style)
{
    private const double LabelSize = ActivityScreen.LabelSize;

    internal Element Small(string id, string value) => style.Sized(id, value, LabelSize * style.TextScale, color: AppColors.Secondary);

    internal static Element Beside(string id, double spacing, AppStyle style, params Element[] parts) => ActivityScreen.Stacks(style)
        ? new VStack(id) { Spacing = 4, Alignment = HorizontalAlignment.Leading, Children = parts } : new HStack(id) { Spacing = spacing, Children = parts };

    // ---- Words --------------------------------------------------------------------------------

    /// <summary>A word to look at, in squares, or as text when it has spaces, is long or is not Korean.</summary>
    internal Element Word(string id, string word, double side, double width, SquareTone tone, string spoken) =>
        AnswerComparison.InSquares(word) && WordSquares.Side(AnswerComparison.Cells(word).Length, side * Math.Min(style.TextScale, 1.5), width) is { } fits
            ? WordSquares.Word(id, word, fits, tone, spoken, style)
            : style.Sized(id, word, (word.Length > 14 ? side * 0.4 : side * 0.6) * Math.Min(style.TextScale, 1.5), 700, speechLanguage: word.Any(c => c > 0x2E80) ? speech : string.Empty);

    /// <summary>A word in squares, or in one line of text with the same marks when it is longer, has spaces or is not Korean.</summary>
    /// <param name="letters">How many letters the size is for, when rows of different lengths are to look alike.</param>
    internal Element Row(string id, IReadOnlyList<AnswerCell> cells, bool squares, double wanted, double width, SquareTone tone, string spoken, int letters = 0)
    {
        if (squares && WordSquares.Side(cells.Count, wanted, width) is { } side)
            return WordSquares.Row(id, [.. cells], side, tone, spoken, style);
        return WordSquares.Line(id, cells, Math.Clamp(width / Math.Max(1, cells.All(cell => cell.Text.Length < 2) ? cells.Count : Math.Max(letters, Letters(cells)) * 0.6), 20, 40 * style.TextScale), tone, spoken, speech, style);
    }

    private static int Letters(IEnumerable<AnswerCell> cells) => cells.Sum(cell => Math.Max(1, cell.Text.Length));

    /// <summary>A typed answer that is right.</summary>
    internal Element Right(string id, string input, double wanted, double width) =>
        Row(id, [.. AnswerComparison.Cells(input).Select(cell => new AnswerCell(cell, true))], AnswerComparison.InSquares(input),
            wanted * style.TextScale, width, SquareTone.Right, text.Format("DailyReview_YouWroteSpoken", input));

    /// <summary>
    /// What was written over what is correct, and under them the line where the right one is typed, until
    /// it is. The rows share their columns, so a wrong syllable stands over the right one.
    /// </summary>
    /// <param name="height">The height the pane has; 0 when it is not known.</param>
    /// <param name="line">The line, for a text size and a width; null once the right answer is typed.</param>
    internal List<Element> Missed(string id, MissedAnswer missed, double wanted, double width, double height, bool two, Func<double, double, Element>? line)
    {
        var compared = missed.Compared;
        var right = compared?.Correct ?? [.. AnswerComparison.Cells(missed.Correct).Select(cell => new AnswerCell(cell, true))];
        var squares = compared?.FitsSquares ?? AnswerComparison.InSquares(missed.Correct);
        var letters = Math.Max(Letters(right), Letters(compared?.Wrote ?? []));
        var stacked = ActivityScreen.Stacks(style);
        var labelWidth = stacked ? 0 : 84;
        var room = width - labelWidth - (stacked ? 0 : LayoutMetrics.ItemGap);
        // Two rows and the line under them stay in view over the keyboard, down to the smallest square.
        wanted *= style.TextScale;
        if (height > 0)
            wanted = Math.Min(wanted, Math.Max(WordSquares.Smallest * Math.Clamp(style.TextScale, 1, 1.3), (height - (two ? 100 : 200) * Math.Max(1, style.TextScale)) / 2));
        var rows = new List<Element>();
        if (compared is not null)
            rows.Add(Labelled("wrote", "DailyReview_YouWrote", Row(id + ".wrote", compared.Wrote, squares, wanted, room,
                SquareTone.Wrong, text.Format("DailyReview_YouWroteSpoken", missed.Input), letters)));
        rows.Add(Labelled("correct", "DailyReview_CorrectAnswer", Row(id + ".correct", right, squares, wanted, room,
            SquareTone.Right, text.Format("DailyReview_CorrectAnswerSpoken", missed.Correct), letters)));
        rows.Add(Labelled("again", "DailyReview_WriteIt", line is not null
            ? line(Math.Max(32, wanted * 0.6) / Math.Clamp(style.TextScale, 1, NativeAdaptiveLayout.ActivitySideBySideMaxTextScale), room)
            : Row(id, [.. right.Where(cell => cell.Text.Length > 0).Select(cell => cell with { Differs = true })], squares, wanted, room, SquareTone.Right, text["DailyReview_Correct"], letters)));
        return rows;

        Element Labelled(string name, string key, Element row)
        {
            var label = Small($"{id}.{name}.label", text[key]);
            row = row.Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading);
            return stacked ? new VStack($"{id}.{name}.row") { Spacing = 4, Alignment = HorizontalAlignment.Leading, Children = [label, row] }
                : new HStack($"{id}.{name}.row") { Spacing = LayoutMetrics.ItemGap, Children = [label.Frame(width: labelWidth, alignment: Alignment.Leading), row] };
        }
    }

    // ---- Sentences ----------------------------------------------------------------------------

    /// <summary>The learner's sentence over the corrected one, with what changed marked in both.</summary>
    internal List<Element> Corrected(string id, string wrote, string correct, SentenceComparison compared, double points, double width) =>
    [
        Caption(id, "DailyReview_YouWrote"), WordSquares.Sentence(id, compared.Wrote, points, width, SquareTone.Wrong, wrote, speech, style),
        Caption(id, "DailyReview_Corrected"), WordSquares.Sentence(id + ".corrected", compared.Correct, points, width, SquareTone.Right, correct, speech, style),
    ];

    /// <summary>The learner's sentence with nothing marked, and an example of one when there is one to show.</summary>
    internal List<Element> Sentence(string id, string wrote, string? example, double points)
    {
        var lines = new List<Element>();
        if (wrote.Length > 0)
            lines.Add(style.Sized(id, wrote, points, 600, speechLanguage: speech));
        if (example is { Length: > 0 })
            lines.AddRange([Caption(id, "DailyReview_ExampleTitle"), style.Sized(id + ".example", example, points * 0.8, 600, speechLanguage: speech)]);
        return lines;
    }

    private Element Caption(string id, string key) => Small(id + key, text[key]);

    /// <summary>Right, wrong or neither, by symbol and words as well as colour, and what follows from it.</summary>
    internal List<Element> Verdict(string id, bool? isRight, string title, string? body, double size)
    {
        var (symbol, color) = isRight switch
        {
            true => ("checkmark.circle.fill", AppColors.Success),
            false => ("xmark.circle.fill", AppColors.Danger),
            null => ("info.circle.fill", AppColors.Secondary),
        };
        List<Element> lines =
        [
            new HStack(id + ".row")
            {
                Spacing = 6,
                Children = [AppStyle.Glyph(id + ".mark", symbol, color, size: size), style.Sized(id + ".title", title, size, 600)],
            },
        ];
        if (body is { Length: > 0 })
            lines.Add(style.Sized(id + ".body", body, size * 0.9));
        return lines;
    }

    // ---- Choices ------------------------------------------------------------------------------

    /// <summary>A row that is a button until it is answered; then it only says what it was. Its line marks a choice, and rows share the height.</summary>
    internal static Element Choice(string id, List<Element> row, string spoken, Action action, bool enabled, bool selected, bool fills)
    {
        var line = (selected ? AppColors.Primary : AppColors.Border).ToColor();
        var shape = Shape.RoundedRectangle(8);
        Element label = new HStack(id + ".row") { Spacing = 12, Children = [.. row] }
            .Padding(new EdgeInsets(4, 12, 4, 12))
            .Frame(maxWidth: double.PositiveInfinity, minHeight: LayoutMetrics.MinimumTouchHeight, maxHeight: fills ? double.PositiveInfinity : null, alignment: Alignment.Leading)
            .Background(shape.Fill(AppColors.Elevated.ToColor())).Overlay(shape.StrokeBorder(line, selected ? 3 : 1)).ContentShape(shape);
        return enabled
            ? new ActionButton(id) { Style = "plain", FlexibleWidth = true, AccessibilityText = spoken, AccessibilitySelected = selected, Action = action, Children = [label] }
            : label.AccessibilityElement(AccessibilityChildBehavior.Ignore).AccessibilityLabel(spoken).AccessibilityIdentifier(id);
    }

    /// <summary>
    /// The choices, "{id}.{index}". They show one language until one is taken; then each says what it was,
    /// which is where a mix-up shows.
    /// </summary>
    /// <param name="asksWord">The words are chosen from; otherwise the meanings are.</param>
    internal List<Element> Choices(string id, ImmutableArray<AnswerChoice> choices, bool asksWord, bool answered, double width, bool two, Action<int> choose) =>
        [.. choices.Select((choice, index) => Option($"{id}.{index}", choice, asksWord, answered, width, two, () => choose(index)))];

    private Element Option(string id, AnswerChoice choice, bool asksWord, bool answered, double width, bool two, Action choose)
    {
        var (word, meaning) = (choice.Word, choice.Meaning);
        var tone = !answered ? SquareTone.Plain : choice.IsRight ? SquareTone.Right : choice.IsChosen ? SquareTone.Wrong : SquareTone.Plain;
        var said = new List<Element>();
        if (word is { Length: > 0 } && (asksWord || answered))
            said.Add(Word(id + ".word", word, two ? 56 : 44, width * 0.5, tone, word));
        if (!asksWord || answered)
            said.Add(style.Sized(id + ".text", meaning ?? string.Empty, (answered ? two ? 20 : 18 : two ? 28 : 22) * style.TextScale, 600));
        List<Element> row = [Beside(id + ".said", 12, style, [.. said]), new Spacer(id + ".space") { MinLength = 0 }];
        var mark = !answered ? null : choice.IsRight ? text["DailyReview_Correct"] : choice.IsChosen ? text["DailyReview_YourChoice"] : null;
        if (mark is not null)
        {
            var color = choice.IsRight ? AppColors.Success : AppColors.Danger;
            if (two)
                row.Add(style.Sized(id + ".mark.text", mark, LabelSize * style.TextScale, 600));
            row.Add(AppStyle.Glyph(id + ".mark", choice.IsRight ? "checkmark.circle.fill" : "xmark.circle.fill", color, size: 20));
        }
        var (first, second) = asksWord ? (word, meaning) : (meaning, word);
        var spoken = string.Join(", ", new[] { first, answered ? second : null, mark }.Where(part => !string.IsNullOrEmpty(part)));
        return Choice(id, row, spoken, choose, !answered, choice.IsChosen && !answered, fills: two);
    }

    /// <summary>
    /// A choice in a plain list, with what it is in the other language under it once it is answered. A line
    /// parts it from the next one; the right one has a solid border and a wrong one a dashed one.
    /// </summary>
    /// <param name="hidden">Only the place of it: nothing in it is seen or read yet.</param>
    internal Element Listed(string id, string said, string? other, bool right, bool wrong, bool answered, bool hidden, string spoken, bool enabled, bool two, Action choose)
    {
        var mark = right ? text["DailyReview_CorrectAnswer"] : wrong ? text["DailyReview_YourChoice"] : null;
        List<Element> lines = [style.Sized(id + ".text", hidden ? " " : said, (answered ? two ? 26 : 20 : two ? 28 : 22) * style.TextScale, 600)];
        if (other is { Length: > 0 })
            lines.Add(style.Sized(id + ".other", other, (two ? 20 : LabelSize) * style.TextScale, color: AppColors.Secondary));
        List<Element> row = [new VStack(id + ".said") { Spacing = 2, Alignment = HorizontalAlignment.Leading, Children = [.. lines] }, new Spacer(id + ".space") { MinLength = 0 }];
        if (mark is not null)
        {
            var color = right ? AppColors.Success : AppColors.Danger;
            Element[] marked = [style.Sized(id + ".mark.text", mark, LabelSize * style.TextScale, 600, color), AppStyle.Glyph(id + ".mark", right ? "checkmark" : "xmark", color, size: 16)];
            // Large text needs the width: what the choice was stands under it.
            if (ActivityScreen.Stacks(style))
                row = [new VStack(id + ".marked") { Spacing = 4, Alignment = HorizontalAlignment.Leading, Children = [row[0], new HStack(id + ".mark.row") { Spacing = 8, Children = marked }] }, row[1]];
            else
                row.AddRange(marked);
        }
        var shape = Shape.RoundedRectangle(8);
        Element label = new HStack(id + ".row") { Spacing = 8, Children = [.. row] }
            .Padding(new EdgeInsets(6, 12, 6, 12))
            .Frame(maxWidth: double.PositiveInfinity, minHeight: two ? LayoutMetrics.MinimumTouchHeight : answered ? 52 : 62, maxHeight: two ? 120 : null, alignment: Alignment.Leading);
        if (mark is not null)
        {
            var line = (right ? AppColors.Success : AppColors.Danger).ToColor();
            label = label.Background(shape.Fill(line.Opacity(0.14))).Overlay(right ? shape.StrokeBorder(line, 3) : shape.StrokeBorder(line, 3, 6, 4));
        }
        else if (!answered)
            label = new VStack(id + ".ruled") { Spacing = 0, Children = [label, new Divider(id + ".rule")] };
        label = label.ContentShape(Shape.Rectangle);
        if (enabled || hidden)
        {
            var button = new ActionButton(id) { Style = "plain", FlexibleWidth = true, IsEnabled = enabled, AccessibilityText = spoken, Action = choose, Children = [label] };
            return hidden ? new Group(id + ".hidden") { AccessibilityHidden = true, Children = [button] } : button;
        }
        var read = string.Join(", ", new[] { spoken, other, mark }.Where(part => !string.IsNullOrEmpty(part)));
        return label.AccessibilityElement(AccessibilityChildBehavior.Ignore).AccessibilityLabel(read).AccessibilityIdentifier(id);
    }

    // ---- Sound --------------------------------------------------------------------------------

    /// <summary>A round button with a symbol; a <paramref name="prominent"/> one has the theme's colour and that diameter.</summary>
    internal static ActionButton Circle(string id, string symbol, string label, Action action, bool enabled = true, double prominent = 0)
    {
        var fill = prominent > 0 ? AppColors.Primary : AppColors.Elevated;
        var ink = prominent > 0 ? AppColors.OnPrimary : AppColors.Text;
        return new(id)
        {
            Style = "plain",
            AccessibilityText = label,
            IsEnabled = enabled,
            DisabledOpacity = 0.45,
            Action = action,
            Children =
            [
                new AppCircle(id + ".circle")
                {
                    Diameter = prominent > 0 ? prominent : LayoutMetrics.MinimumTouchHeight,
                    FillLight = fill.Light,
                    FillDark = fill.Dark,
                    BorderLight = AppColors.Border.Light,
                    BorderDark = AppColors.Border.Dark,
                    BorderWidth = prominent > 0 ? 0 : 1,
                    Children = [new AppSymbol(id + ".symbol") { Name = symbol, ColorLight = ink.Light, ColorDark = ink.Dark, Size = prominent > 0 ? prominent * 0.4 : 16, AccessibilityHidden = true }],
                },
            ],
        };
    }
}
