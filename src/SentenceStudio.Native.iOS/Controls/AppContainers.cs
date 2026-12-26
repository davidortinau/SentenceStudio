using CoreFoundation;
using CoreGraphics;
using Microsoft.SwiftUI.Elements;

namespace SentenceStudio.Native.iOS.Controls;

/// <summary>
/// The released app's containers written with 1:1 SwiftUI views and modifiers, so the app does not
/// need container kinds that SwiftUI does not have. Each one keeps the init props of the runtime
/// element it replaces and converts to an Element.
/// </summary>
internal abstract class AppContainer(string key)
{
    internal string Key { get; } = key;

    internal abstract Element Build();

    public static implicit operator Element(AppContainer container) => container.Build();
}

/// <summary>
/// A circle of the diameter, filled and stroked inside its edge, with its children centred on it:
/// SwiftUI ZStack(children).frame(d, d).background(Circle().fill).overlay(Circle().strokeBorder).
/// </summary>
internal sealed class AppCircle(string key) : AppContainer(key)
{
    public double Diameter { get; init; } = 20;
    public string FillLight { get; init; } = string.Empty;
    public string FillDark { get; init; } = string.Empty;
    public string BorderLight { get; init; } = string.Empty;
    public string BorderDark { get; init; } = string.Empty;
    public double BorderWidth { get; init; }
    public string AccessibilityText { get; init; } = string.Empty;
    public bool AccessibilityHidden { get; init; }
    public Element[] Children { get; init; } = [];

    internal override Element Build()
    {
        Element e = new VStack(Key)
        {
            Alignment = HorizontalAlignment.Center,
            Spacing = 0,
            AccessibilityText = AccessibilityText,
            AccessibilityHidden = AccessibilityHidden,
            Children = Children,
        };
        e = e.Frame(width: Diameter, height: Diameter)
            .Background(Shape.Circle.Fill(AppPalette.Resolve(FillLight, FillDark) ?? Color.Clear));
        if (BorderWidth > 0 && AppPalette.Resolve(BorderLight, BorderDark) is { } border)
            e = e.Overlay(Shape.Circle.StrokeBorder(border, lineWidth: BorderWidth));
        if (Children.Length > 0)
            return e.AccessibilityElement(AccessibilityChildBehavior.Contain).AccessibilityIdentifier(Key);
        // An empty .contain container is dropped by SwiftUI, so a childless circle is one element.
        if (AccessibilityHidden)
            return e.AccessibilityIdentifier(Key);
        e = e.AccessibilityElement(AccessibilityChildBehavior.Ignore);
        if (AccessibilityText.Length > 0)
            e = e.AccessibilityLabel(AccessibilityText);
        return e.AccessibilityIdentifier(Key);
    }
}

/// <summary>
/// The children in a row (top aligned) when their ideal widths fit the offered width, else in a
/// column (leading aligned): SwiftUI ViewThatFits(in: .horizontal) { HStack; VStack }.
/// </summary>
internal sealed class AppFitStack(string key) : AppContainer(key)
{
    public double Spacing { get; init; } = 8;
    public Element[] Children { get; init; } = [];

    internal override Element Build() =>
        new CustomLayout(Key) { Layout = new AppFitLayout(Spacing), Children = Children }
            .AccessibilityElement(AccessibilityChildBehavior.Contain).AccessibilityIdentifier(Key);
}

internal sealed record AppFitLayout(double Spacing) : Layout
{
    private static CGSize[] Ideal(LayoutSubviews subviews)
    {
        var sizes = new CGSize[subviews.Count];
        for (var index = 0; index < sizes.Length; index++)
            sizes[index] = subviews[index].SizeThatFits(new ProposedViewSize(null, null));
        return sizes;
    }

    private double RowWidth(CGSize[] sizes) =>
        sizes.Sum(size => (double)size.Width) + Spacing * Math.Max(sizes.Length - 1, 0);

    private bool FitsRow(ProposedViewSize proposal, CGSize[] sizes) =>
        proposal.Width is not { } width || RowWidth(sizes) <= width;

    private CGSize[] Column(double? width, LayoutSubviews subviews)
    {
        var sizes = new CGSize[subviews.Count];
        for (var index = 0; index < sizes.Length; index++)
            sizes[index] = subviews[index].SizeThatFits(new ProposedViewSize(width, null));
        return sizes;
    }

    public override CGSize SizeThatFits(ProposedViewSize proposal, LayoutSubviews subviews)
    {
        var ideal = Ideal(subviews);
        if (FitsRow(proposal, ideal))
            return new CGSize(RowWidth(ideal), ideal.Length == 0 ? 0 : ideal.Max(size => (double)size.Height));
        var column = Column(proposal.Width, subviews);
        return new CGSize(column.Max(size => (double)size.Width),
            column.Sum(size => (double)size.Height) + Spacing * Math.Max(column.Length - 1, 0));
    }

    public override void PlaceSubviews(CGRect bounds, ProposedViewSize proposal, LayoutSubviews subviews)
    {
        var ideal = Ideal(subviews);
        if (FitsRow(new ProposedViewSize((double)bounds.Width, null), ideal))
        {
            var x = (double)bounds.X;
            for (var index = 0; index < ideal.Length; index++)
            {
                subviews[index].Place(new CGPoint(x, bounds.Y), UnitPoint.TopLeading,
                    new ProposedViewSize(ideal[index].Width, ideal[index].Height));
                x += (double)ideal[index].Width + Spacing;
            }
            return;
        }
        var column = Column((double)bounds.Width, subviews);
        var y = (double)bounds.Y;
        for (var index = 0; index < column.Length; index++)
        {
            subviews[index].Place(new CGPoint(bounds.X, y), UnitPoint.TopLeading,
                new ProposedViewSize(column[index].Width, column[index].Height));
            y += (double)column[index].Height + Spacing;
        }
    }
}

/// <summary>
/// The first child (the page) with the other children pinned under it, full width on the bar colour,
/// which extends into the bottom safe area. The released app pinned them with safeAreaInset(edge:
/// .bottom); a VStack gives the same frames at rest.
/// </summary>
internal sealed class AppBottomInset(string key) : AppContainer(key)
{
    public double Spacing { get; init; }
    public string BackgroundLight { get; init; } = string.Empty;
    public string BackgroundDark { get; init; } = string.Empty;
    public string Identifier { get; init; } = string.Empty;
    public Element[] Children { get; init; } = [];

    internal override Element Build()
    {
        Element bar = new VStack(Key + ".bar") { Spacing = 0, Children = Children.Length > 1 ? Children[1..] : [] };
        bar = bar.Frame(maxWidth: double.PositiveInfinity)
            .Background(AppPalette.Resolve(BackgroundLight, BackgroundDark) ?? Color.Clear)
            .AccessibilityElement(AccessibilityChildBehavior.Contain).AccessibilityIdentifier(Key);
        Element content = Children.Length > 0 ? Children[0] : new Spacer(Key + ".empty");
        Element stack = new VStack(Key + ".stack") { Spacing = Spacing, Children = [content, bar] };
        return Identifier.Length > 0
            ? stack.AccessibilityElement(AccessibilityChildBehavior.Contain).AccessibilityIdentifier(Identifier)
            : stack;
    }
}

/// <summary>
/// The released app's message toast: a banner over the page that does not move it. iOS puts it over
/// the top, as the released Views.Overlay(..., .top) (001c7f55 ApplicationScene.cs:327); macOS puts
/// it at the bottom trailing corner, as the released fixed .toast-container-ss (app.css:941-946).
/// The banner closes after Duration ("timeout"), on its close
/// button ("tap") or, when MessageTappable, on a tap on the message ("tapped", source OpenNoticesFromToast).
/// </summary>
internal sealed class AppToast(string key) : AppContainer(key)
{
    // The toast id each toast key has a timer for, so a render does not start a second timer.
    private static readonly Dictionary<string, long> Timers = [];

    public long ToastId { get; init; }
    public bool MessageTappable { get; init; }
    public string Message { get; init; } = string.Empty;
    public string Symbol { get; init; } = string.Empty;
    public bool IsPresented { get; init; }
    public double Duration { get; init; } = 3;
    public string BackgroundLight { get; init; } = string.Empty;
    public string BackgroundDark { get; init; } = string.Empty;
    public string ForegroundLight { get; init; } = string.Empty;
    public string ForegroundDark { get; init; } = string.Empty;
    // The released web toast's 4 px kind bar at the leading edge (ToastContainer.razor:44-50,
    // Bootstrap border-start border-4). Empty draws no bar, as the released iOS toast
    // (SourceUiMessages.cs:122-147).
    public string AccentLight { get; init; } = string.Empty;
    public string AccentDark { get; init; } = string.Empty;
    public const double AccentWidth = 4;
    public string KindLabel { get; init; } = string.Empty;
    public string CloseLabel { get; init; } = string.Empty;
    public string CloseIdentifier { get; init; } = string.Empty;
    public string Identifier { get; init; } = string.Empty;
    public double CornerRadius { get; init; }
    public double HorizontalPadding { get; init; }
    // Bottom or BottomTrailing puts the banner at that corner with the bottom padding; others put it at the top.
    public Alignment Placement { get; init; } = Alignment.Top;
    // The banner's maximum width; 0 is the full width less the padding.
    public double MaxBannerWidth { get; init; }
    // Extra space under a bottom-placed banner, added to its own 8 pt bottom padding.
    public double BottomInset { get; init; }
    public Action<string>? Dismissed { get; init; }
    public Element[] Children { get; init; } = [];

    internal override Element Build()
    {
        var spoken = KindLabel.Length == 0 ? Message : KindLabel + ": " + Message;
        if (IsPresented)
            Schedule();
        var slot = new VStack(Key + ".slot")
        {
            Spacing = 0,
            Announcement = IsPresented ? spoken : string.Empty,
            AnnouncementRequest = IsPresented ? ToastId : 0,
            Children = IsPresented ? [Banner(spoken)] : [],
        };
        Element page = Children.Length == 1 ? Children[0] : new VStack(Key + ".page") { Spacing = 0, Children = Children };
        Element banner = slot;
        if (Placement != Alignment.Top)
            banner = slot.Padding(new EdgeInsets(0, 0, BottomInset, 0))
                .Frame(maxWidth: double.PositiveInfinity, maxHeight: double.PositiveInfinity, alignment: Placement);
        return new CustomLayout(Key) { Layout = AppOverlayLayout.Instance, Children = [page, banner] };
    }

    private void Schedule()
    {
        if (Duration <= 0 || (Timers.TryGetValue(Key, out var scheduled) && scheduled == ToastId))
            return;
        Timers[Key] = ToastId;
        var id = ToastId;
        var key = Key;
        var dismissed = Dismissed;
        DispatchQueue.MainQueue.DispatchAfter(new DispatchTime(DispatchTime.Now, TimeSpan.FromSeconds(Duration)), () =>
        {
            if (!Timers.TryGetValue(key, out var current) || current != id)
                return;
            Timers.Remove(key);
            dismissed?.Invoke("timeout");
        });
    }

    private Element Banner(string spoken)
    {
        var ink = AppPalette.Resolve(ForegroundLight, ForegroundDark) ?? Color.White;
        var fill = AppPalette.Resolve(BackgroundLight, BackgroundDark) ?? Color.Black;
        var shape = CornerRadius < 0 ? Shape.Capsule : Shape.RoundedRectangle(CornerRadius);
        var dismissed = Dismissed;
        var messageParts = new List<Element>();
        if (Symbol.Length > 0)
            messageParts.Add(new Symbol(Key + ".symbol")
            {
                Name = Symbol,
                AccessibilityText = KindLabel,
                AccessibilityHidden = KindLabel.Length == 0,
            });
        messageParts.Add(new Text(Key + ".message") { Value = Message }
            .MultilineTextAlignment(TextAlignment.Leading)
            .Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading));
        Element message = new HStack(Key + ".content") { Spacing = 8, Children = [.. messageParts] };
        message = message.AccessibilityElement(AccessibilityChildBehavior.Combine);
        if (MessageTappable)
            message = message.ContentShape(Shape.Rectangle).OnTapGesture(() => Close(dismissed, "tapped"));
        Element close = new Button(CloseIdentifier.Length > 0 ? CloseIdentifier : Key + ".dismiss")
        {
            AccessibilityText = CloseLabel,
            Action = () => Close(dismissed, "tap"),
            // The released close is the bridge Image("xmark") with .imageScale(.large) in a label with
            // .contentShape(Rectangle()) (SwiftUINode.swift:2368): a 22.3x21 pt Close (review-be736ea5 L2).
            Children = [((Element)new AppSymbol(Key + ".close.symbol") { Name = "xmark", ImageScale = "large" })
                .ContentShape(Shape.Rectangle)],
        };
        close = close.ButtonStyle(PrimitiveButtonStyle.Plain)
            .AccessibilityIdentifier(CloseIdentifier.Length > 0 ? CloseIdentifier : Key + ".dismiss");
        Element banner = new HStack(Key + ".banner") { Spacing = 8, Children = [message, close] };
        banner = banner.ForegroundStyle(ink).Padding(new EdgeInsets(12, 16, 12, 16));
        if (AppPalette.Resolve(AccentLight, AccentDark) is { } accent)
        {
            // The bar takes the content's height; the fixed vertical size keeps the row at that height.
            Element bar = new VStack(Key + ".accent") { Spacing = 0, Children = [] }
                .Frame(width: AccentWidth)
                .Frame(maxHeight: double.PositiveInfinity)
                .Background(Shape.Rectangle.Fill(accent));
            banner = new HStack(Key + ".accented") { Spacing = 0, Children = [bar, banner] }
                .FixedSize(horizontal: false, vertical: true)
                .Background(shape.Fill(fill))
                .ClipShape(shape);
        }
        banner = banner.Background(shape.Fill(fill).Shadow(12, Color.Black.Opacity(0.18), 0, 4));
        if (MaxBannerWidth > 0)
            banner = banner.Frame(maxWidth: MaxBannerWidth);
        return banner
            .Padding(new EdgeInsets(8, HorizontalPadding, 8, HorizontalPadding))
            .AccessibilityElement(AccessibilityChildBehavior.Contain)
            .AccessibilityLabel(spoken)
            .AccessibilityIdentifier(Identifier.Length > 0 ? Identifier : Key + ".toast");
    }

    private void Close(Action<string>? dismissed, string reason)
    {
        if (Timers.TryGetValue(Key, out var current) && current == ToastId)
            Timers.Remove(Key);
        dismissed?.Invoke(reason);
    }
}

/// <summary>
/// The app under a scrim with a spinner, the status and an optional Cancel while IsPresented. The
/// released app drew the scrim in a ZStack; a layout that gives every child the full bounds is the
/// same, and the scrim takes the taps so the content under it gets none.
/// </summary>
internal sealed class AppBlockingOverlay(string key) : AppContainer(key)
{
    public bool IsPresented { get; init; }
    public string Status { get; init; } = string.Empty;
    public string CancelTitle { get; init; } = string.Empty;
    public string CancelIdentifier { get; init; } = string.Empty;
    public double ScrimOpacity { get; init; } = 0.6;
    public Action<string>? Cancelled { get; init; }
    public Element[] Children { get; init; } = [];

    internal override Element Build()
    {
        var content = new Group(Key + ".content") { AccessibilityHidden = IsPresented, Children = Children };
        Element[] children = IsPresented ? [content, Card()] : [content];
        return new CustomLayout(Key + ".layers") { Layout = AppOverlayLayout.Instance, Children = children };
    }

    private Element Card()
    {
        var items = new List<Element>
        {
            new Progress(Key + ".spinner") { TintLight = "#FFFFFF", TintDark = "#FFFFFF" }
                .AccessibilityLabel(Status)
                .AccessibilityIdentifier(Key + ".spinner"),
        };
        if (Status.Length > 0)
            items.Add(new Text(Key + ".status") { Value = Status }
                .ForegroundStyle(Color.White)
                .MultilineTextAlignment(TextAlignment.Center)
                .AccessibilityIdentifier(Key + ".status"));
        if (CancelTitle.Length > 0)
        {
            var cancelled = Cancelled;
            var id = CancelIdentifier.Length > 0 ? CancelIdentifier : Key + ".cancel";
            items.Add(new Button(id) { Title = CancelTitle, Action = () => cancelled?.Invoke("cancel") }
                .ButtonStyle(PrimitiveButtonStyle.Bordered)
                .Tint(Color.White)
                .AccessibilityIdentifier(id));
        }
        Element card = new VStack(Key) { Alignment = HorizontalAlignment.Center, Spacing = 12, Children = [.. items] };
        card = card.Padding(new EdgeInsets(24, 24, 24, 24))
            .AccessibilityElement(AccessibilityChildBehavior.Contain)
            .AccessibilityIdentifier(Key);
        Element scrim = new VStack(Key + ".scrim") { Spacing = 0, Children = [card] };
        return scrim.Frame(maxWidth: double.PositiveInfinity, maxHeight: double.PositiveInfinity)
            .Background(Color.Black.Opacity(Math.Clamp(ScrimOpacity, 0, 1)))
            .ContentShape(Shape.Rectangle)
            .OnTapGesture(() => { });
    }
}

/// <summary>Every child at the full bounds, later children over earlier ones (a SwiftUI ZStack that fills).</summary>
internal sealed record AppOverlayLayout : Layout
{
    internal static readonly AppOverlayLayout Instance = new();

    public override CGSize SizeThatFits(ProposedViewSize proposal, LayoutSubviews subviews)
    {
        if (proposal.Width is { } width && proposal.Height is { } height)
            return new CGSize(width, height);
        return subviews.Count == 0 ? CGSize.Empty : subviews[0].SizeThatFits(proposal);
    }

    public override void PlaceSubviews(CGRect bounds, ProposedViewSize proposal, LayoutSubviews subviews)
    {
        for (var index = 0; index < subviews.Count; index++)
            subviews[index].Place(new CGPoint(bounds.X, bounds.Y), UnitPoint.TopLeading,
                new ProposedViewSize(bounds.Width, bounds.Height));
    }
}

/// <summary>
/// The last child at its own size, earlier children placed at its leading edge, vertically
/// centred, under it: a placeholder drawn under an input that has none.
/// </summary>
internal sealed record AppUnderLayout : Layout
{
    internal static readonly AppUnderLayout Instance = new();

    public override CGSize SizeThatFits(ProposedViewSize proposal, LayoutSubviews subviews) =>
        subviews.Count == 0 ? CGSize.Empty : subviews[subviews.Count - 1].SizeThatFits(proposal);

    public override void PlaceSubviews(CGRect bounds, ProposedViewSize proposal, LayoutSubviews subviews)
    {
        var size = new ProposedViewSize(bounds.Width, bounds.Height);
        for (var index = 0; index < subviews.Count; index++)
            subviews[index].Place(new CGPoint(bounds.X, bounds.Y + bounds.Height / 2), UnitPoint.Leading, size);
    }
}

/// <summary>
/// The shadowing waveform: one rounded bar per height, played bars in the played colour, and a tap
/// on a bar seeks to its middle. The released app took the tap location and offered an adjustable
/// action; Microsoft.SwiftUI has neither, so a bar is the seek target and VoiceOver reads label and value.
/// </summary>
internal sealed class AppWaveform(string key) : AppContainer(key)
{
    public double[] Bars { get; init; } = [];
    public double Position { get; init; }
    /// <summary>Where played bars start: Shadowing's A while a section is set, else 0.</summary>
    public double PlayedFrom { get; init; }
    /// <summary>The section's A and B as fractions; null draws no section.</summary>
    public double? SectionStart { get; init; }
    public double? SectionEnd { get; init; }
    public string PlayedLight { get; init; } = string.Empty;
    public string PlayedDark { get; init; } = string.Empty;
    public string UnplayedLight { get; init; } = string.Empty;
    public string UnplayedDark { get; init; } = string.Empty;
    /// <summary>The opacity of bars outside the section.</summary>
    public double OutsideOpacity { get; init; } = 0.35;
    public double Height { get; init; } = 60;
    public double Spacing { get; init; } = 2;
    public double BarRadius { get; init; } = 1;
    public double MinimumBar { get; init; } = 0.04;
    public string Label { get; init; } = string.Empty;
    public string ValueText { get; init; } = string.Empty;
    public Action<double>? Seeked { get; init; }
    /// <summary>The drawn width of the bars, reported when it changes, so drags can become fractions.</summary>
    public Action<double>? WidthChanged { get; init; }
    public AppWaveformMarker? Start { get; init; }
    public AppWaveformMarker? End { get; init; }

    internal override Element Build()
    {
        var played = AppPalette.Resolve(PlayedLight, PlayedDark) ?? Color.AccentColor;
        var unplayed = AppPalette.Resolve(UnplayedLight, UnplayedDark) ?? Color.Secondary;
        var count = Bars.Length;
        var seeked = Seeked;
        var bars = new Element[count];
        for (var index = 0; index < count; index++)
        {
            var fraction = (index + 0.5) / count;
            var color = SentenceStudio.Shared.Services.ShadowingSectionRules.IsBarPlayed(
                index, count, PlayedFrom, Position) ? played : unplayed;
            var inside = SectionStart is not { } a || SectionEnd is not { } b
                || SentenceStudio.Shared.Services.ShadowingSectionRules.IsBarInSection(index, count, a, b);
            Element bar = new VStack($"{Key}.bar.{index}") { Spacing = 0 };
            bar = bar
                .Frame(maxWidth: double.PositiveInfinity, minHeight: Math.Max(MinimumBar, Bars[index]) * Height,
                    maxHeight: Math.Max(MinimumBar, Bars[index]) * Height)
                .Background(Shape.RoundedRectangle(BarRadius).Fill(color));
            if (!inside)
                bar = bar.Opacity(OutsideOpacity);
            bars[index] = bar
                .Frame(maxWidth: double.PositiveInfinity, maxHeight: double.PositiveInfinity)
                .ContentShape(Shape.Rectangle)
                .OnTapGesture(() => seeked?.Invoke(fraction));
        }
        var value = ValueText.Length > 0 ? ValueText : $"{Math.Round(Position * 100)} percent";
        Element row = new HStack(Key + ".bars") { Alignment = VerticalAlignment.Center, Spacing = Spacing, Children = bars };
        row = row.Frame(maxWidth: double.PositiveInfinity, minHeight: Height, maxHeight: Height)
            .AccessibilityElement(AccessibilityChildBehavior.Ignore)
            .AccessibilityLabel(Label.Length > 0 ? Label + ", " + value : value)
            .AccessibilityIdentifier(Key);
        if (WidthChanged is { } widthChanged)
            row = row.OnGeometryChange(size => widthChanged((double)size.Width));
        if (SectionStart is not { } start || SectionEnd is not { } end || Start is null || End is null)
            return row;
        return new CustomLayout(Key + ".section")
        {
            Layout = new AppWaveformLayout(start, end),
            Children = [row, Marker(Start, played), Marker(End, played)],
        }.AccessibilityElement(AccessibilityChildBehavior.Contain);
    }

    private const double MarkerHitWidth = 44;

    // A marker: its letter over a line through the bars, in a 44-point-wide hit area that drags and
    // that a screen reader adjusts.
    private Element Marker(AppWaveformMarker marker, Color color)
    {
        Element letter = new Text(marker.Key + ".letter") { Value = marker.Letter, AccessibilityHidden = true }
            .Font(Font.Caption2)
            .ForegroundStyle(color);
        Element line = new VStack(marker.Key + ".line") { Spacing = 0 };
        line = line.Frame(minWidth: 2, maxWidth: 2, maxHeight: double.PositiveInfinity)
            .Background(Shape.Rectangle.Fill(color));
        Element body = new VStack(marker.Key + ".body") { Spacing = 0, Children = [letter, line] };
        return body
            .Frame(width: MarkerHitWidth, height: Height)
            .ContentShape(Shape.Rectangle)
            .Gesture(onChanged: moved => marker.Dragged?.Invoke((double)moved.Width),
                onEnded: _ => marker.DragEnded?.Invoke(), minimumDistance: 1,
                // The marker moves with the drag; measured in its own frame the translation would shrink.
                coordinateSpace: CoordinateSpace.Global)
            .AccessibilityElement(AccessibilityChildBehavior.Ignore)
            .AccessibilityLabel(marker.Label)
            .AccessibilityValue(marker.Value)
            .AccessibilityAdjustableAction(direction =>
                marker.Adjusted?.Invoke(direction == AccessibilityAdjustmentDirection.Increment))
            .AccessibilityIdentifier(marker.Key);
    }
}

/// <summary>One of Shadowing's section markers on <see cref="AppWaveform"/>.</summary>
internal sealed record AppWaveformMarker(string Key, string Letter, string Label, string Value)
{
    /// <summary>The drag's horizontal translation in points from where it started.</summary>
    public Action<double>? Dragged { get; init; }
    public Action? DragEnded { get; init; }
    /// <summary>A screen-reader step: true moves it later, false earlier.</summary>
    public Action<bool>? Adjusted { get; init; }
}

/// <summary>The bars fill the frame; the A and B markers are centred on their fractions of its width.</summary>
internal sealed record AppWaveformLayout(double Start, double End) : Layout
{
    public override CGSize SizeThatFits(ProposedViewSize proposal, LayoutSubviews subviews)
    {
        var bars = subviews[0].SizeThatFits(proposal);
        return new CGSize(proposal.Width ?? (double)bars.Width, bars.Height);
    }

    public override void PlaceSubviews(CGRect bounds, ProposedViewSize proposal, LayoutSubviews subviews)
    {
        var size = new ProposedViewSize((double)bounds.Width, (double)bounds.Height);
        subviews[0].Place(new CGPoint(bounds.X, bounds.Y), UnitPoint.TopLeading, size);
        PlaceMarker(subviews[1], bounds, Start);
        PlaceMarker(subviews[2], bounds, End);
    }

    private static void PlaceMarker(LayoutSubview marker, CGRect bounds, double fraction) =>
        marker.Place(new CGPoint((double)bounds.X + Math.Clamp(fraction, 0, 1) * (double)bounds.Width, bounds.Y),
            UnitPoint.Top, ProposedViewSize.Unspecified);
}
