using SentenceStudio.Contracts.Theme;
using SentenceStudio.Native.Features.Settings;

namespace SentenceStudio.Native.Android;

/// <summary>Hex colour roles for one theme and mode (no Compose types, so tests can check them).</summary>
internal sealed record AndroidThemeTokens(
    string Primary, string OnPrimary, string Accent, string Background,
    string Text, string SecondaryText, string Card, string Elevated,
    string Border, string DangerSurface, string WarningText, string KnownText,
    bool DarkSurface)
{
    /// <summary><c>--bs-secondary</c>.</summary>
    internal string Secondary { get; init; } = "";

    /// <summary><c>--bs-tertiary-color</c>.</summary>
    internal string TertiaryText { get; init; } = "";

    /// <summary><c>--bs-secondary-bg</c>.</summary>
    internal string SecondarySurface { get; init; } = "";

    /// <summary>
    /// The primary as text, an icon or a line. moeum's is a darker orange in light mode; every other
    /// theme keeps its primary there.
    /// </summary>
    internal string PrimaryText { get; init; } = "";

    /// <summary>What is drawn on a fill of <see cref="PrimaryText"/>, such as a check mark in its box.</summary>
    internal string OnPrimaryText { get; init; } = "";

    /// <summary>
    /// Fill of a selected segmented button and of the selected navigation-bar
    /// indicator: the theme primary at 20% over the page, so a primary icon or the
    /// body text stays legible on it (Material's default is a fixed purple).
    /// </summary>
    internal string SelectedContainer { get; init; } = "";

    /// <summary>Text on <see cref="SelectedContainer"/>.</summary>
    internal string OnSelectedContainer { get; init; } = "";

    /// <summary>
    /// A wrong answer. In moeum red is too close to its orange: the text's colour, a dashed line and a cross say it. Deleting stays red.
    /// </summary>
    internal string Wrong { get; init; } = "";

    /// <summary>What a wrong answer stands on.</summary>
    internal string WrongSurface { get; init; } = "";

    /// <summary>The darker tone of the first screen's mountain, on the primary: moeum's brick, another theme's between its two.</summary>
    internal string Deep { get; init; } = "";

    /// <summary>The unfilled part of a slider or a progress bar.</summary>
    internal string Track { get; init; } = "";

    /// <summary>The current tab's name, beside its icon.</summary>
    internal string SelectedLabel { get; init; } = "";

    /// <summary>The current tab's icon, on <see cref="SelectedContainer"/>.</summary>
    internal string SelectedIcon { get; init; } = "";
}

/// <summary>
/// Source Settings theme catalogue on Android: the web app's exact colours for all
/// themes in both modes, read from the shared <see cref="NativeThemeColorTable"/>
/// (the same table the iOS head reads). Only the Android-specific danger surface,
/// warning and known-word text roles, which the web has no variable for, are chosen
/// here from whether the page is dark.
/// </summary>
internal static class AndroidThemeTokensCatalog
{
    internal const double SelectedContainerOpacity = 0.2;

    internal static AndroidThemeTokens For(string? themeId, bool dark)
    {
        var id = ThemeCatalog.Contains(themeId) ? themeId! : ThemeCatalog.DefaultThemeId;
        var colors = NativeThemeColorTable.For(id, dark);
        var darkSurface = colors.IsDarkSurface;
        // moeum has a colour for each of these, and what is selected is its button colour.
        var moeum = id == "moeum";
        var dangerSurface = moeum ? colors.DangerAlert.Fill : darkSurface ? "#401C27" : "#FFF0EF";
        var primaryText = moeum ? colors.PrimaryText : colors.Primary;
        return new(
            colors.Primary,
            colors.OnPrimary,
            colors.Accent,
            colors.Body,
            colors.Text,
            colors.SecondaryText,
            colors.CardSurface,
            colors.ElevatedSurface,
            colors.Border,
            dangerSurface,
            moeum ? colors.WarningAlert.Text : darkSurface ? "#FFD77A" : "#855900",
            moeum ? colors.Status.Success : darkSurface ? "#63DCAA" : "#136F52",
            darkSurface)
        {
            Secondary = colors.Secondary,
            TertiaryText = colors.TertiaryText,
            SecondarySurface = colors.SecondarySurface,
            PrimaryText = primaryText,
            OnPrimaryText = primaryText == colors.Primary ? colors.OnPrimary : colors.Body,
            SelectedContainer = moeum ? colors.Primary : Blend(colors.Primary, colors.Body, SelectedContainerOpacity),
            OnSelectedContainer = moeum ? colors.OnPrimary : colors.Text,
            Wrong = moeum ? colors.Text : colors.Status.Danger,
            WrongSurface = moeum ? colors.CardSurface : dangerSurface,
            Deep = moeum ? "#7A1F0B" : Blend(colors.OnPrimary, colors.Primary, 0.55),
            Track = moeum ? colors.Border : Blend(colors.Primary, colors.Body, SelectedContainerOpacity),
            SelectedLabel = moeum ? colors.Text : colors.Status.Success,
            SelectedIcon = moeum ? colors.OnPrimary : colors.Primary,
        };
    }

    internal static string Blend(string foreground, string background, double opacity) =>
        NativeThemeColorTable.Blend(foreground, background, opacity);
}
