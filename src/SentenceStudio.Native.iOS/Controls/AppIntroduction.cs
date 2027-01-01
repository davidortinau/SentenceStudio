using Microsoft.SwiftUI.Elements;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Services.Starting;

namespace SentenceStudio.Native.iOS.Controls;

/// <summary>A tab's introduction: a card in the page's flow until "Got it", and nothing after it.</summary>
internal static class AppIntroduction
{
    internal static Element[] Card(AppController controller, IntroducedTab tab, AppStyle style) => Content(controller, tab, style) is not { } content ? []
        : [content.Padding(new EdgeInsets(18, 20, 18, 20)).Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading).Background(AppColors.Primary.ToColor(), Shape.RoundedRectangle(20))];

    /// <summary>First in a list: the row is the card.</summary>
    internal static Section[] Row(AppController controller, IntroducedTab tab, AppStyle style) => Content(controller, tab, style) is not { } content ? []
        : [new Section("native.intro.section")
        {
            RowBackgroundLight = AppColors.Primary.Light,
            RowBackgroundDark = AppColors.Primary.Dark,
            Children = [content.Padding(new EdgeInsets(10, 0, 10, 0))],
        }];

    private static VStack? Content(AppController controller, IntroducedTab tab, AppStyle style)
    {
        if (controller.Introduction(tab) is not { } card)
            return null;
        var id = "native.intro." + tab.ToString().ToLowerInvariant();
        return new VStack(id)
        {
            Spacing = 8,
            Alignment = HorizontalAlignment.Leading,
            Children =
            [
                // Large text grows less, so that no word is broken beside a page.
                new Text(id + ".title") { Value = card.Title }.Font(style.SizedFont(22 * Math.Min(style.TextScale, 1.8), 700, heading: true)).ForegroundStyle(AppColors.OnPrimary.ToColor()),
                style.Text(id + ".body", card.Body, TextRole.Body1, color: AppColors.OnPrimary),
                new ActionButton(id + ".got-it")
                {
                    Style = "plain",
                    AccessibilityText = card.Button,
                    Action = () => controller.CloseIntroduction(tab),
                    Children = [((Element)style.Text(id + ".got-it.label", card.Button, TextRole.Body1Strong, color: AppColors.OnPrimary))
                        .Padding(new EdgeInsets(6, 22, 6, 22)).Frame(minHeight: LayoutMetrics.MinimumTouchHeight)
                        .Overlay(Shape.Capsule.Stroke(AppColors.OnPrimary.ToColor(), 2)).ContentShape(Shape.Capsule)],
                },
            ],
        };
    }
}
