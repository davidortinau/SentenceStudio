using Microsoft.SwiftUI.Elements;
using SentenceStudio.Native.iOS.Styling;

namespace SentenceStudio.Native.iOS.Views.Activities;

/// <summary>A word to tap. A used one is dimmed with a dashed line; one that can be removed has a cross.</summary>
internal sealed record WordChip(string Id, string Text, string Spoken, Action Action, bool Used = false, bool Removes = false);

/// <summary>Words to tap, on as many lines as they need.</summary>
internal static class WordChips
{
    internal static Element Draw(string id, IEnumerable<WordChip> chips, double points, double width, bool enabled, string speech, AppStyle style)
    {
        const double gap = 8;
        var size = points * Math.Min(style.TextScale, 1.6);
        var lines = new List<List<Element>> { new() };
        var used = 0.0;
        foreach (var chip in chips)
        {
            var wide = Math.Min(width, WordSquares.Wide(chip.Text, size) + 26 + (chip.Removes ? 24 : 0));
            if (used > 0 && used + gap + wide > width)
            {
                lines.Add([]);
                used = 0;
            }
            lines[^1].Add(Chip(chip, size, enabled, speech, style));
            used += (used > 0 ? gap : 0) + wide;
        }
        return new VStack(id)
        {
            Spacing = gap,
            Alignment = HorizontalAlignment.Leading,
            Children = [.. lines.Select((line, at) => (Element)new HStack($"{id}.line.{at}") { Spacing = gap, Children = [.. line] })],
        };
    }

    private static ActionButton Chip(WordChip chip, double size, bool enabled, string speech, AppStyle style)
    {
        var shape = Shape.RoundedRectangle(8);
        var line = AppColors.Border.ToColor();
        List<Element> parts = [style.Sized(chip.Id + ".text", chip.Text, size, 600, chip.Used ? AppColors.Secondary : null, speech)];
        if (chip.Removes)
            parts.Add(AppStyle.Glyph(chip.Id + ".cross", "xmark", AppColors.Secondary, size: 13));
        var label = new HStack(chip.Id + ".row") { Spacing = 10, Children = [.. parts] }
            .Padding(new EdgeInsets(6, 12, 6, 12)).Frame(minHeight: LayoutMetrics.MinimumTouchHeight);
        return new(chip.Id)
        {
            Style = "plain",
            IsEnabled = enabled,
            AccessibilityText = chip.Spoken,
            AccessibilitySelected = chip.Used,
            Action = chip.Action,
            Children =
            [
                chip.Used ? label.Overlay(shape.StrokeBorder(line, 1, 5, 4)).ContentShape(shape)
                    : label.Background(shape.Fill(AppColors.Elevated.ToColor())).Overlay(shape.StrokeBorder(line, 1)).ContentShape(shape),
            ],
        };
    }
}
