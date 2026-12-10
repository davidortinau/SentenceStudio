using Microsoft.SwiftUI.Next.Elements;
using SentenceStudio.Contracts.Theme;
using SentenceStudio.Native.iOS.Styling;

namespace SentenceStudio.Native.iOS.Next;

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

    // A NextStyle is built before Content() runs, so the app colours are current before any
    // composition draws.
    private readonly bool _colors = AppColors.Set(appearance);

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

    // Source SourceUiStyle.TextScale: the system text size times the app's text size.
    internal double TextScale =>
        SourceUiLayout.DynamicTypeScale(dynamicType) * appearance.Selection.FontScale;

    /// <summary>Source SourceUiStyle.Page and ApplicationScene: tint, text and page colours, the mode and the app text size.</summary>
    internal Element Root(Element child, Action<double> widthChanged)
    {
        var root = child
            .Frame(maxWidth: double.PositiveInfinity, maxHeight: double.PositiveInfinity)
            .ForegroundStyle(AppColors.Text.ToColor())
            .Tint(AppColors.Primary.ToColor())
            .Background(AppColors.Page.ToColor())
            .OnGeometryChange(size => widthChanged(size.Width));
        // Source SourceUiStyle.TextScale: plain text and system controls take the theme face at
        // the system text size times the app's text size; the default face at scale 1 keeps
        // SwiftUI's own body font.
        var face = appearance.FontPostScriptName(400) ?? string.Empty;
        var heading = appearance.FontPostScriptName(400, sourceHeading: true) ?? string.Empty;
        if (face.Length > 0 || heading.Length > 0 || appearance.Selection.FontScale != 1)
        {
            var points = 17 * TextScale;
            root = root.Font(face.Length > 0 ? Font.CustomFixedSize(face, points) : Font.System(points));
        }
        return root.PreferredColorScheme(appearance.Selection.Mode switch
        {
            ThemeMode.Light => ColorScheme.Light,
            ThemeMode.Dark => ColorScheme.Dark,
            _ => null,
        });
    }

    /// <summary>Source SourceUiStyle.Text: the role's size, weight, line height, theme face and tone.</summary>
    /// <param name="weight">A CSS weight that replaces the role's (a released .fw-bold is 700);
    /// <paramref name="strong"/> changes only the theme face.</param>
    internal StyledText Text(string key, string value, SourceTextRole role,
        NextTextTone tone = NextTextTone.Body, bool heading = false, bool strong = false,
        SourceColorPair? color = null, string speechLanguage = "", bool strikethrough = false,
        int lineLimit = 0, string accessibilityText = "", bool underline = false, int? weight = null)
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
            Weight = appearance.FontWeight(weight ?? metrics.Weight, heading, strong),
            LineHeight = metrics.LineHeight,
            FontName = appearance.FontPostScriptName(weight ?? metrics.Weight, heading, strong) ?? string.Empty,
            ColorLight = colors.Light,
            ColorDark = colors.Dark,
            SpeechLanguage = speechLanguage,
            Strikethrough = strikethrough,
            Underline = underline,
            LineLimit = lineLimit,
            AccessibilityText = accessibilityText,
        };
    }

    /// <summary>Source Views.Circle: a filled circle in the colour pair.</summary>
    internal static AppCircle Dot(string key, SourceColorPair color, double size) => new(key)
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
        bool bordered = false, double padding = SourceUiLayout.CardInset, double maxWidth = 0,
        string alignment = "leading") => new(key)
    {
        Spacing = spacing,
        Alignment = alignment,
        FlexibleWidth = true,
        MaxWidth = maxWidth,
        FrameAlignment = maxWidth > 0 ? "center" : "leading",
        PaddingTop = padding,
        PaddingLeading = padding,
        PaddingBottom = padding,
        PaddingTrailing = padding,
        CornerRadius = 16,
        FillLight = elevated ? AppColors.Elevated.Light : bordered ? AppColors.Page.Light : AppColors.Card.Light,
        FillDark = elevated ? AppColors.Elevated.Dark : bordered ? AppColors.Page.Dark : AppColors.Card.Dark,
        BorderLight = bordered ? AppColors.Border.Light : string.Empty,
        BorderDark = bordered ? AppColors.Border.Dark : string.Empty,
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
    internal Surface Alert(string key, string message, NativeMessageKind kind, bool compact = false,
        SourceTextRole textRole = SourceTextRole.Body1)
        => Alert(key, message, kind, compact, inline: false, textRole: textRole);

    /// <summary>
    /// Source SourceUiMessages.InlineMessage: the kind's icon and text on the alert surface, with no
    /// form row behind it. Full (the source default): Body1, spacing 12, padding 16. Compact
    /// (NativeForm.Notice, banners): Body2, spacing 8, padding 8.
    /// </summary>
    internal Surface InlineMessage(string key, string message, NativeMessageKind kind,
        Func<string, string> localized, bool compact = false, bool icon = true)
        => Alert(key, message, kind, compact, inline: true, localized, icon: icon);

    // On macOS the xmark layout box is 17x15 pt; the released .toast .btn-close is about 21x21 pt
    // (review 0a178803). iOS keeps the 22.3x21 pt symbol box.
    private static Element ToastCloseFrame(Element symbol) => OperatingSystem.IsMacOS()
        ? symbol.Frame(minWidth: 21, minHeight: 21)
        : symbol;

    /// <summary>
    /// Source SourceUiMessages.MessageToast drawn in the page flow (RecentLookupsView): the kind's
    /// icon, text and a plain close button on the compact success or info alert surface, with the
    /// toast shadow. It has no timer; it stays until the learner closes it or the screen replaces it.
    /// The caller posts <see cref="ToastAnnouncement"/> from an element that is on screen before the
    /// toast, because the runtime announces only on a change of the request.
    /// </summary>
    internal Surface InlineToast(string key, NativeMessage toast, Action dismiss)
    {
        var surfaceKind = toast.Kind == NativeMessageKind.Success
            ? NativeMessageKind.Success : NativeMessageKind.Info;
        var (fill, ink, border) = AlertColors(surfaceKind);
        var line = MessageRow(key, toast.Format(NextApplicationController.Text), toast.Kind, compact: true,
            NextApplicationController.Text, ink, flexible: true);
        var close = new ActionButton(NativeMessageAccess.ToastDismiss)
        {
            Style = "plain",
            AccessibilityText = NextApplicationController.Text("Common_Close"),
            Action = dismiss,
            // The released bridge gives a button label .contentShape(Rectangle()) (SwiftUINode.swift:2368),
            // so Close is the symbol's layout box, 22.3x21 pt, not the 17x17 pt glyph (review-be736ea5 L2).
            Children = [ToastCloseFrame(new AppSymbol(NativeMessageAccess.ToastDismiss + ".symbol")
            {
                // Source Views.Image("xmark") takes the alert's foreground colour.
                Name = "xmark", ImageScale = SourceImageScale, ColorLight = ink.Light, ColorDark = ink.Dark,
            }).ContentShape(Shape.Rectangle)],
        };
        return new Surface(key)
        {
            Axis = "horizontal",
            Spacing = 8,
            FlexibleWidth = true,
            FrameAlignment = "leading",
            PaddingTop = 8,
            PaddingBottom = 8,
            PaddingLeading = 16,
            PaddingTrailing = 16,
            CornerRadius = appearance.BootstrapRadius,
            FillLight = fill.Light,
            FillDark = fill.Dark,
            BorderLight = border.Light,
            BorderDark = border.Dark,
            BorderWidth = 1,
            ShadowColorLight = "#000000",
            ShadowColorDark = "#000000",
            ShadowRadius = 12,
            ShadowOpacity = 0.18,
            ShadowY = 4,
            Children = [line, close],
        };
    }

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
        double spacing = 6, bool centered = false)
    {
        var (fill, _, border) = AlertColors(kind);
        var vertical = compact ? 8 : 16;
        return new Surface(key)
        {
            Spacing = spacing,
            FlexibleWidth = true,
            FrameAlignment = centered ? "center" : "leading",
            Alignment = centered ? "center" : "leading",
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

    /// <summary>Source toast .WithAccessibilityAnnouncement($"{KindLabel}: {body}").</summary>
    internal static string ToastAnnouncement(NativeMessage toast) =>
        KindLabel(toast.Kind) + ": " + toast.Format(NextApplicationController.Text);

    /// <summary>Source SourceUiMessages.KindLabel: the spoken name of a message kind.</summary>
    internal static string KindLabel(NativeMessageKind kind) => NextApplicationController.Text(kind switch
    {
        NativeMessageKind.Success => "Common_Success",
        NativeMessageKind.Info => "NativeMessage_Information",
        NativeMessageKind.Warning => "NativeMessage_Warning",
        _ => "Common_Error",
    });

    /// <summary>
    /// Source SourceUiMessages.Row: the kind's icon and the text in <paramref name="ink"/>, the alert
    /// text colour of the surface the row is drawn on.
    /// </summary>
    private Surface MessageRow(string key, string message, NativeMessageKind kind, bool compact,
        Func<string, string>? localized, SourceColorPair ink, bool flexible = false)
    {
        var (symbol, label) = kind switch
        {
            NativeMessageKind.Success => ("checkmark.circle.fill", "Common_Success"),
            NativeMessageKind.Info => ("info.circle.fill", "NativeMessage_Information"),
            NativeMessageKind.Warning => ("exclamationmark.triangle.fill", "NativeMessage_Warning"),
            _ => ("xmark.octagon.fill", "Common_Error"),
        };
        return new Surface(key + ".row")
        {
            Axis = "horizontal",
            Spacing = compact ? 8 : 12,
            Alignment = "center",
            FlexibleWidth = flexible,
            Children =
            [
                new AppSymbol(key + ".icon")
                {
                    Name = symbol,
                    ColorLight = ink.Light,
                    ColorDark = ink.Dark,
                    // Source SourceUiMessages.Row: the icon is a Views.Image (large image scale).
                    ImageScale = SourceImageScale,
                    AccessibilityText = localized?.Invoke(label) ?? string.Empty,
                },
                Text(key + ".text", message, compact ? SourceTextRole.Body2 : SourceTextRole.Body1,
                    color: ink),
            ],
        };
    }

    private Surface Alert(string key, string message, NativeMessageKind kind, bool compact, bool inline,
        Func<string, string>? localized = null, SourceTextRole textRole = SourceTextRole.Body1, bool icon = true)
    {
        var (fill, text, border) = AlertColors(kind);
        var vertical = compact ? 8 : 16;
        Element content = inline && icon
            ? MessageRow(key, message, kind, compact, localized, text)
            : Text(key + ".text", message, inline && compact ? SourceTextRole.Body2 : textRole, color: text);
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
        double minHeight = SourceUiLayout.MinimumTouchHeight, bool fixedWidth = false, int lineLimit = 0,
        string imageScale = "", double? iconSpacing = null, double layoutPriority = 0)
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
            ImageScale = imageScale,
            IconSpacing = iconSpacing,
            AccessibilityText = accessibilityText,
            AccessibilitySelected = selected,
            Style = "bootstrap",
            IsEnabled = enabled,
            Action = action,
            FlexibleWidth = fullWidth,
            FixedWidth = fixedWidth,
            LayoutPriority = layoutPriority,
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
            // Source SourceUiStyle.TextScale: the role size at the app and system text size.
            FontSize = metrics.Size * TextScale,
            FontWeight = appearance.FontWeight(metrics.Weight),
            FontName = appearance.FontPostScriptName(metrics.Weight) ?? string.Empty,
            LineHeight = metrics.LineHeight,
        };
    }

    /// <summary>
    /// Source SourceUiStyle.Input, TextInput and ComposerField line height
    /// (SourceUiTypography Input role, SourceUiStyle.cs:536-537,566-567).
    /// </summary>
    internal const double InputLineHeight = 1.5;

    /// <summary>
    /// Source NativeForm.Editor: a TextEditor at least <paramref name="rows"/> lines of the input
    /// font high, named <paramref name="label"/>, with the optional placeholder in the tertiary colour.
    /// The released iOS NativeForm.Editor (NativeForm.cs:67-80) keeps the inherited font and line
    /// height; <paramref name="inputTypography"/> draws the text in the Input role's face, size and
    /// line height instead, as a released web textarea (Input role 14 px x 1.5).
    /// </summary>
    internal TextEditor Editor(string key, string label, string value, Action<string> changed,
        bool enabled = true, int rows = 3, string placeholder = "", bool inputTypography = false)
    {
        var font = SourceUiTypography.InputAtTextScale(viewportWidth, appearance.Selection.FontScale,
            dynamicType, appearance.Selection.ThemeId);
        var size = font.Size;
        // Released NativeForm.Editor MinHeight (NativeForm.cs:59-64) has no Dynamic Type factor.
        var frame = SourceUiTypography.For(SourceTextRole.Input, viewportWidth,
            appearance.Selection.FontScale, appearance.Selection.ThemeId);
        var editor = new TextEditor(key)
        {
            LineHeight = inputTypography ? font.LineHeight : 0,
            AccessibilityText = label,
            Placeholder = placeholder,
            Value = value,
            IsEnabled = enabled,
            Changed = changed,
            MinHeight = rows * frame.Size * frame.LineHeight,
            // Source WithTextEditorScrollBackgroundHidden: the row surface shows through.
            HidesBackground = true,
            PlaceholderColorLight = AppColors.Tertiary.Light,
            PlaceholderColorDark = AppColors.Tertiary.Dark,
        };
        return inputTypography
            ? editor.Font(AppFont.Face(appearance.FontPostScriptName(font.Weight) ?? string.Empty,
                size, appearance.FontWeight(font.Weight)))
            : editor;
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
        PlaceholderColorLight = AppColors.Tertiary.Light,
        PlaceholderColorDark = AppColors.Tertiary.Dark,
    };

    internal const double ReleasedFormControlHeight = 35;

    /// <summary>
    /// Source SourceUiStyle.Input box: padding 8/12 on the body background, the theme radius, a
    /// 1-point border and the minimum touch height. <paramref name="compact"/> is the released
    /// Bootstrap .form-control: padding 6/12 and a 21 px line, 35 px high (ac92b130 review L2).
    /// </summary>
    internal Surface InputBox(string key, Element field, bool compact = false) => new(key)
    {
        FlexibleWidth = true,
        MinHeight = compact ? ReleasedFormControlHeight : SourceUiLayout.MinimumTouchHeight,
        PaddingTop = compact ? 6 : 8,
        PaddingBottom = compact ? 6 : 8,
        PaddingLeading = 12,
        PaddingTrailing = 12,
        CornerRadius = appearance.BootstrapRadius,
        FillLight = appearance.BodyBackground.Light,
        FillDark = appearance.BodyBackground.Dark,
        BorderLight = AppColors.Border.Light,
        BorderDark = AppColors.Border.Dark,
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
    /// tinted Primary with an OnPrimary label. Disabled, it keeps the system's dimmed label.
    /// NativeForm.Destructive (NativeForm.cs:161-167) is the same with a Danger tint and destructive role.
    /// </summary>
    internal static ActionButton Prominent(string key, string title, bool enabled, Action action,
        SourceColorPair? tint = null, string role = "") => new(key)
    {
        Title = title,
        Role = role,
        Style = "borderedProminent",
        TintLight = (tint ?? AppColors.Primary).Light,
        TintDark = (tint ?? AppColors.Primary).Dark,
        ForegroundLight = AppColors.OnPrimary.Light,
        ForegroundDark = AppColors.OnPrimary.Dark,
        IsEnabled = enabled,
        Action = action,
    };

    /// <summary>
    /// An auth page submit button. The released macOS app is the Blazor auth pages, whose submit is a
    /// full-width Bootstrap .btn-primary (white label on #0D6EFD, 0.65 opacity when disabled); the
    /// theme Primary with OnPrimary ink reads as disabled there. iOS keeps <paramref name="ios"/>.
    /// </summary>
    internal ActionButton AuthSubmit(string key, string title, bool enabled, Action action,
        Func<ActionButton> ios) => OperatingSystem.IsMacOS()
            ? Button(key, title, action, NextButtonRole.Login, enabled, fullWidth: true)
            : ios();

    /// <summary>The image scale of a source Views.Image: the old bridge draws it large at the body font.</summary>
    internal const string SourceImageScale = "large";

    internal static AppSymbol Glyph(string key, string name, SourceColorPair? role = null,
        double size = 0, string imageScale = "") => new(key)
    {
        Name = name,
        ColorLight = (role ?? AppColors.Primary).Light,
        ColorDark = (role ?? AppColors.Primary).Dark,
        Size = size,
        ImageScale = imageScale,
    };

    /// <summary>
    /// Source SourceUiStyle.Progress (SourceUiStyle.cs:590-597) on Views.Progress(value, total,
    /// height, name): a drawn bar of the source height, Success for a completion bar else Primary,
    /// on the ProgressTrack track (SourceUiAppearance.cs:69).
    /// </summary>
    internal static Progress Bar(string key, double value, double total, double height,
        bool completion, string name)
    {
        var tint = completion ? AppColors.Success : AppColors.Primary;
        return new(key)
        {
            Title = name,
            AccessibilityText = name,
            Value = value,
            Total = total,
            Height = height,
            TintLight = tint.Light,
            TintDark = tint.Dark,
            TrackLight = AppColors.Track.Light,
            TrackDark = AppColors.Track.Dark,
        };
    }

    /// <summary>The palette role of a text tone, for tinting a symbol like its text.</summary>
    internal static SourceColorPair RoleOf(NextTextTone tone) => tone switch
    {
        NextTextTone.Secondary => AppColors.Secondary,
        NextTextTone.Tertiary => AppColors.Tertiary,
        NextTextTone.Primary => AppColors.Primary,
        NextTextTone.OnPrimary => AppColors.OnPrimary,
        NextTextTone.Success => AppColors.Success,
        NextTextTone.Danger => AppColors.Danger,
        NextTextTone.Warning => AppColors.Warning,
        _ => AppColors.Text,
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
    /// The newest toast over the page, with its kind icon and text and a close button. The Toast
    /// stays mounted so the page keeps its identity. iOS follows the released
    /// SourceUiMessages.MessageToast: over the top, the success or info alert surface at the theme
    /// radius, inset by the page gutter. macOS follows the released ToastContainer.razor: the
    /// elevated surface with the body ink and a 4 pt kind bar, 350 pt wide (Bootstrap
    /// --bs-toast-max-width) at the bottom trailing corner, 1rem from the edges.
    /// </summary>
    internal Element MessageToast(string key, NativeMessage? toast, Action<long> dismissed, Element page,
        Action<string>? dismissReason = null)
    {
        var kind = toast?.Kind ?? NativeMessageKind.Info;
        var mac = OperatingSystem.IsMacOS();
        var success = kind == NativeMessageKind.Success;
        var fill = mac ? appearance.ElevatedSurface : success ? appearance.SuccessAlertFill : appearance.InfoAlertFill;
        var ink = mac ? appearance.Text : success ? appearance.SuccessAlertText : appearance.InfoAlertText;
        // Released border-start border-4 border-{kind}; the app themes set --bs-info to the primary color.
        SourceColorPair? accent = !mac ? null : kind switch
        {
            NativeMessageKind.Success => appearance.Success,
            NativeMessageKind.Warning => appearance.Warning,
            NativeMessageKind.Info => appearance.Primary,
            _ => appearance.Danger,
        };
        var id = toast?.Id ?? 0;
        return new AppToast(key)
        {
            ToastId = id,
            MessageTappable = dismissReason is not null,
            Message = toast?.Format(NextApplicationController.Text) ?? string.Empty,
            // Released iOS SourceUiMessages.cs:25-31 and web ToastContainer.razor:53-60 icons by kind.
            Symbol = kind switch
            {
                NativeMessageKind.Success => "checkmark.circle.fill",
                NativeMessageKind.Info => "info.circle.fill",
                NativeMessageKind.Warning => "exclamationmark.triangle.fill",
                _ => mac ? "xmark.circle.fill" : "xmark.octagon.fill",
            },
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
            HorizontalPadding = mac ? 16 : SourceUiLayout.PageGutter(viewportWidth),
            Placement = mac ? Alignment.BottomTrailing : Alignment.Top,
            MaxBannerWidth = mac ? 350 : 0,
            BottomInset = mac ? 16 : 0,
            AccentLight = accent?.Light ?? string.Empty,
            AccentDark = accent?.Dark ?? string.Empty,
            IsPresented = toast is not null,
            Duration = NativeToastScheduler.DefaultDuration.TotalSeconds,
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
