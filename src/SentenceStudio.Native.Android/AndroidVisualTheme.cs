using System.Runtime.CompilerServices;
using AndroidX.Compose;
using AndroidX.Compose.Material3;
using SentenceStudio.Contracts.Theme;
using SentenceStudio.Native.Features.Settings;
using ComposeMaterialTheme = AndroidX.Compose.MaterialTheme;

namespace SentenceStudio.Native.Android;

internal sealed record AndroidVisualPalette(
    Color Primary,
    Color OnPrimary,
    Color Accent,
    Color Background,
    Color Text,
    Color SecondaryText,
    Color Card,
    Color Elevated,
    Color Border,
    Color Success,
    Color Danger,
    Color DangerSurface,
    Color DangerContainer,
    Color OnDanger,
    Color WarningText,
    Color KnownText)
{
    /// <summary>Theme-tinted fill for a selected segment and the selected tab indicator.</summary>
    internal Color SelectedContainer { get; init; }
    internal Color OnSelectedContainer { get; init; }
    internal Color SelectedIcon { get; init; }
    internal Color SelectedLabel { get; init; }

    /// <summary>The primary as text, an icon or a line; <see cref="Primary"/> is a fill.</summary>
    internal Color PrimaryText { get; init; }
    internal Color OnPrimaryText { get; init; }
    internal Color OnSuccess { get; init; }

    /// <summary>Text on a badge in <see cref="Danger"/>; <see cref="OnDanger"/> is for a destructive button.</summary>
    internal Color OnDangerBadge { get; init; }

    /// <summary>
    /// The part of a slider or a progress bar that is not filled. Material takes the selected
    /// container, which is moeum's orange.
    /// </summary>
    internal Color Track { get; init; }

    /// <summary>A wrong answer; <see cref="Danger"/> is for what deletes or failed.</summary>
    internal Color Wrong { get; init; }
    internal Color WrongSurface { get; init; }

    /// <inheritdoc cref="AndroidThemeTokens.Deep"/>
    internal string Deep { get; init; } = "";

    /// <summary>A button is a capsule with a bold name, as moeum is drawn; in the other themes it is as it was.</summary>
    internal bool HasCapsules { get; init; }

    /// <summary>A tile on a card: the activities on Study.</summary>
    internal Color Tile { get; init; }

    /// <summary>The face of large headings and numbers; null where the theme has none of its own.</summary>
    internal FontFamily? HeadingFont { get; init; }
    internal Color TertiaryText { get; init; }
    internal Color SecondarySurface { get; init; }
    internal Color Secondary { get; init; }

    /// <summary><c>--bs-warning</c>, the iOS head's Warning role.</summary>
    internal Color Warning { get; init; }

    /// <summary>The colours of where a word came from (WordSources).</summary>
    internal required NativeSourceColors Sources { get; init; }

    /// <summary>No text on the page is smaller than this; 0 leaves every size as it is.</summary>
    internal int SmallestText { get; init; }

    internal Sp Sp(float size) => new(Math.Max(size, SmallestText));

    /// <summary>The web app's colours for this theme and mode, as hex (shared with iOS).</summary>
    internal required NativeThemeColors Theme { get; init; }

    internal required AndroidAlertColors SuccessAlert { get; init; }
    internal required AndroidAlertColors InfoAlert { get; init; }
    internal required AndroidAlertColors WarningAlert { get; init; }
    internal required AndroidAlertColors DangerAlert { get; init; }

    /// <summary>The theme's Bootstrap alert colours for a message kind (iOS AppStyle.AlertColors).</summary>
    internal AndroidAlertColors Alert(SentenceStudio.Native.NativeMessageKind kind) => kind switch
    {
        SentenceStudio.Native.NativeMessageKind.Success => SuccessAlert,
        SentenceStudio.Native.NativeMessageKind.Info => InfoAlert,
        SentenceStudio.Native.NativeMessageKind.Warning => WarningAlert,
        _ => DangerAlert,
    };
}

/// <summary>One Bootstrap alert variant as Compose colours: fill, text and border.</summary>
internal sealed record AndroidAlertColors(Color Fill, Color Text, Color Border)
{
    internal static AndroidAlertColors From(NativeThemeAlertColors hex) =>
        new(Color.FromHex(hex.Fill), Color.FromHex(hex.Text), Color.FromHex(hex.Border));
}

internal static class AndroidVisualTheme
{
    internal const int PagePadding = 16;
    internal const int CardPadding = 16;
    internal const int CardRadius = 16;
    internal const int ControlRadius = 10;
    internal const int ControlHeight = 48;
    internal const int CaptionSize = 12;

    /// <summary>The smallest text on Study and in the Library (iOS AppStyle.ReadableText).</summary>
    internal const int ReadableText = 17;

    private static AndroidVisualPalette Create(string themeId, bool dark)
    {
        var tokens = AndroidThemeTokensCatalog.For(themeId, dark);
        var colors = NativeThemeColorTable.For(themeId, dark);
        return new(
            Color.FromHex(tokens.Primary),
            Color.FromHex(tokens.OnPrimary),
            Color.FromHex(tokens.Accent),
            Color.FromHex(tokens.Background),
            Color.FromHex(tokens.Text),
            Color.FromHex(tokens.SecondaryText),
            Color.FromHex(tokens.Card),
            Color.FromHex(tokens.Elevated),
            Color.FromHex(tokens.Border),
            Color.FromHex(colors.Status.Success),
            Color.FromHex(colors.Status.Danger),
            Color.FromHex(tokens.DangerSurface),
            Color.FromHex(AndroidSamCards.DangerContainerHex),
            Color.FromHex(AndroidSamCards.OnDangerHex),
            Color.FromHex(tokens.WarningText),
            Color.FromHex(tokens.KnownText))
        {
            SelectedContainer = Color.FromHex(tokens.SelectedContainer),
            OnSelectedContainer = Color.FromHex(tokens.OnSelectedContainer),
            SelectedLabel = Color.FromHex(tokens.SelectedLabel),
            SelectedIcon = Color.FromHex(tokens.SelectedIcon),
            PrimaryText = Color.FromHex(tokens.PrimaryText),
            OnPrimaryText = Color.FromHex(tokens.OnPrimaryText),
            OnSuccess = Color.FromHex(colors.Status.OnSuccess),
            OnDangerBadge = Color.FromHex(colors.Status.OnDanger),
            Track = Color.FromHex(tokens.Track),
            Wrong = Color.FromHex(tokens.Wrong),
            WrongSurface = Color.FromHex(tokens.WrongSurface),
            Deep = tokens.Deep,
            HasCapsules = themeId == "moeum",
            Tile = Color.FromHex(colors.TileSurface),
            HeadingFont = AndroidThemeFonts.Heading(themeId),
            TertiaryText = Color.FromHex(tokens.TertiaryText),
            SecondarySurface = Color.FromHex(tokens.SecondarySurface),
            Secondary = Color.FromHex(tokens.Secondary),
            Warning = Color.FromHex(colors.Status.Warning),
            Theme = colors,
            Sources = NativeThemeColorTable.Sources(themeId, dark),
            SuccessAlert = AndroidAlertColors.From(colors.SuccessAlert),
            InfoAlert = AndroidAlertColors.From(colors.InfoAlert),
            WarningAlert = AndroidAlertColors.From(colors.WarningAlert),
            DangerAlert = AndroidAlertColors.From(colors.DangerAlert),
        };
    }

    private static readonly Dictionary<(string Theme, bool Dark), AndroidVisualPalette> Palettes = [];
    private static readonly ConditionalWeakTable<AndroidVisualPalette, AndroidVisualPalette> ReadablePalettes = [];

    /// <summary>The same colours for Study and the Library, whose text is never smaller than <see cref="ReadableText"/>.</summary>
    internal static AndroidVisualPalette Readable(AndroidVisualPalette palette) =>
        ReadablePalettes.GetValue(palette, static own => own with { SmallestText = ReadableText });

    /// <summary>The palette for the selected source theme (Settings) and the effective mode.</summary>
    internal static AndroidVisualPalette For(bool dark, string? themeId = null)
    {
        var id = ThemeCatalog.Contains(themeId) ? themeId! : ThemeCatalog.DefaultThemeId;
        lock (Palettes)
        {
            if (!Palettes.TryGetValue((id, dark), out var palette))
                Palettes[(id, dark)] = palette = Create(id, dark);
            return palette;
        }
    }

    /// <summary>Whether what stands on the theme's fill is light, as the clock over it then is too.</summary>
    internal static bool IsDarkUnder(AndroidVisualPalette palette) =>
        SrgbColor.Parse(palette.Theme.OnPrimary).RelativeLuminance > SrgbColor.Parse(palette.Theme.Primary).RelativeLuminance;

    /// <summary>Bootswatch themes keep one page surface in both modes; Material follows the surface.</summary>
    internal static bool UsesDarkScheme(bool dark, string? themeId) =>
        AndroidThemeTokensCatalog.For(themeId, dark).DarkSurface;

    /// <summary>
    /// Material roles from the theme's exact colours. Every container and surface-container
    /// role is set, so no component falls back to Material's baseline purple: segmented
    /// buttons and the navigation-bar indicator read secondaryContainer, the navigation
    /// bar, menus, sheets and dialogs read the surface containers. Primary is the one for text
    /// and lines, which most components draw with it; a filled button takes the fill's own colours
    /// (<c>AndroidSliceShell.Filled</c>).
    /// </summary>
    internal static ColorScheme ColorScheme(bool dark, string? themeId = null)
    {
        var color = For(dark, themeId);
        return UsesDarkScheme(dark, themeId)
            ? ComposeMaterialTheme.DarkColorScheme(
                primary: color.PrimaryText, onPrimary: color.OnPrimaryText,
                primaryContainer: color.SelectedContainer, onPrimaryContainer: color.OnSelectedContainer,
                inversePrimary: color.Primary,
                secondary: color.SelectedLabel,
                secondaryContainer: color.SelectedContainer, onSecondaryContainer: color.OnSelectedContainer,
                tertiary: color.Accent,
                tertiaryContainer: color.SelectedContainer, onTertiaryContainer: color.OnSelectedContainer,
                background: color.Background, onBackground: color.Text,
                surface: color.Background, onSurface: color.Text,
                surfaceVariant: color.Card, onSurfaceVariant: color.SecondaryText,
                surfaceTint: color.PrimaryText,
                inverseSurface: color.Text, inverseOnSurface: color.Background,
                error: color.Danger, onError: color.OnDangerBadge,
                errorContainer: color.DangerSurface, onErrorContainer: color.Text,
                outline: color.Border, outlineVariant: color.Border,
                surfaceBright: color.Elevated,
                surfaceContainer: color.Card, surfaceContainerHigh: color.Elevated,
                surfaceContainerHighest: color.Elevated, surfaceContainerLow: color.Card,
                surfaceContainerLowest: color.Background, surfaceDim: color.Background)
            : ComposeMaterialTheme.LightColorScheme(
                primary: color.PrimaryText, onPrimary: color.OnPrimaryText,
                primaryContainer: color.SelectedContainer, onPrimaryContainer: color.OnSelectedContainer,
                inversePrimary: color.Primary,
                secondary: color.SelectedLabel,
                secondaryContainer: color.SelectedContainer, onSecondaryContainer: color.OnSelectedContainer,
                tertiary: color.Accent,
                tertiaryContainer: color.SelectedContainer, onTertiaryContainer: color.OnSelectedContainer,
                background: color.Background, onBackground: color.Text,
                surface: color.Background, onSurface: color.Text,
                surfaceVariant: color.Card, onSurfaceVariant: color.SecondaryText,
                surfaceTint: color.PrimaryText,
                inverseSurface: color.Text, inverseOnSurface: color.Background,
                error: color.Danger, onError: color.OnDangerBadge,
                errorContainer: color.DangerSurface, onErrorContainer: color.Text,
                outline: color.Border, outlineVariant: color.Border,
                surfaceBright: color.Elevated,
                surfaceContainer: color.Card, surfaceContainerHigh: color.Elevated,
                surfaceContainerHighest: color.Elevated, surfaceContainerLow: color.Card,
                surfaceContainerLowest: color.Background, surfaceDim: color.Background);
    }
}
