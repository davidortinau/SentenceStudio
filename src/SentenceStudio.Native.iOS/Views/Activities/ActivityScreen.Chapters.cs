using Microsoft.SwiftUI.Elements;
using SentenceStudio.Native.iOS.Styling;

namespace SentenceStudio.Native.iOS.Views.Activities;

/// <summary>What a pane on the theme's colour says: a small label, the message, what follows it, and at its foot more or a button.</summary>
internal sealed record ActivityChapter(string Label, List<Element> Message, List<Element> Foot);

/// <summary>
/// The screens that start or finish something. One large message on the theme's own colour, and quietly
/// beside or under it what comes with it.
/// </summary>
internal sealed partial class ActivityScreen
{
    private const double FadeHeight = 24;
    private const double PastTheEnd = 1000;

    /// <summary>What is written on the theme's own colour.</summary>
    internal static ColorPair Ink => AppColors.OnPrimary;

    /// <summary>
    /// The coloured pane beside the rest, or over it: in one column it takes what the rest leaves, about
    /// half, and no less than what it says needs.
    /// </summary>
    /// <param name="lists">What stands beside the message is a list, which begins at the top.</param>
    internal Element Chapter(ActivityChapter chapter, List<Element> notices, List<Element> middle, List<Element> bottom, Element[] buttons, AppStyle style, bool lists = false)
    {
        var label = style.Sized(ids.Title, chapter.Label, LabelSize * style.TextScale, 600, Ink);
        if (TwoPanes(style))
            return Panes(
                Spread(ids.Subject, [.. notices, label], chapter.Message, chapter.Foot, [], style, fill: AppColors.Primary),
                Spread(ids.Action, lists ? middle : [], lists ? [] : middle, bottom, buttons, style), 0.5, double.PositiveInfinity);

        var height = Height(ids.Subject);
        Element Block(string name, List<Element> items) => new VStack(ids.Subject + name)
        {
            Spacing = LayoutMetrics.ItemGap,
            Alignment = HorizontalAlignment.Leading,
            Children = [.. items],
        }.Frame(maxWidth: OneColumnMaxWidth, alignment: Alignment.Leading).Frame(maxWidth: double.PositiveInfinity);
        Element page = new Scroll(ids.Subject)
        {
            TitleDisplayMode = "inline",
            TabBarHidden = true,
            Title = string.Empty,
            Padding = 0,
            // The colour goes on up behind the status bar; the part under it has the page's own.
            BackgroundLight = AppColors.Primary.Light,
            BackgroundDark = AppColors.Primary.Dark,
            Children =
            [
                new VStack(ids.Subject + ".chapter")
                {
                    Spacing = 0,
                    Children =
                    [
                        new VStack(ids.Subject + ".block")
                        {
                            Spacing = 0,
                            Children =
                            [
                                Block(".label", [.. notices, label]), new Spacer(ids.Subject + ".over") { MinLength = 16 },
                                Block(".message", chapter.Message), new Spacer(ids.Subject + ".under") { MinLength = 16 },
                                Block(".foot", chapter.Foot),
                            ],
                        }.Padding(new EdgeInsets(12, PaneInset, 20, PaneInset)).Frame(maxWidth: double.PositiveInfinity, maxHeight: double.PositiveInfinity)
                            .Background(AppColors.Primary.ToColor()),
                        new VStack(ids.Action)
                        {
                            Spacing = 0,
                            Children = [Block(".middle", middle), new Spacer(ids.Action + ".under") { MinLength = 12 }, Block(".bottom", bottom)],
                        }.Padding(new EdgeInsets(20, PaneInset, 12, PaneInset)).Frame(maxWidth: double.PositiveInfinity, minHeight: height * 0.45, alignment: Alignment.Top)
                            .FixedSize(false, true)
                            // It goes on under the end, so pulling the page up shows none of the colour.
                            .Padding(new EdgeInsets(0, 0, PastTheEnd, 0)).Background(AppColors.Page.ToColor()).Padding(new EdgeInsets(0, 0, -PastTheEnd, 0)),
                    ],
                }.Frame(maxWidth: double.PositiveInfinity, minHeight: height),
            ],
        }.OnGeometryChange(size => Measured(ids.Subject, size.Width, size.Height));
        // Without buttons too, so the foot of the screen is the page's colour, from side to side.
        Element foot = ((Element)Column(ids.Subject + ".buttons", buttons, OneColumnMaxWidth + 2 * PaneInset, buttons.Length > 0 ? 8 : 1, LayoutMetrics.ItemGap))
            .Frame(maxWidth: double.PositiveInfinity).Background(AppColors.Page.ToColor());
        if (buttons.Length == 0)
            return page.SafeAreaInset(VerticalEdge.Bottom, 0, [foot]);
        // What does not fit fades out over the buttons instead of being cut off at them.
        var (clear, full) = (AppColors.Page.ToColor().Opacity(0), AppColors.Page.ToColor());
        Element fade = new VStack(ids.Subject + ".fade") { Spacing = 0, AccessibilityHidden = true, Children = [] }.Frame(height: FadeHeight).Frame(maxWidth: double.PositiveInfinity)
            .Background(new LinearGradient([clear, full], UnitPoint.Top, UnitPoint.Bottom)).AllowsHitTesting(false);
        return page.SafeAreaInset(VerticalEdge.Bottom, 0, [new VStack(ids.Subject + ".end") { Spacing = 0, Children = [fade, foot] }]);
    }

    /// <summary>The one thing to do on the coloured pane: a button in the page's colours, so it stands out from it in every theme.</summary>
    internal static Element ChapterButton(string key, string title, Action action, AppStyle style) => new ActionButton(key)
    {
        Style = "plain",
        FullWidth = true,
        AccessibilityText = title,
        Action = action,
        Children =
        [
            style.Sized(key + ".title", title, 18 * style.TextScale, 600)
                .Frame(maxWidth: double.PositiveInfinity, minHeight: 54)
                .Background(Shape.RoundedRectangle(10).Fill(AppColors.Page.ToColor())).ContentShape(Shape.Rectangle),
        ],
    };

    /// <summary>The message: large, and smaller for a longer one, so it does not push the button out.</summary>
    internal static Element Message(string key, string text, bool two, AppStyle style)
    {
        double size = two ? text.Length > 34 ? 42 : 52 : text.Length > 34 ? 30 : 36;
        return new Text(key) { Value = text }
            .Font(style.SizedFont(size * Math.Min(style.TextScale, 1.5), 700, heading: style.Appearance.Selection.ThemeId == "moeum")).ForegroundStyle(Ink.ToColor())
            // All of it on as many lines as it takes: the panes' spacers would leave it one.
            .FixedSize(false, true);
    }

    /// <summary>What follows the message, under it.</summary>
    internal static Element Under(string key, string text, bool two, AppStyle style) => style.Sized(key, text, (two ? 20 : 18) * style.TextScale, color: Ink).FixedSize(false, true);

    /// <summary>Something on the coloured pane is still being made.</summary>
    internal static Element Waiting(string key) => new Progress(key)
    {
        Title = string.Empty, AccessibilityText = AppController.Text("Common_Loading"), TintLight = Ink.Light, TintDark = Ink.Dark,
    };
}
