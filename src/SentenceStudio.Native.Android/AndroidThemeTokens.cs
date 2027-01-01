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
    /// The primary as text, an icon or a line. Moeum's is a darker orange in light mode; every other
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
        // Moeum has a colour for each of these, and what is selected is its button colour.
        var moeum = id == "moeum";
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
            moeum ? colors.DangerAlert.Fill : darkSurface ? "#401C27" : "#FFF0EF",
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
            Track = moeum ? colors.Border : Blend(colors.Primary, colors.Body, SelectedContainerOpacity),
            SelectedLabel = moeum ? colors.Text : colors.Status.Success,
            SelectedIcon = moeum ? colors.OnPrimary : colors.Primary,
        };
    }

    internal static string Blend(string foreground, string background, double opacity) =>
        NativeThemeColorTable.Blend(foreground, background, opacity);
}
