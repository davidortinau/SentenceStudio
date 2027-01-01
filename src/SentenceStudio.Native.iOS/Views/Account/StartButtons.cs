using Microsoft.SwiftUI.Elements;
using SentenceStudio.Native.iOS.Styling;

namespace SentenceStudio.Native.iOS.Views.Account;

/// <summary>The start's buttons: the one that leads on, the quiet one under it, and a word that is a link.</summary>
internal static class StartButtons
{
    internal static ActionButton Leading(AppStyle style, string id, string title, Action action, bool enabled = true) => new(id)
    {
        Style = "plain",
        IsEnabled = enabled,
        AccessibilityText = title,
        Action = action,
        Children = [Label(style, id, title, TextRole.Body1Bold, AppColors.OnPrimary, 56)
            .Background(AppColors.Primary.ToColor(), Shape.Capsule).ContentShape(Shape.Capsule).Opacity(enabled ? 1 : 0.65)],
    };

    internal static ActionButton Quiet(AppStyle style, string id, string title, Action action, string symbol = "") => new(id)
    {
        Style = "plain",
        AccessibilityText = title,
        Action = action,
        Children = [(symbol.Length == 0 ? Label(style, id, title, TextRole.Body1Strong, AppColors.Text, LayoutMetrics.MinimumTouchHeight)
            : new HStack(id + ".label.row")
            {
                Spacing = 6,
                Children = [AppStyle.Glyph(id + ".symbol", symbol, AppColors.Secondary, size: 17), style.Text(id + ".label", title, TextRole.Body1, AppTextTone.Secondary)],
            }.Frame(maxWidth: double.PositiveInfinity, minHeight: LayoutMetrics.MinimumTouchHeight)).ContentShape(Shape.Rectangle)],
    };

    internal static ActionButton Link(AppStyle style, string id, string title, Action action, bool enabled) => new(id)
    {
        Style = "plain",
        IsEnabled = enabled,
        AccessibilityText = title,
        Action = action,
        Children = [((Element)style.Text(id + ".label", title, TextRole.Body1Strong, color: AppColors.PrimaryText))
            .Frame(minHeight: LayoutMetrics.MinimumTouchHeight).ContentShape(Shape.Rectangle)],
    };

    private static Element Label(AppStyle style, string id, string title, TextRole role, ColorPair ink, double height) =>
        ((Element)style.Text(id + ".label", title, role, color: ink)).MultilineTextAlignment(TextAlignment.Center)
            .Padding(new EdgeInsets(6, 20, 6, 20)).Frame(maxWidth: double.PositiveInfinity, minHeight: height);
}
