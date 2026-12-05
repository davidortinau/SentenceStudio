using Microsoft.SwiftUI.Next.Elements;
using SentenceStudio.Contracts.Theme;
using SentenceStudio.Native.iOS.Styling;

namespace SentenceStudio.Native.iOS.Next;

/// <summary>The palette role references the root Theme defines (NextStyle.Palette).</summary>
internal static class NextRoles
{
    internal const string Text = "@text";
    internal const string Secondary = "@secondary";
    internal const string Tertiary = "@tertiary";
    internal const string Page = "@page";
    internal const string Card = "@card";
    internal const string Elevated = "@elevated";
    internal const string Track = "@track";
    internal const string Border = "@border";
    internal const string Primary = "@primary";
    internal const string Accent = "@accent";
    internal const string OnPrimary = "@onPrimary";
    internal const string Success = "@success";
    internal const string Danger = "@danger";
    internal const string Warning = "@warning";
    internal const string DangerFill = "@dangerFill";
    internal const string ButtonBorder = "@buttonBorder";
}

internal enum NextButtonRole { Primary, Secondary, Outline, Login, Danger }

internal enum NextTextTone { Body, Secondary, Tertiary, Primary, OnPrimary, Success, Danger, Warning }

/// <summary>
/// The released SourceUiStyle roles on Next: the theme root and the type roles, from the same
/// SourceUiAppearance and SourceUiTypography tables (docs/swiftui-next/visual-system.md).
/// </summary>
internal sealed class NextStyle(SourceUiAppearance appearance, double viewportWidth, int dynamicType)
{
    // SwiftUI DynamicTypeSize names in order; the index matches SourceUiLayout.DynamicTypeScale.
    private static readonly string[] DynamicTypeNames =
    [
        "xSmall", "small", "medium", "large", "xLarge", "xxLarge", "xxxLarge",
        "accessibility1", "accessibility2", "accessibility3", "accessibility4", "accessibility5",
    ];

    internal SourceUiAppearance Appearance => appearance;
    internal AppearanceSelection Selection => appearance.Selection;
    internal double ViewportWidth => viewportWidth;

    /// <summary>The system text size index (3 is the default, "large").</summary>
    internal int DynamicType => dynamicType;

    internal static int DynamicTypeIndex(string name)
    {
        var index = Array.IndexOf(DynamicTypeNames, name);
        return index < 0 ? 3 : index;
    }

    // NEXT-RUNTIME-GAP (Symbol.ImageScale): a source Views.Image renders
    // Image(systemName:).imageScale(.large) at the body font (old bridge SwiftUINode.swift symbolImage).
    // Next has no image scale, so this is the body size (17) times the large scale (about 1.3),
    // scaled by Dynamic Type.
    internal double SourceImageSize => 17 * 1.3 * SourceUiLayout.DynamicTypeScale(dynamicType);

    // Source SourceUiStyle.TextScale: the system text size times the app's text size.
    internal double TextScale =>
        SourceUiLayout.DynamicTypeScale(dynamicType) * appearance.Selection.FontScale;

    /// <summary>Source SourceUiStyle.Page and ApplicationScene: tint, text and page colours, and the mode.</summary>
    internal Theme Root(string key, Element child, Action<string> dynamicTypeChanged,
        Action<double> widthChanged) => new(key)
    {
        Palette = Palette(),
        FontName = appearance.FontPostScriptName(400) ?? string.Empty,
        BoldFontName = appearance.FontPostScriptName(700) ?? string.Empty,
        HeadingFontName = appearance.FontPostScriptName(400, sourceHeading: true) ?? string.Empty,
        HeadingBoldFontName = appearance.FontPostScriptName(700, sourceHeading: true) ?? string.Empty,
        // Source SourceUiStyle.TextScale: system controls and plain text take the app's text size.
        FontScale = appearance.Selection.FontScale,
        BodySize = 17,
        TintLight = appearance.Primary.Light,
        TintDark = appearance.Primary.Dark,
        ForegroundLight = appearance.Text.Light,
        ForegroundDark = appearance.Text.Dark,
        BackgroundLight = appearance.BodyBackground.Light,
        BackgroundDark = appearance.BodyBackground.Dark,
        ColorScheme = appearance.Selection.Mode switch
        {
            ThemeMode.Light => "light",
            ThemeMode.Dark => "dark",
            _ => "system",
        },
        DynamicTypeChanged = dynamicTypeChanged,
        WidthChanged = widthChanged,
        Children = [child],
    };

    /// <summary>
    /// The palette roles (NextRoles) from the same SourceUiAppearance values the old bridge drew,
    /// so a theme, mode or text size change restyles every role reference at runtime.
    /// </summary>
    private string Palette()
    {
        static string Role(string name, SourceColorPair pair) => $"{name}={pair.Light}/{pair.Dark}";
        return string.Join(';',
            Role("text", appearance.Text),
            Role("secondary", appearance.SecondaryText),
            Role("tertiary", appearance.TertiaryText),
            Role("page", appearance.BodyBackground),
            Role("card", appearance.CardSurface),
            Role("elevated", appearance.ElevatedSurface),
            Role("track", appearance.ProgressTrack),
            Role("border", appearance.Border),
            Role("primary", appearance.Primary),
            Role("accent", appearance.Accent),
            Role("onPrimary", appearance.OnPrimary),
            Role("success", appearance.Success),
            Role("danger", appearance.Danger),
            Role("warning", appearance.Warning),
            Role("dangerFill", appearance.DangerButtonFill),
            Role("buttonBorder", appearance.BootstrapButtonBorder),
            Role("loginFill", appearance.BootstrapPrimaryFill),
            Role("loginBorder", appearance.BootstrapPrimaryBorder),
            Role("loginText", appearance.BootstrapPrimaryForeground),
            Role("loginDisabledFill", appearance.BootstrapPrimaryDisabledFill),
            Role("loginDisabledBorder", appearance.BootstrapPrimaryDisabledBorder));
    }

    /// <summary>Source SourceUiStyle.Text: the role's size, weight, line height, theme face and tone.</summary>
    internal StyledText Text(string key, string value, SourceTextRole role,
        NextTextTone tone = NextTextTone.Body, bool heading = false, bool strong = false,
        SourceColorPair? color = null, string speechLanguage = "", bool strikethrough = false,
        int lineLimit = 0, string accessibilityText = "")
    {
        var metrics = SourceUiTypography.For(role, viewportWidth,
            appearance.Selection.FontScale, appearance.Selection.ThemeId);
        // Source WithTypography draws the role at the system text size as well.
        var size = metrics.Size * SourceUiLayout.DynamicTypeScale(dynamicType);
        var colors = color ?? Tone(tone);
        return new StyledText(key)
        {
            Value = value,
            Size = size,
            Weight = appearance.FontWeight(metrics.Weight, heading, strong),
            LineHeight = metrics.LineHeight,
            FontName = appearance.FontPostScriptName(metrics.Weight, heading, strong) ?? string.Empty,
            ColorLight = colors.Light,
            ColorDark = colors.Dark,
            SpeechLanguage = speechLanguage,
            Strikethrough = strikethrough,
            LineLimit = lineLimit,
            AccessibilityText = accessibilityText,
        };
    }

    /// <summary>Source Views.Circle: a filled circle in the colour pair.</summary>
    internal static Circle Dot(string key, SourceColorPair color, double size) => new(key)
    {
        Diameter = size,
        FillLight = color.Light,
        FillDark = color.Dark,
    };

    /// <summary>
    /// Source SourceUiStyle.Card: a rounded card on the card surface, padded 16, full width;
    /// elevated cards add the source shadow. A maxWidth caps the card and centres it, as the
    /// source WithFlexibleWidth(maxWidth, Center).
    /// </summary>
    internal Surface Card(string key, Element[] children, bool elevated = false, double spacing = 8,
        bool bordered = false, double padding = SourceUiLayout.CardInset, double maxWidth = 0) => new(key)
    {
        Spacing = spacing,
        Alignment = "leading",
        FlexibleWidth = true,
        MaxWidth = maxWidth,
        FrameAlignment = maxWidth > 0 ? "center" : "leading",
        PaddingTop = padding,
        PaddingLeading = padding,
        PaddingBottom = padding,
        PaddingTrailing = padding,
        CornerRadius = 16,
        FillLight = elevated ? NextRoles.Elevated : bordered ? NextRoles.Page : NextRoles.Card,
        FillDark = elevated ? NextRoles.Elevated : bordered ? NextRoles.Page : NextRoles.Card,
        BorderLight = bordered ? NextRoles.Border : string.Empty,
        BorderDark = bordered ? NextRoles.Border : string.Empty,
        BorderWidth = bordered ? 1 : 0,
        ShadowColorLight = elevated ? "#000000" : string.Empty,
        ShadowColorDark = elevated ? "#000000" : string.Empty,
        ShadowRadius = elevated ? 15 : 0,
        ShadowOpacity = elevated ? 0.15 : 0,
        ShadowY = elevated ? 4 : 0,
        Children = children,
    };

    /// <summary>
    /// Source SourceUiStyle.Alert: the theme's Bootstrap alert fill, text and border for a
    /// message kind, at the theme radius.
    /// </summary>
    internal Surface Alert(string key, string message, NativeMessageKind kind, bool compact = false)
        => Alert(key, message, kind, compact, inline: false);

    /// <summary>
    /// Source SourceUiMessages.InlineMessage: the kind's icon and text on the alert surface, with no
    /// form row behind it. Full (the source default): Body1, spacing 12, padding 16. Compact
    /// (NativeForm.Notice, banners): Body2, spacing 8, padding 8.
    /// </summary>
    internal Surface InlineMessage(string key, string message, NativeMessageKind kind,
        Func<string, string> localized, bool compact = false)
        => Alert(key, message, kind, compact, inline: true, localized);

    /// <summary>The theme's Bootstrap alert fill, text and border for a message kind.</summary>
    internal (SourceColorPair Fill, SourceColorPair Text, SourceColorPair Border) AlertColors(
        NativeMessageKind kind) => kind switch
    {
        NativeMessageKind.Success => (appearance.SuccessAlertFill, appearance.SuccessAlertText,
            appearance.SuccessAlertBorder),
        NativeMessageKind.Info => (appearance.InfoAlertFill, appearance.InfoAlertText,
            appearance.InfoAlertBorder),
        NativeMessageKind.Warning => (appearance.WarningAlertFill, appearance.WarningAlertText,
            appearance.WarningAlertBorder),
        _ => (appearance.DangerAlertFill, appearance.DangerAlertText, appearance.DangerAlertBorder),
    };

    /// <summary>
    /// Source style.Alert(view): custom rows on the alert surface of a kind. The rows take
    /// <see cref="AlertColors"/> Text for their ink.
    /// </summary>
    internal Surface AlertPanel(string key, Element[] rows, NativeMessageKind kind, bool compact = false,
        double spacing = 6)
    {
        var (fill, _, border) = AlertColors(kind);
        var vertical = compact ? 8 : 16;
        return new Surface(key)
        {
            Spacing = spacing,
            FlexibleWidth = true,
            FrameAlignment = "leading",
            Alignment = "leading",
            PaddingTop = vertical,
            PaddingBottom = vertical,
            PaddingLeading = 16,
            PaddingTrailing = 16,
            CornerRadius = appearance.BootstrapRadius,
            FillLight = fill.Light,
            FillDark = fill.Dark,
            BorderLight = border.Light,
            BorderDark = border.Dark,
            BorderWidth = 1,
            Children = rows,
        };
    }

    private Surface Alert(string key, string message, NativeMessageKind kind, bool compact, bool inline,
        Func<string, string>? localized = null)
    {
        var (fill, text, border) = AlertColors(kind);
        var vertical = compact ? 8 : 16;
        Element content = Text(key + ".text", message, SourceTextRole.Body1, color: text);
        if (inline)
        {
            var (symbol, label) = kind switch
            {
                NativeMessageKind.Success => ("checkmark.circle.fill", "Common_Success"),
                NativeMessageKind.Info => ("info.circle.fill", "NativeMessage_Information"),
                NativeMessageKind.Warning => ("exclamationmark.triangle.fill", "NativeMessage_Warning"),
                _ => ("xmark.octagon.fill", "Common_Error"),
            };
            content = new Surface(key + ".row")
            {
                Axis = "horizontal",
                Spacing = compact ? 8 : 12,
                Alignment = "center",
                Children =
                [
                    new Symbol(key + ".icon")
                    {
                        Name = symbol,
                        ColorLight = text.Light,
                        ColorDark = text.Dark,
                        // Source SourceUiMessages.Row: the icon is a Views.Image.
                        Size = SourceImageSize,
                        AccessibilityText = localized?.Invoke(label) ?? string.Empty,
                    },
                    Text(key + ".text", message, compact ? SourceTextRole.Body2 : SourceTextRole.Body1,
                        color: text),
                ],
            };
        }
        return new Surface(key)
        {
            RowBackgroundHidden = inline,
            FlexibleWidth = true,
            FrameAlignment = "leading",
            Alignment = "leading",
            PaddingTop = vertical,
            PaddingBottom = vertical,
            PaddingLeading = 16,
            PaddingTrailing = 16,
            CornerRadius = appearance.BootstrapRadius,
            FillLight = fill.Light,
            FillDark = fill.Dark,
            BorderLight = border.Light,
            BorderDark = border.Dark,
            BorderWidth = 1,
            Children = [content],
        };
    }

    /// <summary>
    /// Source SourceUiStyle.SourceButton: a Bootstrap button with the theme radius, border width,
    /// sketchy corners, Brite hard shadow, button type role and 0.65 disabled opacity.
    /// </summary>
    internal ActionButton Button(string key, string title, Action action,
        NextButtonRole role = NextButtonRole.Primary, bool enabled = true, bool fullWidth = false,
        string symbol = "", bool compact = false, string accessibilityText = "",
        bool customAvailability = false, double? horizontalPadding = null, bool selected = false,
        SourceTextRole textRole = SourceTextRole.Button, double? verticalPadding = null,
        double minHeight = SourceUiLayout.MinimumTouchHeight, bool fixedWidth = false, int lineLimit = 0)
    {
        // The runtime scales a button's FontSize by the theme FontScale and Dynamic Type.
        var metrics = SourceUiTypography.For(textRole, viewportWidth, 1,
            appearance.Selection.ThemeId);
        var theme = appearance.Selection.ThemeId;
        SourceColorPair? fill = role switch
        {
            NextButtonRole.Primary => appearance.Primary,
            NextButtonRole.Secondary => appearance.CardSurface,
            NextButtonRole.Login => appearance.BootstrapPrimaryFill,
            NextButtonRole.Danger => appearance.DangerButtonFill,
            _ => appearance.BootstrapOutlineSecondaryFill,
        };
        var border = role switch
        {
            NextButtonRole.Primary => appearance.Primary,
            NextButtonRole.Login => appearance.BootstrapPrimaryBorder,
            NextButtonRole.Danger => appearance.DangerButtonFill,
            _ => appearance.BootstrapButtonBorder,
        };
        var foreground = role switch
        {
            NextButtonRole.Primary => appearance.OnPrimary,
            NextButtonRole.Outline => appearance.SecondaryText,
            NextButtonRole.Login => appearance.BootstrapPrimaryForeground,
            NextButtonRole.Danger => appearance.DangerButtonText,
            _ => appearance.Text,
        };
        var sketchyCorners = theme == "sketchy"
            && role is NextButtonRole.Outline or NextButtonRole.Login;
        var hardShadow = theme == "brite"
            && role is NextButtonRole.Primary or NextButtonRole.Secondary or NextButtonRole.Login;
        // Source ShadowingScreen.Compact: footer buttons use 8/10 label padding.
        var vertical = verticalPadding ?? (compact ? 8 : role == NextButtonRole.Outline ? 6 : 10);
        var horizontal = horizontalPadding
            ?? (compact ? 10 : SourceUiAppearance.BootstrapCustomButtonHorizontalPadding(viewportWidth));
        // Source SourceUiStyle.SetCustomButtonAvailability: an ungrouped custom button is drawn
        // disabled with a clear fill and the text colour for its border and ink.
        var disabledFill = customAvailability ? ("#00000000", "#00000000")
            : role == NextButtonRole.Login
                ? (appearance.BootstrapPrimaryDisabledFill.Light, appearance.BootstrapPrimaryDisabledFill.Dark)
                : (string.Empty, string.Empty);
        var disabledBorder = customAvailability ? (appearance.Text.Light, appearance.Text.Dark)
            : role == NextButtonRole.Login
                ? (appearance.BootstrapPrimaryDisabledBorder.Light, appearance.BootstrapPrimaryDisabledBorder.Dark)
                : (string.Empty, string.Empty);
        return new ActionButton(key)
        {
            Title = title,
            Symbol = symbol,
            AccessibilityText = accessibilityText,
            AccessibilitySelected = selected,
            Style = "bootstrap",
            IsEnabled = enabled,
            Action = action,
            FlexibleWidth = fullWidth,
            FixedWidth = fixedWidth,
            LineLimit = lineLimit,
            FrameAlignment = "center",
            MinHeight = minHeight,
            PaddingTop = vertical,
            PaddingBottom = vertical,
            PaddingLeading = horizontal,
            PaddingTrailing = horizontal,
            CornerRadius = appearance.BootstrapRadius,
            Corners = sketchyCorners ? "255,25,25,225,225,25,25,255" : string.Empty,
            FillLight = fill?.Light ?? string.Empty,
            FillDark = fill?.Dark ?? string.Empty,
            BorderLight = border.Light,
            BorderDark = border.Dark,
            BorderWidth = appearance.BootstrapBaseButtonBorderWidth,
            ForegroundLight = foreground.Light,
            ForegroundDark = foreground.Dark,
            DisabledFillLight = disabledFill.Item1,
            DisabledFillDark = disabledFill.Item2,
            DisabledBorderLight = disabledBorder.Item1,
            DisabledBorderDark = disabledBorder.Item2,
            DisabledForegroundLight = customAvailability ? appearance.Text.Light : string.Empty,
            DisabledForegroundDark = customAvailability ? appearance.Text.Dark : string.Empty,
            DisabledOpacity = 0.65,
            ShadowColorLight = hardShadow ? "#000000" : string.Empty,
            ShadowColorDark = hardShadow ? "#000000" : string.Empty,
            ShadowOpacity = hardShadow ? 1 : 0,
            ShadowX = hardShadow ? 3 : 0,
            ShadowY = hardShadow ? 3 : 0,
            FontSize = metrics.Size,
            FontWeight = appearance.FontWeight(metrics.Weight),
        };
    }

    /// <summary>
    /// Source NativeForm.Editor: a TextEditor at least <paramref name="rows"/> lines of the input
    /// font high, named <paramref name="label"/>, with the optional placeholder in the tertiary colour.
    /// </summary>
    internal TextEditor Editor(string key, string label, string value, Action<string> changed,
        bool enabled = true, int rows = 3, string placeholder = "")
    {
        var font = SourceUiTypography.For(SourceTextRole.Input, viewportWidth,
            appearance.Selection.FontScale, appearance.Selection.ThemeId);
        return new TextEditor(key)
        {
            AccessibilityText = label,
            Placeholder = placeholder,
            Value = value,
            IsEnabled = enabled,
            Changed = changed,
            MinHeight = rows * font.Size * font.LineHeight,
            // Source WithTextEditorScrollBackgroundHidden: the row surface shows through.
            HidesBackground = true,
            PlaceholderColorLight = NextRoles.Tertiary,
            PlaceholderColorDark = NextRoles.Tertiary,
        };
    }

    /// <summary>Source SourceUiStyle.TextInput: the input role's placeholder colour.</summary>
    internal TextField Input(string key, string placeholder, string value, Action<string> changed,
        bool enabled = true, bool multiline = false, double minHeight = 0) => new(key)
    {
        Placeholder = placeholder,
        Value = value,
        IsEnabled = enabled,
        Changed = changed,
        Multiline = multiline,
        MinHeight = minHeight,
        PlaceholderColorLight = NextRoles.Tertiary,
        PlaceholderColorDark = NextRoles.Tertiary,
    };

    /// <summary>
    /// Source SourceUiStyle.Input box: padding 8/12 on the body background, the theme radius, a
    /// 1-point border and the minimum touch height.
    /// </summary>
    internal Surface InputBox(string key, Element field) => new(key)
    {
        FlexibleWidth = true,
        MinHeight = SourceUiLayout.MinimumTouchHeight,
        PaddingTop = 8,
        PaddingBottom = 8,
        PaddingLeading = 12,
        PaddingTrailing = 12,
        CornerRadius = appearance.BootstrapRadius,
        FillLight = appearance.BodyBackground.Light,
        FillDark = appearance.BodyBackground.Dark,
        BorderLight = NextRoles.Border,
        BorderDark = NextRoles.Border,
        BorderWidth = 1,
        Children = [field],
    };

    /// <summary>A theme-tinted SF Symbol (source leading row glyphs and card icons).</summary>
    /// <summary>Source NativeForm.CenteredRow: the child at its own width, centred, with no row behind it.</summary>
    internal static Surface CenteredRow(string key, Element child) => new(key)
    {
        FlexibleWidth = true,
        FrameAlignment = "center",
        RowBackgroundHidden = true,
        Children = [child],
    };

    /// <summary>
    /// Source NativeForm.Prominent (Styling/NativeForm.cs:146-152): a borderedProminent button
    /// tinted Primary with an OnPrimary label. NEXT-RUNTIME-GAP (ActionButton label colour): the
    /// .25 runtime's nextButtonLabel draws an enabled borderedProminent ActionButton label white,
    /// so the enabled button draws its title as an OnPrimary StyledText child. Disabled, the
    /// ActionButton keeps the system's dimmed label, as the source's disabled button has.
    /// </summary>
    internal static Element Prominent(string key, string title, bool enabled, Action action) => enabled
        ? new Button(key)
        {
            Style = "borderedProminent",
            TintLight = NextRoles.Primary,
            TintDark = NextRoles.Primary,
            Action = action,
            Children = [new StyledText(key + ".title")
            {
                Value = title,
                ColorLight = NextRoles.OnPrimary,
                ColorDark = NextRoles.OnPrimary,
            }],
        }
        : new ActionButton(key)
        {
            Title = title,
            Style = "borderedProminent",
            IsEnabled = false,
            Action = action,
        };

    internal static Symbol Glyph(string key, string name, string role = NextRoles.Primary,
        double size = 0) => new(key)
    {
        Name = name,
        ColorLight = role,
        ColorDark = role,
        Size = size,
    };

    /// <summary>
    /// Source SourceUiStyle.Progress (SourceUiStyle.cs:590-597) on Views.Progress(value, total,
    /// height, name): a drawn bar of the source height, Success for a completion bar else Primary,
    /// on the ProgressTrack track (SourceUiAppearance.cs:69).
    /// </summary>
    internal static Progress Bar(string key, double value, double total, double height,
        bool completion, string name)
    {
        var tint = completion ? NextRoles.Success : NextRoles.Primary;
        return new(key)
        {
            Title = name,
            AccessibilityText = name,
            Value = value,
            Total = total,
            Height = height,
            TintLight = tint,
            TintDark = tint,
            TrackLight = NextRoles.Track,
            TrackDark = NextRoles.Track,
        };
    }

    /// <summary>The palette role of a text tone, for tinting a symbol like its text.</summary>
    internal static string RoleOf(NextTextTone tone) => tone switch
    {
        NextTextTone.Secondary => NextRoles.Secondary,
        NextTextTone.Tertiary => NextRoles.Tertiary,
        NextTextTone.Primary => NextRoles.Primary,
        NextTextTone.OnPrimary => NextRoles.OnPrimary,
        NextTextTone.Success => NextRoles.Success,
        NextTextTone.Danger => NextRoles.Danger,
        NextTextTone.Warning => NextRoles.Warning,
        _ => NextRoles.Text,
    };

    private SourceColorPair Tone(NextTextTone tone) => tone switch
    {
        NextTextTone.Secondary => appearance.SecondaryText,
        NextTextTone.Tertiary => appearance.TertiaryText,
        NextTextTone.Primary => appearance.Primary,
        NextTextTone.OnPrimary => appearance.OnPrimary,
        NextTextTone.Success => appearance.Success,
        NextTextTone.Danger => appearance.Danger,
        NextTextTone.Warning => appearance.Warning,
        _ => appearance.Text,
    };
    /// <summary>
    /// Source SourceUiMessages.MessageToast: the newest toast over the top of the page, its kind
    /// icon and text, and a close button, on the success or info alert surface at the theme
    /// radius, inset by the page gutter (source padding 8, gutter, 0, gutter). The Toast stays
    /// mounted so the page keeps its identity.
    /// </summary>
    internal Toast MessageToast(string key, NativeMessage? toast, Action<long> dismissed, Element page,
        Action<string>? dismissReason = null)
    {
        var success = toast?.Kind == NativeMessageKind.Success;
        var fill = success ? appearance.SuccessAlertFill : appearance.InfoAlertFill;
        var ink = success ? appearance.SuccessAlertText : appearance.InfoAlertText;
        var id = toast?.Id ?? 0;
        return new Toast(key)
        {
            Message = toast?.Format(NextApplicationController.Text) ?? string.Empty,
            Symbol = success ? "checkmark.circle.fill" : "info.circle.fill",
            KindLabel = toast is null ? string.Empty : NextApplicationController.Text(toast.Kind switch
            {
                NativeMessageKind.Success => "Common_Success",
                NativeMessageKind.Info => "NativeMessage_Information",
                NativeMessageKind.Warning => "NativeMessage_Warning",
                _ => "Common_Error",
            }),
            CloseLabel = NextApplicationController.Text("Common_Close"),
            CloseIdentifier = NativeMessageAccess.ToastDismiss,
            Identifier = NativeMessageAccess.Toast,
            CornerRadius = appearance.BootstrapRadius,
            Placement = "inset",
            HorizontalPadding = SourceUiLayout.PageGutter(viewportWidth),
            IsPresented = toast is not null,
            Duration = NativeToastScheduler.DefaultDuration.TotalSeconds,
            Edge = "top",
            BackgroundLight = fill.Light,
            BackgroundDark = fill.Dark,
            ForegroundLight = ink.Light,
            ForegroundDark = ink.Dark,
            Dismissed = reason =>
            {
                if (id == 0)
                    return;
                dismissed(id);
                dismissReason?.Invoke(reason);
            },
            Children = [page],
        };
    }
}
