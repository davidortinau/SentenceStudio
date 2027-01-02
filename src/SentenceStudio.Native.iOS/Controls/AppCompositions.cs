using SentenceStudio.Native.iOS.Styling;
using Microsoft.SwiftUI.Elements;

namespace SentenceStudio.Native.iOS.Controls;

/// <summary>
/// The app's palette: each colour role as a light and dark hex pair from the current
/// ThemeAppearance, so a theme, mode or text size change restyles every caller.
/// </summary>
internal static class AppColors
{
    internal static ColorPair Text { get; private set; }
    internal static ColorPair Secondary { get; private set; }
    internal static ColorPair Tertiary { get; private set; }
    internal static ColorPair Page { get; private set; }
    internal static ColorPair Card { get; private set; }
    internal static ColorPair Elevated { get; private set; }
    internal static ColorPair Track { get; private set; }
    internal static ColorPair Border { get; private set; }
    internal static ColorPair Primary { get; private set; }
    internal static ColorPair PrimaryText { get; private set; }
    /// <summary>A switch's on-track: the fill primary in light mode, the readable primary in dark, where Sketchy's and Flatly's fill primary is nearly the card colour.</summary>
    internal static ColorPair SwitchTrack { get; private set; }
    internal static ColorPair Accent { get; private set; }
    internal static ColorPair Tile { get; private set; }
    internal static ColorPair OnPrimary { get; private set; }
    internal static ColorPair Success { get; private set; }
    internal static ColorPair Danger { get; private set; }
    /// <summary>A wrong answer.</summary>
    internal static ColorPair Wrong { get; private set; }
    internal static ColorPair ProminentDangerText { get; private set; }
    internal static ColorPair Warning { get; private set; }
    internal static ColorPair OnWarning { get; private set; }
    internal static ColorPair DangerFill { get; private set; }
    internal static ColorPair ButtonBorder { get; private set; }

    internal static bool Set(ThemeAppearance appearance)
    {
        Text = appearance.Text;
        Secondary = appearance.SecondaryText;
        Tertiary = appearance.TertiaryText;
        Page = appearance.BodyBackground;
        Card = appearance.CardSurface;
        Elevated = appearance.ElevatedSurface;
        Tile = appearance.TileSurface;
        Track = appearance.ProgressTrack;
        Border = appearance.Border;
        Primary = appearance.Primary;
        PrimaryText = appearance.PrimaryText;
        SwitchTrack = new(appearance.Primary.Light, appearance.PrimaryText.Dark);
        Accent = appearance.Accent;
        OnPrimary = appearance.OnPrimary;
        Success = appearance.Success;
        Danger = appearance.Danger;
        Wrong = appearance.Wrong;
        ProminentDangerText = appearance.ProminentDangerText;
        Warning = appearance.Warning;
        OnWarning = appearance.OnWarning;
        DangerFill = appearance.DangerButtonFill;
        ButtonBorder = appearance.BootstrapButtonBorder;
        return true;
    }
}

/// <summary>Hex colour pairs as SwiftUI Colors; the chain takes Colors, as a Swift app owns its Color values.</summary>
internal static class AppPalette
{
    /// <summary>The pair as a SwiftUI Color that follows the colour scheme.</summary>
    internal static Color ToColor(this ColorPair pair) => Resolve(pair.Light, pair.Dark)!.Value;

    /// <summary>A hex value for each scheme. An empty dark value uses the light one; both empty is null.</summary>
    internal static Color? Resolve(string light, string dark, double brightness = 0)
    {
        if (string.IsNullOrEmpty(light) && string.IsNullOrEmpty(dark))
            return null;
        if (string.IsNullOrEmpty(dark))
            dark = light;
        if (string.IsNullOrEmpty(light))
            light = dark;
        string? l = light, d = dark;
        if (brightness != 0)
        {
            l = Brighten(l!, brightness);
            d = Brighten(d!, brightness);
        }
        return l == d ? Color.FromHex(l!) : Color.Dynamic(Color.FromHex(l!), Color.FromHex(d!));
    }

    /// <summary>SwiftUI brightness on a color: the amount added to each sRGB channel, clamped; alpha kept.</summary>
    private static string Brighten(string hex, double amount)
    {
        var digits = hex.TrimStart('#');
        if (digits.Length is not (6 or 8))
            return hex;
        var shift = (int)Math.Round(amount * 255);
        var rgb = new System.Text.StringBuilder("#");
        for (var i = 0; i < 6; i += 2)
        {
            if (!int.TryParse(digits.AsSpan(i, 2), System.Globalization.NumberStyles.HexNumber, null, out var channel))
                return hex;
            rgb.Append(Math.Clamp(channel + shift, 0, 255).ToString("X2"));
        }
        return rgb.Append(digits[6..]).ToString();
    }

    internal static Alignment FrameAlignment(string value) => value switch
    {
        "center" => Alignment.Center,
        "trailing" => Alignment.Trailing,
        "topLeading" => Alignment.TopLeading,
        _ => Alignment.Leading,
    };
}

/// <summary>A swipe action button for <c>.SwipeActions(...)</c>: a SwiftUI Button with a label and a tint.</summary>
internal static class AppSwipe
{
    internal static Element Action(string key, string title, string symbol, string tintLight, string tintDark, Action action,
        string role = "", string accessibilityText = "")
    {
        Element button = new Button(key)
        {
            Title = title,
            SystemImage = symbol,
            Role = role,
            AccessibilityText = accessibilityText,
            Action = action,
        };
        return AppPalette.Resolve(tintLight, tintDark) is { } tint ? button.Tint(tint) : button;
    }
}

/// <summary>
/// The app's box: padding, size, rounded fill, border and shadow, written with the SwiftUI chain
/// in the order the released app's box used (padding, frame, background, overlay, frame).
/// </summary>
internal abstract class AppBox
{
    protected AppBox(string key) => Key = key;

    internal string Key { get; }

    public double PaddingTop { get; init; }
    public double PaddingLeading { get; init; }
    public double PaddingBottom { get; init; }
    public double PaddingTrailing { get; init; }
    public bool FlexibleWidth { get; init; }
    public bool FlexibleHeight { get; init; }
    public double MaxWidth { get; init; }
    public double MinWidth { get; init; }
    public double MinHeight { get; init; }
    public string FrameAlignment { get; init; } = "leading";
    public double CornerRadius { get; init; }

    /// <summary>Elliptical per-corner radii (released app Sketchy theme). Not expressible: the box uses CornerRadius.</summary>
    public string Corners { get; init; } = string.Empty;

    /// <summary>Per-corner radii (top leading, bottom leading, bottom trailing, top trailing): an UnevenRoundedRectangle.</summary>
    public (double TopLeading, double BottomLeading, double BottomTrailing, double TopTrailing)? CornerRadii { get; set; }
    public string FillLight { get; init; } = string.Empty;
    public string FillDark { get; init; } = string.Empty;
    public string BorderLight { get; init; } = string.Empty;
    public string BorderDark { get; init; } = string.Empty;
    public double BorderWidth { get; init; }
    public string ShadowColorLight { get; init; } = string.Empty;
    public string ShadowColorDark { get; init; } = string.Empty;
    public double ShadowRadius { get; init; }
    public double ShadowOpacity { get; init; }
    public double ShadowX { get; init; }
    public double ShadowY { get; init; }
    public double Opacity { get; init; } = 1;
    public string AccessibilityText { get; init; } = string.Empty;
    public bool AccessibilitySelected { get; init; }
    public double LayoutPriority { get; init; }
    public bool FixedWidth { get; init; }
    public bool RowBackgroundHidden { get; init; }
    public bool DoubleTapEnabled { get; init; }
    public string DoubleTapActionName { get; init; } = string.Empty;
    public Action<string>? DoubleTapped { get; init; }

    internal abstract Element Build();

    public static implicit operator Element(AppBox box) => box.Build();

    protected Element ApplyBox(Element content, Color? fill, Color? border, bool frameMinHeight = true)
    {
        var minHeight = frameMinHeight ? MinHeight : 0;
        var e = content;
        if (PaddingTop != 0 || PaddingLeading != 0 || PaddingBottom != 0 || PaddingTrailing != 0)
            e = e.Padding(new EdgeInsets(PaddingTop, PaddingLeading, PaddingBottom, PaddingTrailing));
        var alignment = AppPalette.FrameAlignment(FrameAlignment);
        // The released app caps a non-flexible box at MaxWidth without stretching it; frame(maxWidth:) is the nearest chain form.
        if (MaxWidth > 0 && !FlexibleWidth)
            e = e.Frame(maxWidth: MaxWidth, alignment: alignment);
        if (FlexibleWidth || MinWidth > 0 || minHeight > 0 || FlexibleHeight)
        {
            e = e.Frame(
                minWidth: MinWidth > 0 ? MinWidth : null,
                maxWidth: FlexibleWidth ? (MaxWidth > 0 ? MaxWidth : double.PositiveInfinity) : null,
                minHeight: minHeight > 0 ? minHeight : null,
                maxHeight: FlexibleHeight ? double.PositiveInfinity : null,
                alignment: alignment);
        }
        var shape = CornerRadii is { } r
            ? Shape.UnevenRoundedRectangle(r.TopLeading, r.BottomLeading, r.BottomTrailing, r.TopTrailing,
                RoundedCornerStyle.Circular)
            : CornerRadius > 0 ? Shape.RoundedRectangle(CornerRadius) : Shape.Rectangle;
        // The released box shadows its shape in the background, not the content, so a hard (zero radius)
        // shadow is an offset copy of the shape.
        var shadow = ShadowOpacity > 0 && (ShadowRadius > 0 || ShadowX != 0 || ShadowY != 0)
            ? AppPalette.Resolve(ShadowColorLight, ShadowColorDark)?.Opacity(ShadowOpacity) : null;
        // A square, unshadowed fill is the released .background(Color), which extends into the safe area
        // where the box touches it; a shape view background stops at the safe area.
        if (fill is { } plain && shadow is null && CornerRadii is null && CornerRadius <= 0)
            e = e.Background(plain);
        else if (fill is { } f)
            e = e.Background(shadow is { } s1 ? shape.Fill(f).Shadow(ShadowRadius, s1, ShadowX, ShadowY) : shape.Fill(f));
        else if (shadow is { } s2)
            e = e.CompositingGroup().Shadow(ShadowRadius, s2, ShadowX, ShadowY);
        if (BorderWidth > 0 && border is { } b)
            e = e.Overlay(shape.StrokeBorder(b, lineWidth: BorderWidth));
        if (MaxWidth > 0 && FlexibleWidth)
            e = e.Frame(maxWidth: double.PositiveInfinity, alignment: alignment);
        if (Opacity < 1)
            e = e.Opacity(Opacity);
        return e;
    }
}

/// <summary>
/// The app's stack with a box (cards, panels, rows): a VStack or HStack plus the box chain,
/// one accessibility container named by its key.
/// </summary>
internal sealed class Surface(string key) : AppBox(key)
{
    public Element[] Children { get; init; } = [];
    public string Axis { get; init; } = "vertical";
    public double Spacing { get; init; }
    public string Alignment { get; init; } = "leading";

    /// <summary>A titled Surface is a page: navigation title and the fill behind the bars.</summary>
    public string Title { get; init; } = string.Empty;
    public string TitleDisplayMode { get; init; } = string.Empty;

    internal override Element Build()
    {
        Element stack = Axis == "horizontal"
            ? new HStack(Key)
            {
                Spacing = Spacing,
                Children = Children,
                AccessibilityText = AccessibilityText,
                AccessibilitySelected = AccessibilitySelected,
                LayoutPriority = LayoutPriority,
                FixedWidth = FixedWidth,
                RowBackgroundHidden = RowBackgroundHidden,
                DoubleTapEnabled = DoubleTapEnabled,
                DoubleTapActionName = DoubleTapActionName,
                DoubleTapped = DoubleTapped,
            }
            : new VStack(Key)
            {
                Alignment = Alignment switch
                {
                    "center" => HorizontalAlignment.Center,
                    "trailing" => HorizontalAlignment.Trailing,
                    _ => HorizontalAlignment.Leading,
                },
                Spacing = Spacing,
                Children = Children,
                AccessibilityText = AccessibilityText,
                AccessibilitySelected = AccessibilitySelected,
                LayoutPriority = LayoutPriority,
                FixedWidth = FixedWidth,
                RowBackgroundHidden = RowBackgroundHidden,
                DoubleTapEnabled = DoubleTapEnabled,
                DoubleTapActionName = DoubleTapActionName,
                DoubleTapped = DoubleTapped,
            };
        var fill = AppPalette.Resolve(FillLight, FillDark);
        var e = ApplyBox(stack, fill, AppPalette.Resolve(BorderLight, BorderDark));
        if (Title.Length > 0)
        {
            e = e.NavigationTitle(Title);
            if (TitleDisplayMode == "inline")
                e = e.ToolbarTitleDisplayMode(Microsoft.SwiftUI.Elements.ToolbarTitleDisplayMode.Inline);
            if (fill is { } page)
                e = e.Background(page);
        }
        return e.AccessibilityElement(AccessibilityChildBehavior.Contain).AccessibilityIdentifier(Key);
    }
}

/// <summary>
/// The app's action button: a SwiftUI Button with a system style (style name to
/// PrimitiveButtonStyle) or, for "bootstrap", a plain Button whose label has the released app's
/// Bootstrap box (font, colors, padding, rounded fill and border).
/// </summary>
internal sealed class ActionButton(string key) : AppBox(key)
{
    public string Title { get; init; } = string.Empty;
    public string Symbol { get; init; } = string.Empty;
    public string ImageScale { get; init; } = string.Empty;
    public string Style { get; init; } = string.Empty;
    public string Role { get; init; } = string.Empty;
    public bool IsEnabled { get; init; } = true;
    public Action? Action { get; init; }
    public string TintLight { get; init; } = string.Empty;
    public string TintDark { get; init; } = string.Empty;
    public string ForegroundLight { get; init; } = string.Empty;
    public string ForegroundDark { get; init; } = string.Empty;
    public string DisabledFillLight { get; init; } = string.Empty;
    public string DisabledFillDark { get; init; } = string.Empty;
    public string DisabledBorderLight { get; init; } = string.Empty;
    public string DisabledBorderDark { get; init; } = string.Empty;
    public string DisabledForegroundLight { get; init; } = string.Empty;
    public string DisabledForegroundDark { get; init; } = string.Empty;
    public double DisabledOpacity { get; init; } = 1;
    public string Announcement { get; init; } = string.Empty;
    public double AnnouncementRequest { get; init; }
    public int BadgeCount { get; init; }
    public int LineLimit { get; init; }
    public bool FullWidth { get; init; }

    /// <summary>A custom label in place of Title and Symbol (SwiftUI Button { label }).</summary>
    public Element[] Children { get; init; } = [];
    public string SpeechLanguage { get; init; } = string.Empty;

    /// <summary>How small the title may get to stay in its lines, as a part of its size; 0 never shrinks it.</summary>
    public double MinimumScale { get; init; }

    /// <summary>The label's point size (already scaled by the caller); 0 keeps the inherited font.</summary>
    public double FontSize { get; init; }
    public double FontWeight { get; init; } = 400;
    public string FontName { get; init; } = string.Empty;
    public double LineHeight { get; init; }

    /// <summary>The gap between the icon and the title (SwiftUI HStack spacing in the label).</summary>
    public double? IconSpacing { get; init; }

    internal override Element Build()
    {
        Element e = Style == "bootstrap" ? BootstrapButton() : SystemButton();
        if (BadgeCount > 0)
            e = e.Badge(BadgeCount);
        return e;
    }

    private Element Label()
    {
        Element label;
        if (Children.Length == 1)
            label = Children[0];
        else if (Children.Length > 1)
            label = new HStack(Key + ".label") { Children = Children };
        else if (Symbol.Length == 0)
            label = new Text(Key + ".label") { Value = Title };
        else if (Title.Length == 0)
            label = new Symbol(Key + ".label") { Name = Symbol, AccessibilityText = AccessibilityText };
        else
            label = new HStack(Key + ".label")
            {
                Spacing = IconSpacing,
                Children =
                [
                    new Symbol(Key + ".label.icon") { Name = Symbol, AccessibilityHidden = true },
                    new Text(Key + ".label.title") { Value = Title },
                ],
            };
        return label;
    }

    private Element ApplyLabelEnvironment(Element e)
    {
        if (ParseImageScale(ImageScale) is { } scale)
            e = e.ImageScale(scale);
        if (LineLimit > 0)
            e = e.LineLimit(LineLimit);
        if (MinimumScale > 0)
            e = e.MinimumScaleFactor(MinimumScale);
        if (FontSize > 0)
        {
            e = e.Font(AppFont.Face(FontName, FontSize, FontWeight));
            if (LineHeight > 0)
                e = e.LineHeight(Microsoft.SwiftUI.Elements.LineHeight.Multiple(LineHeight));
        }
        return e;
    }

    private Element SystemButton()
    {
        var style = Style switch
        {
            "plain" => PrimitiveButtonStyle.Plain,
            "bordered" => PrimitiveButtonStyle.Bordered,
            "borderedProminent" => PrimitiveButtonStyle.BorderedProminent,
            "borderless" => PrimitiveButtonStyle.Borderless,
            _ => PrimitiveButtonStyle.Automatic,
        };
        // A system bordered style draws its capsule around the label, so the minimum height belongs inside it.
        var labelMinHeight = style is PrimitiveButtonStyle.Bordered or PrimitiveButtonStyle.BorderedProminent
            ? MinHeight : 0;
        Element button;
        if (FullWidth || Children.Length > 0 || labelMinHeight > 0)
        {
            var label = FullWidth ? Label().Frame(maxWidth: double.PositiveInfinity) : Label();
            // Measured: the Button's .imageScale does not reach a child Symbol label (Cloze chevron 36.7 pt
            // wide against the released 39.7 pt), so the label carries the scale itself.
            if (ParseImageScale(ImageScale) is { } labelScale)
                label = label.ImageScale(labelScale);
            // The released bridge frames the minimum height on the label inside the button style
            // (MicrosoftSwiftUIShim SwiftUINode.swift buttonLabel), so a bordered capsule grows with it.
            if (labelMinHeight > 0)
                label = label.Frame(minHeight: labelMinHeight).ContentShape(Shape.Rectangle);
            // The released app stretches the label, so the system style draws its fill full width.
            button = new Button(Key)
            {
                Role = Role,
                Action = Action,
                AccessibilityText = AccessibilityText,
                AccessibilitySelected = AccessibilitySelected,
                Announcement = Announcement,
                AnnouncementRequest = AnnouncementRequest,
                FixedWidth = FixedWidth,
                LayoutPriority = LayoutPriority,
                RowBackgroundHidden = RowBackgroundHidden,
                DoubleTapEnabled = DoubleTapEnabled,
                DoubleTapActionName = DoubleTapActionName,
                DoubleTapped = DoubleTapped,
                SpeechLanguage = SpeechLanguage,
                Children = [label],
            };
        }
        else
        {
            button = new Button(Key)
            {
                Title = Title.Length == 0 && Symbol.Length > 0 ? AccessibilityText : Title,
                SystemImage = Symbol,
                Role = Role,
                Action = Action,
                AccessibilityText = AccessibilityText,
                AccessibilitySelected = AccessibilitySelected,
                Announcement = Announcement,
                AnnouncementRequest = AnnouncementRequest,
                SpeechLanguage = SpeechLanguage,
                FixedWidth = FixedWidth,
                LayoutPriority = LayoutPriority,
                RowBackgroundHidden = RowBackgroundHidden,
                DoubleTapEnabled = DoubleTapEnabled,
                DoubleTapActionName = DoubleTapActionName,
                DoubleTapped = DoubleTapped,
            };
            if (Title.Length == 0 && Symbol.Length > 0)
                button = button.LabelStyle(Microsoft.SwiftUI.Elements.LabelStyle.IconOnly);
        }
        button = ApplyLabelEnvironment(button);
        // NativeForm.Prominent sets OnPrimary foreground in both enabled and disabled states. Other
        // rows keep explicit foreground in every state; without one they take tertiary when disabled,
        // red when destructive, and tint otherwise. Plain keeps the system ink.
        var tint = AppPalette.Resolve(TintLight, TintDark);
        var foreground = AppPalette.Resolve(ForegroundLight, ForegroundDark);
        Color? ink = style switch
        {
            PrimitiveButtonStyle.Plain => null,
            PrimitiveButtonStyle.BorderedProminent => foreground,
            _ when foreground is not null => foreground,
            _ when !IsEnabled => null,
            _ when Role == "destructive" => null,
            _ => tint,
        };
        if (ink is { } i)
            button = button.ForegroundStyle(i);
        button = ApplyBox(button, AppPalette.Resolve(FillLight, FillDark), AppPalette.Resolve(BorderLight, BorderDark),
            frameMinHeight: labelMinHeight <= 0);
        if (style != PrimitiveButtonStyle.Automatic)
            button = button.ButtonStyle(style);
        if (tint is { } t)
            button = button.Tint(t);
        if (!IsEnabled)
            button = button.Disabled(true);
        return button;
    }

    /// <summary>
    /// The Bootstrap box as a SwiftUI ButtonStyle, for system buttons whose label the app cannot
    /// supply (PhotosPicker): .buttonStyle(style) draws the same font, colors, padding, fill and border.
    /// </summary>
    internal ButtonStyle BootstrapStyle() => new AppBootstrapButtonStyle(this);

    private const double PressedBrightness = 0.08;

    internal Element DecorateBootstrapLabel(Element label, bool pressed = false)
    {
        // Released press (preview.76 SwiftUINode.swift:1400): shape.fill(fill).brightness(isPressed ? 0.08 : 0),
        // so only the fill brightens. Next .38 has no Brightness on a ShapeView, so the pressed fill
        // color is brightened here; brightness adds the amount to each sRGB channel.
        var fill = IsEnabled ? AppPalette.Resolve(FillLight, FillDark, pressed ? PressedBrightness : 0)
            : AppPalette.Resolve(DisabledFillLight, DisabledFillDark) ?? AppPalette.Resolve(FillLight, FillDark);
        var border = IsEnabled ? AppPalette.Resolve(BorderLight, BorderDark)
            : AppPalette.Resolve(DisabledBorderLight, DisabledBorderDark) ?? AppPalette.Resolve(BorderLight, BorderDark);
        var ink = IsEnabled ? AppPalette.Resolve(ForegroundLight, ForegroundDark)
            : AppPalette.Resolve(DisabledForegroundLight, DisabledForegroundDark) ?? AppPalette.Resolve(ForegroundLight, ForegroundDark);
        if (FullWidth)
            label = label.Frame(maxWidth: double.PositiveInfinity);
        label = ApplyLabelEnvironment(label);
        if (ink is { } i)
            label = label.ForegroundStyle(i);
        return ApplyBox(label, fill, border);
    }

    private Element BootstrapButton()
    {
        // The box is drawn in the ButtonStyle, because only there the pressed state is known.
        var label = Label();
        Element button = new Button(Key)
        {
            Role = Role,
            Action = Action,
            AccessibilityText = AccessibilityText,
            AccessibilitySelected = AccessibilitySelected,
            Announcement = Announcement,
            AnnouncementRequest = AnnouncementRequest,
            FixedWidth = FixedWidth,
            LayoutPriority = LayoutPriority,
            RowBackgroundHidden = RowBackgroundHidden,
            DoubleTapEnabled = DoubleTapEnabled,
            DoubleTapActionName = DoubleTapActionName,
            DoubleTapped = DoubleTapped,
            SpeechLanguage = SpeechLanguage,
            Children = [label],
        };
        button = button.ButtonStyle(new AppBootstrapButtonStyle(this));
        if (!IsEnabled)
            button = button.Disabled(true);
        return button;
    }

    internal static ImageScale? ParseImageScale(string value) => value switch
    {
        "small" => Microsoft.SwiftUI.Elements.ImageScale.Small,
        "medium" => Microsoft.SwiftUI.Elements.ImageScale.Medium,
        "large" => Microsoft.SwiftUI.Elements.ImageScale.Large,
        _ => null,
    };
}

/// <summary>An SF Symbol with the SwiftUI image scale and opacity modifiers.</summary>
internal sealed class AppSymbol(string key)
{
    private readonly string key = key;

    public string Name { get; init; } = string.Empty;
    public string ColorLight { get; init; } = string.Empty;
    public string ColorDark { get; init; } = string.Empty;
    public double Size { get; init; }
    public string ImageScale { get; init; } = string.Empty;
    public double Opacity { get; init; } = 1;
    public string AccessibilityText { get; init; } = string.Empty;
    public bool AccessibilityHidden { get; init; }

    public static implicit operator Element(AppSymbol symbol)
    {
        Element e = new Symbol(symbol.key)
        {
            Name = symbol.Name,
            ColorLight = symbol.ColorLight,
            ColorDark = symbol.ColorDark,
            Size = symbol.Size,
            AccessibilityText = symbol.AccessibilityText,
            AccessibilityHidden = symbol.AccessibilityHidden,
        };
        if (ActionButton.ParseImageScale(symbol.ImageScale) is { } scale)
            e = e.ImageScale(scale);
        return symbol.Opacity < 1 ? e.Opacity(symbol.Opacity) : e;
    }
}

/// <summary>SwiftUI caption text: Text with .font(.caption) and the secondary style.</summary>
internal sealed class Caption(string key)
{
    public string Value { get; init; } = string.Empty;
    public int LineLimit { get; init; }

    public static implicit operator Element(Caption caption)
    {
        Element e = new Text(caption.Key) { Value = caption.Value }
            .Font(Font.Caption)
            .ForegroundStyle(ShapeStyle.Secondary);
        return caption.LineLimit > 0 ? e.LineLimit(caption.LineLimit) : e;
    }

    private string Key { get; } = key;
}

/// <summary>
/// The app's role text: the theme face (or the system font at a weight) at a point size, with
/// line height, decoration and a palette color.
/// </summary>
internal sealed class StyledText(string key)
{
    public string Value { get; init; } = string.Empty;
    public double Size { get; init; }
    public double Weight { get; init; } = 400;
    public double LineHeight { get; init; }
    public string FontName { get; init; } = string.Empty;
    public string ColorLight { get; init; } = string.Empty;
    public string ColorDark { get; init; } = string.Empty;
    public string SpeechLanguage { get; init; } = string.Empty;
    public bool Underline { get; init; }

    /// <summary>A dotted underline in this colour: a mark on the word that is not a link's line.</summary>
    public ColorPair? DottedUnderline { get; init; }
    public bool Strikethrough { get; init; }
    public int LineLimit { get; init; }
    public string AccessibilityText { get; init; } = string.Empty;
    public double LayoutPriority { get; init; }

    public static implicit operator Element(StyledText text) => text.Build();

    private Element Build()
    {
        Element e = new Text(key)
        {
            Value = Value,
            SpeechLanguage = SpeechLanguage,
            AccessibilityText = AccessibilityText,
            LayoutPriority = LayoutPriority,
        };
        // Size 0 keeps the inherited font.
        if (Size > 0)
        {
            e = e.Font(AppFont.Face(FontName, Size, Weight));
        }
        if (Strikethrough)
            e = e.Strikethrough();
        if (DottedUnderline is { } dotted)
            e = e.Underline(true, LinePattern.Dot, dotted.ToColor());
        else if (Underline)
            e = e.Underline();
        if (Size > 0 && LineHeight > 0)
            e = e.LineHeight(Microsoft.SwiftUI.Elements.LineHeight.Multiple(LineHeight));
        if (AppPalette.Resolve(ColorLight, ColorDark) is { } color)
            e = e.ForegroundStyle(color);
        if (LineLimit > 0)
            e = e.LineLimit(LineLimit);
        return e;
    }
}

internal static class AppFont
{
    /// <summary>A CSS weight (100-900) as the SwiftUI weight, as the released app mapped it.</summary>
    internal static FontWeight Weight(double value) => value switch
    {
        < 150 => FontWeight.UltraLight,
        < 250 => FontWeight.Thin,
        < 350 => FontWeight.Light,
        < 450 => FontWeight.Regular,
        < 550 => FontWeight.Medium,
        < 650 => FontWeight.Semibold,
        < 750 => FontWeight.Bold,
        < 850 => FontWeight.Heavy,
        _ => FontWeight.Black,
    };

    /// <summary>The theme face for a weight at an exact point size, or the system font at that weight.</summary>
    internal static Font Face(string faceName, double points, double weight) => faceName.Length > 0
        ? HangulFallback(faceName, weight) is { } fallback
            ? Font.CTFont(faceName, points, [fallback])
            : Font.CustomFixedSize(faceName, points)
        : Font.System(points).Weight(Weight(weight));

    // Neucha has one face and no Hangul. The released app's .custom("Neucha").weight(w) drew
    // Hangul from the system fallback at weight w; SwiftUI ignores the weight for the Neucha
    // glyphs (probe: pixel-identical) and a weight on a CTFont does not reach cascade faces, so
    // the weighted Hangul face goes in the cascade list. Regular keeps the plain custom font.
    // KD-FONT-SKETCHY-HEAVY: the iOS 26.5 runtime's AppleSDGothicNeo.ttc stops at Bold 700; it has
    // no ExtraBold or Heavy (fontTools probe; macOS has both), so 800/900 Hangul falls back to the
    // default cascade on iOS.
    // moeum's faces have no Hangul either; its Korean is Noto Sans KR at the weight of the face.
    internal static string? HangulFallback(string faceName, double weight) =>
        faceName switch
        {
            "BricolageGrotesque-ExtraBold" => "NotoSansKR-ExtraBold",
            "InstrumentSans-Regular" => "NotoSansKR-Regular",
            "InstrumentSans-Medium" => "NotoSansKR-Medium",
            "InstrumentSans-SemiBold" => "NotoSansKR-SemiBold",
            "InstrumentSans-Bold" => "NotoSansKR-Bold",
            _ => faceName != "Neucha" ? null : Weight(weight) switch
            {
                FontWeight.Medium => "AppleSDGothicNeo-Medium",
                FontWeight.Semibold => "AppleSDGothicNeo-SemiBold",
                FontWeight.Bold => "AppleSDGothicNeo-Bold",
                FontWeight.Heavy => "AppleSDGothicNeo-ExtraBold",
                FontWeight.Black => "AppleSDGothicNeo-Heavy",
                _ => null,
            },
        };
}

/// <summary>
/// The app's bootstrap button style (released paintedLabel): the box with the pressed fill brightness,
/// faded when disabled with compositingGroup().opacity. A custom ButtonStyle adds no dim of its own.
/// </summary>
internal sealed class AppBootstrapButtonStyle(ActionButton spec) : ButtonStyle
{
    public override Element MakeBody(ButtonStyleConfiguration configuration) =>
        spec.DecorateBootstrapLabel(configuration.Label, configuration.IsPressed).CompositingGroup()
            .Opacity(configuration.IsEnabled ? 1 : spec.DisabledOpacity);
}

/// <summary>
/// Released app button group (shim ButtonGroupLayout with fillAvailableWidth): a row of buttons that
/// overlap by the border width; extra width is shared equally, so each button is its ideal width plus
/// the same amount.
/// </summary>
internal sealed record AppButtonGroupLayout(double Overlap) : Layout
{
    public override CoreGraphics.CGSize SizeThatFits(ProposedViewSize proposal, LayoutSubviews subviews)
    {
        var (widths, height) = Measure(proposal.Width, subviews);
        var total = 0.0;
        for (var i = 0; i < widths.Length; i++)
            total += widths[i] - (i == 0 ? 0 : Overlap);
        return new CoreGraphics.CGSize(total, height);
    }

    public override void PlaceSubviews(CoreGraphics.CGRect bounds, ProposedViewSize proposal, LayoutSubviews subviews)
    {
        var (widths, _) = Measure(bounds.Width, subviews);
        var x = (double)bounds.X;
        for (var i = 0; i < subviews.Count; i++)
        {
            if (i > 0)
                x -= Overlap;
            subviews[i].Place(new CoreGraphics.CGPoint(x, bounds.Y), UnitPoint.TopLeading,
                new ProposedViewSize(widths[i], bounds.Height));
            x += widths[i];
        }
    }

    private (double[] Widths, double Height) Measure(double? available, LayoutSubviews subviews)
    {
        var widths = new double[subviews.Count];
        var natural = 0.0;
        for (var i = 0; i < subviews.Count; i++)
        {
            widths[i] = subviews[i].SizeThatFits(ProposedViewSize.Unspecified).Width;
            natural += widths[i] - (i == 0 ? 0 : Overlap);
        }
        if (available is { } a && double.IsFinite(a) && a > natural && widths.Length > 0)
        {
            var extra = (a - natural) / widths.Length;
            for (var i = 0; i < widths.Length; i++)
                widths[i] += extra;
        }
        else if (available is { } narrow && double.IsFinite(narrow) && narrow < natural && natural > 0)
        {
            // Narrower than one-line labels (large text, long strings): shrink in proportion so the
            // labels wrap inside the row, as an HStack would, instead of overflowing it.
            var scale = Math.Max(0, narrow) / natural;
            for (var i = 0; i < widths.Length; i++)
                widths[i] *= scale;
        }
        var height = 0.0;
        for (var i = 0; i < subviews.Count; i++)
            height = Math.Max(height, subviews[i].SizeThatFits(new ProposedViewSize(widths[i], null)).Height);
        return (widths, height);
    }
}
