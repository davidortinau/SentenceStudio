using System.Collections.Immutable;
using Microsoft.SwiftUI.Elements;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Shared.Services;

namespace SentenceStudio.Native.iOS.Views.Activities;

/// <summary>What the activities that ask a round of questions share: a mark for each, and going on to the next.</summary>
internal static class RoundParts
{
    /// <summary>One mark for each question, and which one this is. The marks differ in shape as well as colour.</summary>
    internal static Surface Progress(string id, ImmutableArray<VocabQuizMark> marks, string line, bool bare, AppStyle style)
    {
        List<Element> rows =
        [
            new HStack(id + ".marks") { Spacing = 4, Children = [.. marks.Select((mark, index) => Mark($"{id}.{index}", mark))] },
        ];
        if (!bare)
            rows.Add(style.Text(id + ".line", line, TextRole.Small, AppTextTone.Secondary));
        return new Surface(id) { Spacing = 4, FlexibleWidth = true, AccessibilityText = line, Children = [.. rows] };
    }

    private static Element Mark(string id, VocabQuizMark mark)
    {
        var shape = Shape.RoundedRectangle(3);
        var bar = new VStack(id) { Children = [] }.Frame(maxWidth: double.PositiveInfinity, minHeight: 7, maxHeight: 7);
        return mark switch
        {
            VocabQuizMark.Right => bar.Background(shape.Fill(AppColors.Primary.ToColor())),
            VocabQuizMark.Wrong => bar.Overlay(shape.StrokeBorder(AppColors.Danger.ToColor(), 2)),
            VocabQuizMark.Current => bar.Background(shape.Fill(AppColors.Text.ToColor())),
            _ => bar.Background(shape.Fill(AppColors.Border.ToColor())),
        };
    }

    /// <summary>The share of the wait that is over; null when there is none, or when it is not to be seen.</summary>
    internal static double? Waited(DateTimeOffset? since, int durationMs) => since is { } started && durationMs > 0 && !NativeMotion.IsReduced
        ? Math.Clamp((DateTimeOffset.UtcNow - started).TotalMilliseconds / durationMs, 0, 1) : null;

    /// <summary>Next, filling while it counts down to going on by itself. Without motion the button stays still; the time is the same.</summary>
    internal static Element Filling(string id, string title, Action action, bool enabled, double done, string announcement, double request, AppStyle style)
    {
        var shape = Shape.RoundedRectangle(style.Appearance.BootstrapRadius);
        var fill = AppColors.Primary.ToColor();
        var metrics = Typography.For(TextRole.Button, style.ViewportWidth, 1, style.Appearance.Selection.ThemeId);
        return new ActionButton(id)
        {
            Style = "plain",
            FullWidth = true,
            IsEnabled = enabled,
            AccessibilityText = title,
            Announcement = announcement,
            AnnouncementRequest = request,
            Action = action,
            Children =
            [
                style.Sized(id + ".title", title, metrics.Size * style.TextScale, style.Appearance.FontWeight(metrics.Weight), AppColors.OnPrimary)
                    .Padding(new EdgeInsets(10, 0, 10, 0)).Frame(maxWidth: double.PositiveInfinity, minHeight: LayoutMetrics.MinimumTouchHeight)
                    .Background(new LinearGradient(new GradientStop[] { new(fill, 0), new(fill, done), new(fill.Opacity(0.8), done), new(fill.Opacity(0.8), 1) }, UnitPoint.Leading, UnitPoint.Trailing))
                    .ClipShape(shape).Overlay(shape.StrokeBorder(fill, 2)).ContentShape(shape),
            ],
        };
    }
}
