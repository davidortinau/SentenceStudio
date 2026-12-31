using System.Collections.Immutable;
using Microsoft.SwiftUI.Elements;
using SentenceStudio.Native.iOS.Styling;

namespace SentenceStudio.Native.iOS.Views.Activities;

/// <summary>The automation IDs one activity gives the parts of its screen.</summary>
internal sealed record ActivityScreenIds(string Screen, string Subject, string Action, string Title);

/// <summary>
/// The screen the activities share. Every step is two groups, what to look at (the subject) and what to
/// do about it (the action, with its buttons at the bottom); only where they go changes with the window.
/// A chapter, which starts or finishes something, has its message on the theme's own colour. The words
/// and what is typed are the activity's, so a fold or a rotation loses nothing.
/// </summary>
internal sealed partial class ActivityScreen(ActivityHost host, ActivityScreenIds ids)
{
    private const double SideBySidePhoneMinHeight = 500;
    private const double DesktopColumnMaxWidth = 640;
    private const double SubjectShare = 0.39;
    private const double PaneInset = 16;
    private const double ShortPane = 400;
    private const double KeyboardLeaves = 480;
    private const double SteadyTitleShare = 0.3;

    /// <summary>The smallest text on these screens.</summary>
    internal const double LabelSize = 17;

    /// <summary>A question to read, from its top.</summary>
    internal void Shows(int question) => (Reveals, Question) = (null, question);

    /// <summary>Changes with each question, which then opens at its top and not where the last one was left. 0 leaves the panes alone.</summary>
    internal int Question { get; set; }

    /// <summary>What has to be in view when <see cref="Question"/> changes, in place of the top: at large text the line to type on is below it.</summary>
    internal string? Reveals { get; set; }

    /// <summary>
    /// A question with choices. Nothing in it moves when it is answered: what is asked keeps its place under the
    /// title, and in one column the choices stand on the buttons with the explanation in the space over them.
    /// </summary>
    internal bool Steady { get; set; }

    // The room each pane has: the screen's size alone does not say what the keyboard and buttons leave.
    private readonly Dictionary<string, (double Width, double Height)> _room = [];

    private static double OneColumnMaxWidth => OperatingSystem.IsMacOS() ? DesktopColumnMaxWidth : NativeAdaptiveLayout.ActivityColumnWidth;

    /// <summary>From this text size a word and what is said of it go over each other, not beside.</summary>
    internal static bool Stacks(AppStyle style) => style.TextScale > 1.3;

    /// <summary>The root of the page: a component's root has to stay the same element while the layout inside it changes with a fold.</summary>
    internal Element Root(Element layout) => new VStack(ids.Screen) { Spacing = 0, Children = [layout] };

    // A partly folded phone comes first: held upright it is narrower than two columns need.
    internal bool TwoPanes(AppStyle style) => host.HingePartlyOpen()
        || !OperatingSystem.IsMacOS() && style.TextScale <= NativeAdaptiveLayout.ActivitySideBySideMaxTextScale && style.ViewportWidth >= NativeAdaptiveLayout.ActivitySideBySideWidth
        && (!NativeDeviceIdiom.IsPhone || style.ViewportHeight >= SideBySidePhoneMinHeight);

    /// <summary>One column with little height, as over the keyboard; false until it was measured.</summary>
    internal bool IsShort(AppStyle style) => !TwoPanes(style) && Height(ids.Subject) is > 0 and var height && height < ShortPane * style.TextScale;

    /// <summary>Large text in one column over the keyboard: only the line and the main button fit.</summary>
    private bool IsCramped(AppStyle style) => Stacks(style) && !TwoPanes(style) && Height(ids.Subject) is > 0 and < KeyboardLeaves;

    /// <summary>A sentence is being typed: nothing moves, but where the text is large the line is brought into view over the keyboard.</summary>
    /// <param name="line">Counts the lines of this session, from 1.</param>
    internal void Typing(string id, int line, AppStyle style) =>
        (Reveals, Question) = IsCramped(style) ? (id + ".line", 1000 + line) : (null, 0);

    /// <summary>The pair under a line, or the main one alone when there is no room for more until the keyboard is put away.</summary>
    internal Element UnderLine(AppStyle style, Element other, Element main) => IsCramped(style) ? main : Pair(style, other, main);

    /// <summary>The height the pane with the answer has; 0 until it was measured.</summary>
    internal double AnswerHeight(AppStyle style) => Height(TwoPanes(style) ? ids.Action : ids.Subject);

    /// <summary>The width what is asked has.</summary>
    internal double SubjectWidth(AppStyle style) => ContentWidth(ids.Subject, style);

    /// <summary>The width the answer has: beside what is asked, or under it.</summary>
    internal double AnswerWidth(AppStyle style) => ContentWidth(TwoPanes(style) ? ids.Action : ids.Subject, style);

    private double Height(string key) => _room.TryGetValue(key, out var room) ? room.Height : 0;

    // Before a pane was measured, what the screen's own size suggests.
    private double ContentWidth(string key, AppStyle style)
    {
        var width = _room.TryGetValue(key, out var room) ? room.Width
            : key == ids.Action ? style.ViewportWidth * (1 - SubjectShare) : style.ViewportWidth;
        return Math.Max(0, (key == ids.Action ? width : Math.Min(width, OneColumnMaxWidth)) - 2 * PaneInset);
    }

    private void Measured(string key, double width, double height)
    {
        if (_room.TryGetValue(key, out var room) && Math.Abs(room.Width - width) < 1 && Math.Abs(room.Height - height) < 1)
            return;
        _room[key] = (width, height);
        host.Publish();
    }

    /// <summary>
    /// A step: <paramref name="top"/>, what it is <paramref name="about"/> and what is
    /// <paramref name="explained"/> on one side, the <paramref name="answer"/> and the buttons on the
    /// other; or all of it in one column, with the answer in the middle.
    /// </summary>
    /// <param name="over">Over the answer: what is asked, when a picture has the side it would be on.</param>
    /// <param name="halves">Both sides are as wide, as for a picture.</param>
    internal Element Practice(List<Element> top, List<Element> about, List<Element> answer, List<Element> explained, Element[] buttons, AppStyle style,
        List<Element>? over = null, bool halves = false) =>
        TwoPanes(style)
            ? Panes(Spread(ids.Subject, top, about, explained, [], style), Spread(ids.Action, over ?? [], answer, [], buttons, style), halves ? 0.5 : SubjectShare, NativeAdaptiveLayout.ActivityMaxWidth)
            : Steady ? Spread(ids.Subject, [.. top, .. about], explained, answer, buttons, style, OneColumnMaxWidth)
            : Spread(ids.Subject, [.. top, .. about, .. over ?? []], answer, explained, buttons, style, OneColumnMaxWidth);

    /// <summary>What is asked, and then what became of the answer, in the same size and with room for the <paramref name="lines"/> either may take.</summary>
    internal static Element Title(string id, string text, bool two, AppStyle style, ColorPair? color = null, string speech = "", int lines = 2)
    {
        var points = (two ? 26 : 21) * style.TextScale;
        return style.Sized(id, text, points, 600, color, speech).FixedSize(false, true).Frame(maxWidth: double.PositiveInfinity, minHeight: points * 1.22 * lines, alignment: Alignment.TopLeading);
    }

    /// <summary>The place of a button that is not there yet, so what is over it does not move when it comes.</summary>
    internal static Element Kept(Element button) => new Group(button.Key + ".kept") { AccessibilityHidden = true, Children = [button.Opacity(0)] };

    /// <summary>One thing with all the room over the buttons: it is given the width and height there are.</summary>
    internal Element Whole(List<Element> top, Func<double, double, Element> fills, Element[] buttons, AppStyle style)
    {
        // Before it was measured, small: what is wider than the room would widen it for good.
        var room = _room.TryGetValue(ids.Subject, out var known) ? known : (style.ViewportWidth * 0.5, style.ViewportHeight * 0.5);
        return new Scroll(ids.Subject)
        {
            TitleDisplayMode = "inline",
            TabBarHidden = true,
            Title = string.Empty,
            Padding = 0,
            BackgroundLight = AppColors.Page.Light,
            BackgroundDark = AppColors.Page.Dark,
            Children =
            [
                new VStack(ids.Subject + ".whole")
                {
                    Spacing = LayoutMetrics.ItemGap,
                    Children = [.. top, fills(Math.Max(1, room.Item1 - 2 * PaneInset), Math.Max(1, room.Item2 - 16))],
                }.Padding(new EdgeInsets(8, PaneInset, 8, PaneInset)).Frame(maxWidth: double.PositiveInfinity, minHeight: Height(ids.Subject)),
            ],
        }.OnGeometryChange(size => Measured(ids.Subject, size.Width, size.Height))
            .SafeAreaInset(VerticalEdge.Bottom, 0, [Column(ids.Subject + ".buttons", buttons, 0, 8, LayoutMetrics.ItemGap, AppColors.Page)]);
    }

    /// <summary>The height what is asked has; before it was measured, what the screen's own size suggests.</summary>
    internal double SubjectHeight(AppStyle style) => Height(ids.Subject) is > 0 and var height ? height : style.ViewportHeight * 0.6;

    /// <summary>The two groups beside each other, or on both sides of a fold, where they are always halves. A coloured one goes to the edge of a wide screen.</summary>
    private Element Panes(Element subject, Element action, double subjectShare, double maxWidth) => NativeDeviceIdiom.IsPhone || host.HingePartlyOpen()
        ? new ArrangementView(ids.Screen + ".halves")
        {
            Style = "split",
            Children = [subject.SplitArrangementLayoutRatio(host.HingePartlyOpen() ? 0.5 : subjectShare), action],
        }.Background(AppColors.Page.ToColor())
        : new HStack(ids.Screen + ".columns")
        {
            Alignment = VerticalAlignment.Top,
            Spacing = 0,
            Children = [subject, action],
        }.Frame(maxWidth: maxWidth).Frame(maxWidth: double.PositiveInfinity, maxHeight: double.PositiveInfinity)
            .Background(AppColors.Page.ToColor());

    /// <summary>Something is being fetched or written, and there is nothing else to look at: in the middle of the screen.</summary>
    internal Element Loading(string id, string message, AppStyle style) => new Scroll(ids.Subject)
    {
        TitleDisplayMode = "inline",
        TabBarHidden = true,
        Title = string.Empty,
        Padding = 0,
        BackgroundLight = AppColors.Page.Light,
        BackgroundDark = AppColors.Page.Dark,
        Children =
        [
            new VStack(ids.Subject + ".loading")
            {
                Spacing = 12,
                Children = [new Progress(id) { Title = string.Empty, AccessibilityText = message }, style.Sized(id + ".text", message, LabelSize * style.TextScale, color: AppColors.Secondary)],
            }.Padding(new EdgeInsets(16, PaneInset, 16, PaneInset)).Frame(maxWidth: double.PositiveInfinity, minHeight: Height(ids.Subject)),
        ],
    }.OnGeometryChange(size => Measured(ids.Subject, size.Width, size.Height));

    /// <summary>One scrolling group from the top, as for a message, with its buttons over the bottom.</summary>
    internal Element Plain(IEnumerable<Element> items, Element[] buttons)
    {
        Element pane = new Scroll(ids.Subject)
        {
            TitleDisplayMode = "inline",
            TabBarHidden = true,
            Title = string.Empty,
            Padding = 0,
            ScrollDismissesKeyboard = "interactively",
            BackgroundLight = AppColors.Page.Light,
            BackgroundDark = AppColors.Page.Dark,
            Children = [Column(ids.Subject + ".content", [.. items], OneColumnMaxWidth, 8, LayoutMetrics.PageGap)],
        };
        return buttons.Length == 0 ? pane
            : pane.SafeAreaInset(VerticalEdge.Bottom, 0, [Column(ids.Subject + ".buttons", buttons, OneColumnMaxWidth, 8, LayoutMetrics.ItemGap, AppColors.Page)]);
    }

    /// <summary>
    /// A pane with something at its top, in its middle and at its bottom, spread over the room it has
    /// above the keyboard. With more than fits, as at a large text size, it scrolls. The field stays the
    /// same element whatever is around it, so it keeps the keyboard.
    /// </summary>
    private Element Spread(string key, List<Element> top, List<Element> middle, List<Element> bottom, Element[] buttons, AppStyle style, double maxWidth = 0,
        ColorPair? fill = null)
    {
        // Beside the answer, what is asked begins at one height however long the title over it is.
        var held = Steady && fill is null && key == ids.Subject && TwoPanes(style);
        Element pane = new Scroll(key)
        {
            ScrollTarget = Question == 0 ? string.Empty : Reveals ?? key + ".spread",
            ScrollAnchor = Reveals is null ? "top" : "bottom",
            ScrollRequest = Question,
            TitleDisplayMode = "inline",
            TabBarHidden = true,
            Title = string.Empty,
            Padding = 0,
            ScrollDismissesKeyboard = "interactively",
            BackgroundLight = (fill ?? AppColors.Page).Light,
            BackgroundDark = (fill ?? AppColors.Page).Dark,
            Children =
            [
                new VStack(key + ".spread")
                {
                    Spacing = 0,
                    Alignment = HorizontalAlignment.Leading,
                    Children =
                    [
                        held ? Group(".top", top).Frame(maxWidth: double.PositiveInfinity, minHeight: Height(key) * SteadyTitleShare, alignment: Alignment.TopLeading) : Group(".top", top),
                        held ? new VStack(key + ".gap") { Children = [] }.Frame(height: 8) : new Spacer(key + ".above") { MinLength = 8 },
                        Group(".middle", middle), new Spacer(key + ".below") { MinLength = 8 },
                        Group(".bottom", bottom),
                    ],
                }.Padding(new EdgeInsets(8, PaneInset, 8, PaneInset))
                    .Frame(maxWidth: maxWidth > 0 ? maxWidth : double.PositiveInfinity, minHeight: Height(key))
                    .Frame(maxWidth: double.PositiveInfinity),
            ],
        }.OnGeometryChange(size => Measured(key, size.Width, size.Height));
        return buttons.Length == 0 ? pane
            : pane.SafeAreaInset(VerticalEdge.Bottom, 0, [Column(key + ".buttons", buttons, maxWidth, 8, LayoutMetrics.ItemGap, fill ?? AppColors.Page)]);

        Element Group(string name, List<Element> items) => new VStack(key + name)
        {
            Spacing = LayoutMetrics.ItemGap,
            Alignment = HorizontalAlignment.Leading,
            Children = [.. items],
        }.Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading);
    }

    // Buttons stay over the bottom, above the keyboard when it is up.
    private static Surface Column(string key, Element[] items, double maxWidth, double vertical, double spacing, ColorPair? fill = null) => new(key)
    {
        Spacing = spacing,
        FlexibleWidth = true,
        MaxWidth = maxWidth,
        FrameAlignment = maxWidth > 0 ? "center" : "leading",
        PaddingTop = vertical,
        PaddingBottom = vertical,
        PaddingLeading = PaneInset,
        PaddingTrailing = PaneInset,
        FillLight = fill?.Light ?? string.Empty,
        FillDark = fill?.Dark ?? string.Empty,
        Children = items,
    };

    /// <summary>What went well or wrong, over whatever is on screen: "{id}.{index}".</summary>
    internal static List<Element> Notices(string id, ImmutableArray<NativeMessage> notices, AppStyle style) =>
        [.. (notices.IsDefault ? [] : notices).Select((notice, index) => style.InlineMessage($"{id}.{index}", notice.Format(AppController.Text), notice.Kind, AppController.Text, compact: true))];

    /// <summary>A caption, a meaning or a count.</summary>
    internal static Element Small(string id, string value, AppStyle style, ColorPair? color = null) =>
        style.Sized(id, value, LabelSize * style.TextScale, color: color ?? AppColors.Secondary).FixedSize(false, true);

    /// <summary>Over a list: a band with its name, so it is not read as one of the words or meanings under it.</summary>
    internal static Element Group(string id, string title, AppStyle style) =>
        style.Sized(id, title, LabelSize * style.TextScale, 700).FixedSize(false, true).Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading)
            .Padding(new EdgeInsets(6, 12, 6, 12)).Background(Shape.RoundedRectangle(6).Fill(AppColors.Elevated.ToColor()))
            .Padding(new EdgeInsets(4, 0, 2, 0));

    /// <summary>Where a line of text will stand; it grows lighter and darker with <paramref name="lit"/>, and stays still without motion.</summary>
    /// <param name="share">Of the width there is.</param>
    internal static Element Coming(string id, double share, double height, double width, bool lit) =>
        new VStack(id) { Children = [] }.Frame(width: width * share, height: height)
            .Background(Shape.RoundedRectangle(6).Fill(AppColors.Border.ToColor())).Opacity(lit ? 0.9 : 0.35)
            .Animation(Microsoft.SwiftUI.Elements.Animation.EaseInOut(0.9), lit);

    /// <summary>Something that can be done but is not the point of the screen: text alone.</summary>
    internal static Element Quiet(string id, string title, Action action, bool enabled, AppStyle style) => new ActionButton(id)
    {
        Style = "plain",
        IsEnabled = enabled,
        DisabledOpacity = 0.45,
        AccessibilityText = title,
        Action = action,
        Children = [style.Sized(id + ".title", title, LabelSize * style.TextScale, 600, AppColors.PrimaryText).Frame(minHeight: LayoutMetrics.MinimumTouchHeight).ContentShape(Shape.Rectangle)],
    };

    /// <summary>Two buttons side by side, or one above the other when the text is too large for that.</summary>
    /// <param name="name">Tells two pairs on one screen apart.</param>
    internal Element Pair(AppStyle style, Element first, Element second, string name = ".pair") => new Surface(ids.Action + name)
    {
        Axis = style.TextScale > NativeAdaptiveLayout.ActivitySideBySideMaxTextScale ? "vertical" : "horizontal",
        Spacing = LayoutMetrics.ItemGap,
        FlexibleWidth = true,
        Children = [first, second],
    };
}
