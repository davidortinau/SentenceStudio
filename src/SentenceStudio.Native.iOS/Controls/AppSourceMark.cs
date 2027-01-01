using SentenceStudio.Native.iOS.Styling;

namespace SentenceStudio.Native.iOS.Controls;

/// <summary>
/// A word in the colour of where it came from: an open ring when it is met, a filled dot when it is
/// Known. Decorative unless it has a name: the row around it says the source and the state.
/// </summary>
internal static class AppSourceMark
{
    private const double Diameter = 14;

    internal static AppCircle Word(string key, string? source, bool known, ThemeAppearance appearance,
        double textScale, string name = "") =>
        Sign(key, appearance.Source(source), known, Diameter * textScale, name);

    /// <summary>The sign for a word in any colour: a ring for met, a dot for known.</summary>
    internal static AppCircle Sign(string key, ColorPair color, bool known, double size, string name = "") => new(key)
    {
        Diameter = size,
        FillLight = known ? color.Light : string.Empty,
        FillDark = known ? color.Dark : string.Empty,
        BorderLight = color.Light,
        BorderDark = color.Dark,
        BorderWidth = known ? 0 : size * 0.21,
        AccessibilityText = name,
        AccessibilityHidden = name.Length == 0,
    };

    /// <summary>A resource's source: a dot beside its name.</summary>
    internal static AppCircle Resource(string key, string? source, ThemeAppearance appearance, double textScale) =>
        Word(key, source, known: true, appearance, textScale);
}
