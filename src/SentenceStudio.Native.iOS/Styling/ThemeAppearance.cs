using SentenceStudio.Abstractions;
using SentenceStudio.Contracts.Theme;
using SentenceStudio.Native.Features.Settings;
using SentenceStudio.Native.Features.Vocabulary;

namespace SentenceStudio.Native.iOS.Styling;

internal readonly record struct ColorPair(string Light, string Dark);

internal enum ButtonGroupPosition { None, First, Middle, Last }
internal enum ButtonGroupClass { Custom, Outline, Small }

internal readonly record struct ButtonCornerRadii(
    double TopLeftX, double TopLeftY, double TopRightX, double TopRightY,
    double BottomRightX, double BottomRightY, double BottomLeftX, double BottomLeftY);

internal sealed record ModePalette(
    string Text,
    string SecondaryText,
    string TertiaryText,
    string SecondarySurface,
    string CardSurface,
    string Border,
    string ElevatedSurface,
    string OnPrimary);

internal sealed class ThemeAppearance
{
    internal const string PreferenceKey = "AppAppearance";

    private ThemeAppearance(AppearanceSelection selection)
    {
        Selection = selection;
        LightColors = NativeThemeColorTable.For(selection.ThemeId, dark: false);
        DarkColors = NativeThemeColorTable.For(selection.ThemeId, dark: true);
        Light = CssPalette(LightColors);
        Dark = CssPalette(DarkColors);
    }

    internal AppearanceSelection Selection { get; }
    internal ModePalette Light { get; }
    internal ModePalette Dark { get; }
    // The shared web colour table; the same values the Android head reads.
    private NativeThemeColors LightColors { get; }
    private NativeThemeColors DarkColors { get; }

    internal ColorPair BodyBackground => new(
        Selection.Theme.Light.Surface.Hex, Selection.Theme.Dark.Surface.Hex);
    internal ColorPair Primary => new(
        Selection.Theme.Light.Primary.Hex, Selection.Theme.Dark.Primary.Hex);
    /// <summary>
    /// The colour for text, symbols and tints on the card and form-row surfaces: the theme
    /// table's <c>--ss-primary-text</c>. Sketchy's (#333333) and Flatly's (#2C3E50) primary are
    /// dark and nearly vanish on their dark cards; the table gives their --bs-primary-text-emphasis.
    /// Fills (prominent buttons, swipe actions) keep <see cref="Primary"/>.
    /// </summary>
    internal ColorPair PrimaryText => new(LightColors.PrimaryText, DarkColors.PrimaryText);

    /// <summary>The colour of where a word came from (WordSources); null is not sorted.</summary>
    internal ColorPair Source(string? source) => new(
        NativeThemeColorTable.Sources(Selection.ThemeId, dark: false).Of(source),
        NativeThemeColorTable.Sources(Selection.ThemeId, dark: true).Of(source));

    // A swipe action's label is the system's white, so moeum's orange, which takes dark text, is no fill for it.
    internal ColorPair SwipeFill => Selection.ThemeId == "moeum" ? new(PrimaryText.Light, PrimaryText.Light) : Primary;
    internal ColorPair SwipeAccentFill => Selection.ThemeId == "moeum" ? new(Accent.Light, Accent.Light) : Accent;

    internal ColorPair Accent => new(
        Selection.Theme.Light.Accent.Hex, Selection.Theme.Dark.Accent.Hex);
    internal ColorPair Text => Pair(p => p.Text);
    internal ColorPair SecondaryText => Pair(p => p.SecondaryText);
    internal ColorPair TertiaryText => Pair(p => p.TertiaryText);
    internal ColorPair SecondarySurface => Pair(p => p.SecondarySurface);
    internal ColorPair CardSurface => Pair(p => p.CardSurface);
    internal ColorPair ListRowSurface => BodyBackground;
    internal ColorPair PlainCardSurface => Selection.ThemeId == "slate"
        ? new("#32383E", "#32383E") : BodyBackground;
    internal ColorPair PlainCardText => Selection.ThemeId == "vapor"
        ? new("#FFFFFF", "#FFFFFF") : Text;
    internal ColorPair ElevatedSurface => Pair(p => p.ElevatedSurface);
    /// <summary>A tile on a card: the activities on Study.</summary>
    internal ColorPair TileSurface => new(LightColors.TileSurface, DarkColors.TileSurface);
    internal ColorPair Border => Pair(p => p.Border);
    // The Resource Edit border-secondary utility reads --bs-secondary,
    // unlike the source's normal --bs-border-color token.
    internal ColorPair BorderSecondary => new(LightColors.Secondary, DarkColors.Secondary);
    internal ColorPair OnPrimary => Pair(p => p.OnPrimary);
    internal ColorPair ProgressTrack => SecondarySurface;
    // Login's .btn-primary reads the selected Bootstrap stylesheet, not --bs-primary.
    internal ColorPair BootstrapPrimaryFill => Selection.ThemeId switch
    {
        "flatly" => new("#2C3E50", "#2C3E50"),
        "sketchy" => new("#333333", "#F8F9FA"),
        "slate" => new("#3A3F44", "#3A3F44"),
        "vapor" => new("#6F42C1", "#6F42C1"),
        "brite" => new("#A2E436", "#A2E436"),
        "moeum" => Primary,
        _ => new("#0D6EFD", "#0D6EFD")
    };
    internal ColorPair BootstrapPrimaryDisabledFill =>
        Selection.ThemeId == "sketchy"
            ? new("#333333", "#AAAAAA") : BootstrapPrimaryFill;
    internal ColorPair BootstrapPrimaryBorder => Selection.ThemeId switch
    {
        "sketchy" => new("#333333", "#333333"),
        "brite" => new("#000000", "#000000"),
        _ => BootstrapPrimaryFill
    };
    // Brite's .btn:disabled outranks the later plain .btn border override.
    internal ColorPair BootstrapPrimaryDisabledBorder =>
        Selection.ThemeId == "brite" ? BootstrapPrimaryFill : BootstrapPrimaryBorder;
    internal double BootstrapBaseButtonBorderWidth =>
        Selection.ThemeId is "brite" or "sketchy" ? 2 : 1;
    internal double BootstrapPrimaryBorderWidth => BootstrapBaseButtonBorderWidth;
    internal ColorPair BootstrapButtonBorder => Selection.ThemeId == "brite"
        ? new("#000000", "#000000") : Border;
    internal ColorPair BootstrapNeutralDisabledBorder => Selection.ThemeId switch
    {
        "brite" => new("#FFFFFF", "#FFFFFF"),
        "sketchy" => new("#555555", "#555555"),
        _ => BootstrapButtonBorder
    };
    internal ColorPair? BootstrapOutlineSecondaryFill =>
        Selection.ThemeId == "brite"
            ? new("#FFFFFF", "#FFFFFF") : null;
    internal ColorPair BootstrapPrimaryForeground => Selection.ThemeId switch
    {
        "sketchy" => new("#FFFFFF", "#000000"),
        "brite" => new("#000000", "#000000"),
        "moeum" => OnPrimary,
        _ => new("#FFFFFF", "#FFFFFF")
    };
    // app.css overrides outline-success text/border only in dark mode.
    internal ColorPair BootstrapSuccessOutlineBorder => Selection.ThemeId switch
    {
        "flatly" => new("#18BC9C", "#12B886"),
        "sketchy" => new("#28A745", "#12B886"),
        "slate" => new("#62C462", "#12B886"),
        "vapor" => new("#3CF281", "#12B886"),
        "brite" => new("#000000", "#12B886"),
        "moeum" => Success,
        _ => new("#198754", "#12B886")
    };
    internal ColorPair BootstrapSuccessOutlineForeground =>
        Selection.ThemeId switch
        {
            "vapor" => new("#FFFFFF", "#12B886"),
            "brite" => new("#000000", "#12B886"),
            _ => BootstrapSuccessOutlineBorder
        };
    internal ColorPair? BootstrapSuccessOutlineFill =>
        Selection.ThemeId == "brite"
            ? new("#68D391", "#68D391") : null;
    // Vapor's outline rule and Brite/Sketchy's base .btn specify a 2px stroke.
    internal double BootstrapSuccessOutlineBorderWidth =>
        Selection.ThemeId == "vapor" ? 2 : BootstrapBaseButtonBorderWidth;
    internal double BootstrapSmallButtonRadius => Selection.ThemeId switch
    {
        "sketchy" => 15,
        "vapor" => 0.8,
        _ => 4
    };
    internal double BootstrapSmallButtonHorizontalPadding(double viewportWidth) =>
        viewportWidth <= 767.98 ? 16
            : Selection.ThemeId == "brite" ? 12 : 8;
    /// <summary>
    /// Source app.css phone rule (max-width: 767.98px): .btn-sm { min-height: 36px }. Above
    /// that width the source sets none.
    /// </summary>
    internal static double? BootstrapSmallButtonMinimumHeight(double viewportWidth) =>
        viewportWidth <= 767.98 ? 36 : null;
    internal static double BootstrapCustomButtonHorizontalPadding(double viewportWidth) =>
        viewportWidth <= 767.98 ? 16 : 14;
    internal ButtonCornerRadii GroupCorners(
        ButtonGroupClass buttonClass, ButtonGroupPosition position)
    {
        if (position == ButtonGroupPosition.None)
            throw new ArgumentOutOfRangeException(nameof(position));

        var ellipse = Selection.ThemeId == "sketchy"
            && buttonClass is (ButtonGroupClass.Outline or ButtonGroupClass.Small);
        var radius = buttonClass == ButtonGroupClass.Small
            ? BootstrapSmallButtonRadius : BootstrapRadius;
        var first = position == ButtonGroupPosition.First;
        var last = position == ButtonGroupPosition.Last;
        return new(
            first ? (ellipse ? 255 : radius) : 0, first ? (ellipse ? 25 : radius) : 0,
            last ? (ellipse ? 25 : radius) : 0, last ? (ellipse ? 225 : radius) : 0,
            last ? (ellipse ? 225 : radius) : 0, last ? (ellipse ? 25 : radius) : 0,
            first ? (ellipse ? 25 : radius) : 0, first ? (ellipse ? 255 : radius) : 0);
    }
    internal ColorPair BootstrapSecondary => Selection.ThemeId switch
    {
        "flatly" => new("#95A5A6", "#95A5A6"),
        "sketchy" => new("#555555", "#555555"),
        "slate" => new("#7A8288", "#7A8288"),
        "vapor" => new("#EA39B8", "#EA39B8"),
        "brite" => new("#FFFFFF", "#FFFFFF"),
        "moeum" => BorderSecondary,
        _ => new("#6C757D", "#6C757D")
    };
    internal ColorPair OnBootstrapSecondary =>
        Selection.ThemeId == "brite"
            ? new("#000000", "#000000")
            : new("#FFFFFF", "#FFFFFF");
    internal ColorPair InactiveStepDot
    {
        get
        {
            var secondary = BorderSecondary;
            return new(NativeThemeColorTable.Blend(secondary.Light, BodyBackground.Light, 0.3),
                NativeThemeColorTable.Blend(secondary.Dark, BodyBackground.Dark, 0.3));
        }
    }
    internal ColorPair Success => new(LightColors.Status.Success, DarkColors.Status.Success);
    internal ColorPair OnSuccess => new(LightColors.Status.OnSuccess, DarkColors.Status.OnSuccess);
    internal ColorPair Danger => new(LightColors.Status.Danger, DarkColors.Status.Danger);
    /// <summary>A wrong answer. In moeum red is too close to persimmon: a dashed line, a cross and its words say it in the text's colour.</summary>
    internal ColorPair Wrong => Selection.ThemeId == "moeum" ? Text : Danger;
    internal ColorPair OnDanger => new(LightColors.Status.OnDanger, DarkColors.Status.OnDanger);
    /// <summary>
    /// The label of a prominent button in <see cref="Danger"/>. The released themes draw it in OnPrimary;
    /// moeum's reds have a text of their own.
    /// </summary>
    internal ColorPair ProminentDangerText => Selection.ThemeId == "moeum" ? OnDanger : OnPrimary;
    /// <summary>Destructive button fill/label. White on #E13B30 is 4.31:1; #B3261E with white is 6.54:1 in both themes.</summary>
    internal ColorPair DangerButtonFill => new("#B3261E", "#B3261E");
    internal ColorPair DangerButtonText => new("#FFFFFF", "#FFFFFF");
    internal ColorPair Warning => new(LightColors.Status.Warning, DarkColors.Status.Warning);
    /// <summary>Text on a warning fill (the streak and due badges): the web's dark badge text.</summary>
    internal ColorPair OnWarning => new(LightColors.Status.OnWarning, DarkColors.Status.OnWarning);
    internal ColorPair SuccessAlertFill =>
        new(LightColors.SuccessAlert.Fill, DarkColors.SuccessAlert.Fill);
    internal ColorPair SuccessAlertText =>
        new(LightColors.SuccessAlert.Text, DarkColors.SuccessAlert.Text);
    internal ColorPair SuccessAlertBorder =>
        new(LightColors.SuccessAlert.Border, DarkColors.SuccessAlert.Border);
    internal ColorPair DangerAlertFill =>
        new(LightColors.DangerAlert.Fill, DarkColors.DangerAlert.Fill);
    internal ColorPair DangerAlertText =>
        new(LightColors.DangerAlert.Text, DarkColors.DangerAlert.Text);
    internal ColorPair DangerAlertBorder =>
        new(LightColors.DangerAlert.Border, DarkColors.DangerAlert.Border);
    internal ColorPair InfoAlertFill =>
        new(LightColors.InfoAlert.Fill, DarkColors.InfoAlert.Fill);
    internal ColorPair InfoAlertText =>
        new(LightColors.InfoAlert.Text, DarkColors.InfoAlert.Text);
    internal ColorPair InfoAlertBorder =>
        new(LightColors.InfoAlert.Border, DarkColors.InfoAlert.Border);
    internal ColorPair WarningAlertFill =>
        new(LightColors.WarningAlert.Fill, DarkColors.WarningAlert.Fill);
    internal ColorPair WarningAlertText =>
        new(LightColors.WarningAlert.Text, DarkColors.WarningAlert.Text);
    internal ColorPair WarningAlertBorder =>
        new(LightColors.WarningAlert.Border, DarkColors.WarningAlert.Border);
    /// <summary>A button: a capsule in moeum, whatever its height.</summary>
    internal double ButtonRadius => Selection.ThemeId == "moeum" ? 28 : BootstrapRadius;

    internal double BootstrapRadius => Selection.ThemeId switch
    {
        "sketchy" => 25,
        "vapor" => 2.4,
        _ => 6
    };

    internal string? FontPostScriptName(int weight,
        bool sourceHeading = false, bool strongElement = false) =>
        Selection.ThemeId switch
        {
            "flatly" or "vapor" => weight >= 600
                ? "Lato-Bold" : "Lato-Regular",
            "sketchy" when sourceHeading || strongElement => weight >= 600
                ? "CabinSketch-Bold" : "CabinSketch-Regular",
            "sketchy" => "Neucha",
            "moeum" when sourceHeading => "BricolageGrotesque-ExtraBold",
            "moeum" => weight switch
            {
                >= 700 => "InstrumentSans-Bold",
                >= 600 => "InstrumentSans-SemiBold",
                >= 500 => "InstrumentSans-Medium",
                _ => "InstrumentSans-Regular",
            },
            _ => null
        };

    /// <summary>
    /// Whether text takes the theme's heading face. moeum's is for large text: its small headings keep
    /// the text face, and its large numbers take the heading's.
    /// </summary>
    internal bool TakesHeadingFace(TextRole role, bool heading) =>
        Selection.ThemeId != "moeum" ? heading
            : role == TextRole.StatNumber || heading && role is TextRole.Brand or TextRole.LoginHeading
                or TextRole.Display or TextRole.LargeTitle or TextRole.Title1 or TextRole.Title2;

    // The weight to pass with the face FontPostScriptName names. Within a family SwiftUI lets
    // the weight on a named font pick the face, not the name: Lato-Regular under weight 500
    // was drawn in Lato-Bold, and so was a sketchy heading's CabinSketch-Regular (issue 399).
    // The web app draws those in the regular face (its stylesheets load Lato 400 and 700 and
    // Cabin Sketch 400, and CSS gives 400 for a 500 that is not there), so a named face goes
    // with its own weight.
    // Neucha has one face and the system font takes any weight: those keep the role's.
    internal int FontWeight(int weight,
        bool sourceHeading = false, bool strongElement = false) =>
        FontPostScriptName(weight, sourceHeading, strongElement) switch
        {
            "Lato-Regular" or "CabinSketch-Regular" => 400,
            "Lato-Bold" or "CabinSketch-Bold" => 700,
            "BricolageGrotesque-ExtraBold" => 800,
            _ => weight
        };

    internal static ThemeAppearance FromSelection(AppearanceSelection selection) =>
        new(selection);

    internal static ThemeAppearance Save(
        IPreferencesService preferences, AppearanceSelection selection)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        ArgumentNullException.ThrowIfNull(selection);
        preferences.Set(PreferenceKey, selection.ToToken());
        return new(selection);
    }

    // Same read-only token/legacy normalization as DevicePreferencesThemeStore
    // in the original AppLib. Do not write a preference while simply rendering.
    internal static ThemeAppearance Load(IPreferencesService preferences,
        string? controlledPreviewToken = null,
        bool preferStoredPreviewAppearance = false)
    {
        if (preferStoredPreviewAppearance
            && AppearanceSelection.TryParse(
                preferences.Get(PreferenceKey, string.Empty), out var stored))
            return new(stored);

        if (controlledPreviewToken is not null)
        {
            if (!AppearanceSelection.TryParse(controlledPreviewToken,
                    out var previewSelection))
                throw new ArgumentException(
                    "The isolated Debug preview appearance token is invalid.",
                    nameof(controlledPreviewToken));
            return new(previewSelection);
        }

        var token = preferences.Get(PreferenceKey, string.Empty);
        if (AppearanceSelection.TryParse(token, out var selection))
            return new(selection);

        var themeId = preferences.Get("AppTheme", string.Empty);
        var modeToken = preferences.Get("AppThemeMode", string.Empty);
        var fontScale = preferences.Get("AppFontScale", double.NaN);
        if (string.IsNullOrEmpty(themeId) && string.IsNullOrEmpty(modeToken)
            && !double.IsFinite(fontScale))
            return new(AppearanceSelection.Default);

        var theme = ThemeCatalog.Contains(themeId)
            ? themeId : ThemeCatalog.DefaultThemeId;
        var mode = ThemeModeExtensions.TryParse(modeToken, out var parsedMode)
            ? parsedMode : ThemeCatalog.DefaultMode;
        var scale = AppearanceSelection.IsValidFontScale(fontScale)
            ? fontScale : AppearanceSelection.DefaultFontScale;
        return new(new AppearanceSelection(theme, mode, scale));
    }

    private ColorPair Pair(Func<ModePalette, string> color) =>
        new(color(Light), color(Dark));

    private static ModePalette CssPalette(NativeThemeColors colors) =>
        new(colors.Text, colors.SecondaryText, colors.TertiaryText,
            colors.SecondarySurface, colors.CardSurface, colors.Border,
            colors.ElevatedSurface, colors.OnPrimary);
}
