using SentenceStudio.Contracts.Theme;
using SentenceStudio.Services;

namespace SentenceStudio.Native.Features.Settings;

/// <summary>One Bootstrap alert variant (fill, text and border) for one theme and mode.</summary>
internal sealed record NativeThemeAlertColors(string Fill, string Text, string Border);

/// <summary>
/// <c>--bs-success</c>, <c>--bs-danger</c> and <c>--bs-warning</c>, each with the text on a fill of it
/// (<c>--ss-on-success</c>, <c>--ss-on-danger</c>, <c>--ss-on-warning</c>).
/// </summary>
internal sealed record NativeThemeStatusColors(
    string Success, string OnSuccess, string Danger, string OnDanger, string Warning, string OnWarning);

/// <summary>The colour of each place a word came from (<c>--ss-source-*</c>); a word not sorted takes the quiet text.</summary>
internal sealed record NativeSourceColors(
    string Drama, string Reading, string Class, string Audio, string App, string List, string Unsorted)
{
    /// <summary>The colour of a source (<see cref="WordSources"/>); null is not sorted.</summary>
    internal string Of(string? source) => source switch
    {
        WordSources.Drama => Drama,
        WordSources.Reading => Reading,
        WordSources.Class => Class,
        WordSources.Audio => Audio,
        WordSources.App => App,
        WordSources.List => List,
        _ => Unsorted,
    };
}

/// <summary>
/// The web app's exact colours for one theme in one mode, as plain hex strings
/// (no platform UI types), so the iOS and Android heads read the same values.
/// </summary>
/// <param name="Primary"><c>--bs-primary</c>.</param>
/// <param name="Accent"><c>--ss-accent</c> (custom themes) or the catalogue accent.</param>
/// <param name="Secondary"><c>--bs-secondary</c>.</param>
/// <param name="Body"><c>--bs-body-bg</c>, the page surface.</param>
/// <param name="Text"><c>--bs-body-color</c>.</param>
/// <param name="SecondaryText"><c>--bs-secondary-color</c> (Bootswatch: body colour at 75% over the page).</param>
/// <param name="TertiaryText"><c>--bs-tertiary-color</c> (Bootswatch: body colour at 50% over the page).</param>
/// <param name="SecondarySurface"><c>--bs-secondary-bg</c>.</param>
/// <param name="CardSurface"><c>--bs-tertiary-bg</c>.</param>
/// <param name="Border"><c>--bs-border-color</c>.</param>
/// <param name="ElevatedSurface"><c>--ss-surface-elevated</c> (Bootswatch: <c>--bs-secondary-bg</c>).</param>
/// <param name="OnPrimary"><c>--ss-on-primary</c> (Bootswatch: the compiled <c>.btn-primary</c> colour).</param>
/// <param name="PrimaryText"><c>--ss-primary-text</c>: the primary used as text, symbols and tints
/// (Bootswatch: <c>--bs-primary-text-emphasis</c>; the custom themes: their primary; Moeum: a darker
/// orange in light mode).</param>
/// <param name="Status">What is right, wrong or needs care, and the text on a fill of each.</param>
/// <param name="TileSurface"><c>--ss-surface-tile</c>: a tile on a card (Study's activities).</param>
internal sealed record NativeThemeColors(
    string Primary, string Accent, string Secondary, string Body,
    string Text, string SecondaryText, string TertiaryText,
    string SecondarySurface, string CardSurface, string Border,
    string ElevatedSurface, string OnPrimary, string PrimaryText,
    NativeThemeStatusColors Status, string TileSurface,
    NativeThemeAlertColors SuccessAlert, NativeThemeAlertColors DangerAlert,
    NativeThemeAlertColors InfoAlert, NativeThemeAlertColors WarningAlert)
{
    /// <summary>
    /// True when the page is darker than its text. Bootswatch Slate and Vapor keep a
    /// dark page in light mode, so the page, not the selected mode, decides this.
    /// </summary>
    internal bool IsDarkSurface =>
        SrgbColor.Parse(Body).RelativeLuminance < SrgbColor.Parse(Text).RelativeLuminance;
}

/// <summary>
/// Exact web colours for every theme, light and dark. Custom themes come from the
/// pinned <c>src/SentenceStudio.UI/wwwroot/css/app.css</c> blocks
/// <c>[data-ss-theme=...][data-bs-theme=light|dark]</c>; Bootswatch themes from
/// <c>wwwroot/css/themes/{flatly,sketchy,slate,vapor,brite}.min.css</c> (5.3.8)
/// <c>:root</c> and <c>[data-bs-theme=dark]</c> variables. Brand primary, accent and
/// page surface come from <see cref="ThemeCatalog"/>, which mirrors the same CSS.
/// <c>NativeThemeColorTableTests</c> compares every value with the CSS files.
/// </summary>
internal static class NativeThemeColorTable
{
    /// <summary>
    /// <c>--bs-success</c> and <c>--bs-warning</c> of every theme but Moeum, in both modes, and the
    /// encoding badge tints.
    /// </summary>
    internal const string SuccessHex = "#12B886";
    internal const string WarningHex = "#FFC233";

    /// <summary>The colours for <paramref name="themeId"/>; throws for an id not in the catalogue.</summary>
    internal static NativeThemeColors For(string themeId, bool dark)
    {
        var theme = ThemeCatalog.Get(themeId);
        var brand = theme.PaletteFor(dark ? ThemeMode.Dark : ThemeMode.Light);
        var css = Css(theme.Id, dark);
        var alerts = Alerts(theme.Id, dark);
        return new(brand.Primary.Hex, brand.Accent.Hex, Secondary(theme.Id, dark),
            brand.Surface.Hex, css.Text, css.SecondaryText, css.TertiaryText,
            css.SecondarySurface, css.CardSurface, css.Border, css.ElevatedSurface,
            css.OnPrimary, PrimaryText(theme.Id, dark, brand.Primary.Hex), Status(theme.Id, dark),
            Tile(theme.Id, dark, css.ElevatedSurface), alerts.Success, alerts.Danger, alerts.Info,
            WarningAlert(theme.Id, dark));
    }

    /// <summary>Opaque <paramref name="foreground"/> at <paramref name="opacity"/> over <paramref name="background"/>.</summary>
    internal static string Blend(string foreground, string background, double opacity)
    {
        var fg = SrgbColor.Parse(foreground);
        var bg = SrgbColor.Parse(background);
        static int Channel(byte front, byte back, double alpha) =>
            (int)Math.Round(front * alpha + back * (1 - alpha));
        return $"#{Channel(fg.R, bg.R, opacity):X2}"
            + $"{Channel(fg.G, bg.G, opacity):X2}"
            + $"{Channel(fg.B, bg.B, opacity):X2}";
    }

    /// <summary>The source colours: one light and one dark set for every theme. Other apps and word lists share the design's fifth.</summary>
    internal static NativeSourceColors Sources(string themeId, bool dark) => dark
        ? new("#FF7F4D", "#FF9FC6", "#FFD23F", "#46C9AE", "#86AEFF", "#86AEFF", For(themeId, dark).SecondaryText)
        : new("#E0531D", "#CF3F79", "#A87000", "#0B8573", "#3A69CF", "#3A69CF", For(themeId, dark).SecondaryText);

    private static NativeThemeStatusColors Status(string theme, bool dark) => (theme, dark) switch
    {
        ("moeum", false) => new("#0B6B43", "#FFFFFF", "#B5173A", "#FFFFFF", "#B07000", "#000000"),
        ("moeum", true) => new("#6FDDA6", "#2A0F05", "#FF7488", "#2A0F05", "#FFC94D", "#2A0F05"),
        _ => new(SuccessHex, "#FFFFFF", "#E13B30", "#FFFFFF", WarningHex, "#212529")
    };

    // --ss-surface-tile: only Moeum's light tiles are another colour than its raised cards.
    private static string Tile(string theme, bool dark, string elevated) =>
        theme == "moeum" && !dark ? "#FFF9F3" : elevated;

    private sealed record CssRoles(
        string Text, string SecondaryText, string TertiaryText, string SecondarySurface,
        string CardSurface, string Border, string ElevatedSurface, string OnPrimary);

    // --bs-secondary. The Bootswatch value is the same in both modes.
    private static string Secondary(string theme, bool dark) => theme switch
    {
        "seoul-pop" => dark ? "#21D6A4" : "#12B886",
        "ocean" => dark ? "#2DD4BF" : "#06B6D4",
        "forest" => dark ? "#FBBF24" : "#F59E0B",
        "sunset" => dark ? "#F472B6" : "#DB2777",
        "monochrome" => dark ? "#9CA3AF" : "#6B7280",
        "moeum" => dark ? "#A06F57" : "#8F5F49",
        "flatly" => "#95A5A6",
        "sketchy" => "#555555",
        "slate" => "#7A8288",
        "vapor" => "#EA39B8",
        "brite" => "#FFFFFF",
        _ => throw new ArgumentOutOfRangeException(nameof(theme), theme,
            "The theme colour table has no secondary colour for this theme.")
    };

    // --ss-primary-text (app.css): the theme's own colour for primary text, never a substitute.
    // Bootswatch: the stylesheet's --bs-primary-text-emphasis; the custom themes: their primary.
    private static string PrimaryText(string theme, bool dark, string primary) => (theme, dark) switch
    {
        ("flatly", false) => "#121920",
        ("flatly", true) => "#808B96",
        ("sketchy", false) => "#141414",
        ("sketchy", true) => "#858585",
        ("slate", false) => "#17191B",
        ("slate", true) => "#898C8F",
        ("vapor", false) => "#2C1A4D",
        ("vapor", true) => "#A98EDA",
        ("brite", false) => "#415B16",
        ("brite", true) => "#C7EF86",
        ("moeum", false) => "#B23A0A",
        _ => primary
    };

    // Order: text, secondary text, tertiary text, secondary bg, card (tertiary bg),
    // border, elevated, on-primary.
    private static CssRoles Css(string theme, bool dark) => (theme, dark) switch
    {
        ("seoul-pop", false) => new("#0B0D12", "#394150", "#7A8699", "#FFFFFF",
            "#EEF1FF", "#D6DAF0", "#FCFDFF", "#FFFFFF"),
        ("seoul-pop", true) => new("#F8FAFF", "#C6D0E7", "#93A3C7", "#0C1222",
            "#121B33", "#263457", "#1A2545", "#081022"),
        ("ocean", false) => new("#0F172A", "#475569", "#94A3B8", "#FFFFFF",
            "#E0F2FE", "#BAE6FD", "#FCFEFF", "#FFFFFF"),
        ("ocean", true) => new("#F0F9FF", "#BAE6FD", "#7DD3FC", "#164E63",
            "#155E75", "#0E7490", "#1E3A4A", "#082F49"),
        ("forest", false) => new("#1C2B1F", "#4B5563", "#9CA3AF", "#FFFFFF",
            "#DCFCE7", "#BBF7D0", "#FDFFFE", "#FFFFFF"),
        ("forest", true) => new("#F0FDF4", "#BBF7D0", "#86EFAC", "#14532D",
            "#166534", "#15803D", "#1E3D29", "#052E16"),
        ("sunset", false) => new("#1C1917", "#57534E", "#A8A29E", "#FFFFFF",
            "#FFEDD5", "#FED7AA", "#FFFBFA", "#FFFFFF"),
        ("sunset", true) => new("#FFF7ED", "#FED7AA", "#FDBA74", "#431407",
            "#7C2D12", "#C2410C", "#52251A", "#431407"),
        ("monochrome", false) => new("#111827", "#4B5563", "#9CA3AF", "#F9FAFB",
            "#F3F4F6", "#E5E7EB", "#FEFEFE", "#FFFFFF"),
        ("monochrome", true) => new("#F9FAFB", "#D1D5DB", "#9CA3AF", "#1F2937",
            "#374151", "#4B5563", "#2D3748", "#111827"),
        ("moeum", false) => new("#2A0F05", "#6E4837", "#7C5946", "#FFF4EA",
            "#FFEADB", "#D9B39D", "#FFDDC6", "#2A0F05"),
        ("moeum", true) => new("#FFF3E8", "#DDBCAA", "#B8937F", "#2A1107",
            "#34170B", "#6B4130", "#43200F", "#2A0F05"),
        ("flatly", false) => Bootswatch("#FFFFFF", "#212529", "#ECF0F1", "#F8F9FA", "#DEE2E6", "#FFFFFF"),
        ("flatly", true) => Bootswatch("#212529", "#DEE2E6", "#343A40", "#2B3035", "#7B8A8B", "#FFFFFF"),
        ("sketchy", false) => Bootswatch("#FFFFFF", "#212529", "#F7F7F9", "#F8F9FA", "#DEE2E6", "#FFFFFF"),
        ("sketchy", true) => Bootswatch("#212529", "#DEE2E6", "#333333", "#2A2C2E", "#555555", "#FFFFFF"),
        ("slate", false) => Bootswatch("#272B30", "#AAAAAA", "#E9ECEF", "#F8F9FA", "#DEE2E6", "#FFFFFF"),
        ("slate", true) => Bootswatch("#272B30", "#DEE2E6", "#3A3F44", "#31353A", "#52575C", "#FFFFFF"),
        ("vapor", false) => Bootswatch("#1A0933", "#32FBE2", "#E9ECEF", "#F8F9FA", "#DEE2E6", "#FFFFFF"),
        ("vapor", true) => Bootswatch("#170229", "#DEE2E6", "#343A40", "#261E35", "#495057", "#FFFFFF"),
        ("brite", false) => Bootswatch("#FFFFFF", "#212529", "#E9ECEF", "#F8F9FA", "#DEE2E6", "#000000"),
        ("brite", true) => Bootswatch("#212529", "#DEE2E6", "#343A40", "#2B3035", "#495057", "#000000"),
        _ => throw new ArgumentOutOfRangeException(nameof(theme), theme,
            "The theme colour table has no CSS mapping for this theme.")
    };

    // Bootstrap 5.3 derives --bs-secondary-color and --bs-tertiary-color as the body
    // colour at 75% and 50% alpha; native paints them opaque over the page. Bootswatch
    // has no --ss-surface-elevated, so elevated surfaces use --bs-secondary-bg.
    private static CssRoles Bootswatch(
        string body, string text, string secondaryBg, string tertiaryBg,
        string border, string onPrimary) =>
        new(text, Blend(text, body, 0.75), Blend(text, body, 0.5),
            secondaryBg, tertiaryBg, border, secondaryBg, onPrimary);

    // Bootstrap's alert variants read the emphasis, subtle-fill and subtle-border tokens
    // of the selected stylesheet: stock Bootstrap 5.3 for the custom themes, each
    // Bootswatch stylesheet otherwise. Order per variant: fill, text, border.
    private static (NativeThemeAlertColors Success, NativeThemeAlertColors Danger,
        NativeThemeAlertColors Info) Alerts(string theme, bool dark) => (theme, dark) switch
    {
        ("seoul-pop" or "ocean" or "forest" or "sunset" or "monochrome", false) =>
            (new("#D1E7DD", "#0A3622", "#A3CFBB"), new("#F8D7DA", "#58151C", "#F1AEB5"),
                new("#CFF4FC", "#055160", "#9EEAF9")),
        ("seoul-pop" or "ocean" or "forest" or "sunset" or "monochrome", true) =>
            (new("#051B11", "#75B798", "#0F5132"), new("#2C0B0E", "#EA868F", "#842029"),
                new("#032830", "#6EDFF6", "#087990")),
        ("moeum", false) =>
            (new("#DDF2E4", "#0A5534", "#9FD4B5"), new("#FDE0E3", "#8A0F2C", "#EDA9B4"),
                new("#E4EEF5", "#1D4866", "#A9C6DA")),
        ("moeum", true) =>
            (new("#0D2A1C", "#8FE6B9", "#2C6B4A"), new("#3D0C16", "#FFB0B8", "#8C2F40"),
                new("#1C2630", "#B5D6EC", "#3B5568")),
        ("flatly", false) =>
            (new("#D1F2EB", "#0A4B3E", "#A3E4D7"), new("#FADBD8", "#5C1E18", "#F5B7B1"),
                new("#D6EAF8", "#153D58", "#AED6F1")),
        ("flatly", true) =>
            (new("#05261F", "#74D7C4", "#0E715E"), new("#2E0F0C", "#F1948A", "#8B2E24"),
                new("#0A1E2C", "#85C1E9", "#1F5B83")),
        ("sketchy", false) =>
            (new("#D4EDDA", "#10431C", "#A9DCB5"), new("#F8D7DA", "#58151C", "#F1AEB5"),
                new("#D1ECF1", "#09414A", "#A2DAE3")),
        ("sketchy", true) =>
            (new("#08210E", "#7ECA8F", "#186429"), new("#2C0B0E", "#EA868F", "#842029"),
                new("#052025", "#74C7D4", "#0E616E")),
        ("slate", false) =>
            (new("#E0F3E0", "#274E27", "#C0E7C0"), new("#FCDFDE", "#5F2624", "#F8BFBD"),
                new("#DEF2F8", "#244D59", "#BDE6F2")),
        ("slate", true) =>
            (new("#142714", "#A1DCA1", "#3B763B"), new("#301312", "#F59F9D", "#8F3937"),
                new("#12262C", "#9DD9EB", "#377385")),
        ("vapor", false) =>
            (new("#D8FCE6", "#186134", "#B1FACD"), new("#FADBDD", "#5B1E22", "#F4B7BB"),
                new("#D1ECFD", "#0B4162", "#A4DAFB")),
        ("vapor", true) =>
            (new("#0C301A", "#8AF7B3", "#24914D"), new("#2E0F11", "#EF9499", "#892E33"),
                new("#052031", "#76C7FA", "#106194")),
        ("brite", false) =>
            (new("#E1F6E9", "#2A543A", "#C3EDD3"), new("#FDE0E0", "#622828", "#FBC1C1"),
                new("#D3F6FB", "#0E545F", "#A7EDF8")),
        ("brite", true) =>
            (new("#152A1D", "#A4E5BD", "#3E7F57"), new("#311414", "#F9A3A3", "#933D3D"),
                new("#072A2F", "#7AE4F4", "#147E8E")),
        _ => throw new ArgumentOutOfRangeException(nameof(theme), theme,
            "The theme colour table has no alert mapping for this theme.")
    };

    // The warning variant of the same alert tokens (--bs-warning-bg-subtle,
    // --bs-warning-text-emphasis, --bs-warning-border-subtle). Sketchy and Vapor keep
    // stock Bootstrap's values. Order: fill, text, border.
    private static NativeThemeAlertColors WarningAlert(string theme, bool dark) => (theme, dark) switch
    {
        ("seoul-pop" or "ocean" or "forest" or "sunset" or "monochrome" or "sketchy" or "vapor", false) =>
            new("#FFF3CD", "#664D03", "#FFE69C"),
        ("seoul-pop" or "ocean" or "forest" or "sunset" or "monochrome" or "sketchy" or "vapor", true) =>
            new("#332701", "#FFDA6A", "#997404"),
        ("moeum", false) => new("#FFF0C7", "#6B4700", "#E6C777"),
        ("moeum", true) => new("#3A2A05", "#FFD978", "#8A6914"),
        ("flatly", false) => new("#FDEBD0", "#613E07", "#FAD7A0"),
        ("flatly", true) => new("#311F04", "#F8C471", "#925E0B"),
        ("slate", false) => new("#FEEACD", "#633B02", "#FCD49B"),
        ("slate", true) => new("#321E01", "#FBBF6A", "#955904"),
        ("brite", false) => new("#FFF4CC", "#665000", "#FFE999"),
        ("brite", true) => new("#332800", "#FFDD66", "#997700"),
        _ => throw new ArgumentOutOfRangeException(nameof(theme), theme,
            "The theme colour table has no warning alert mapping for this theme.")
    };
}
