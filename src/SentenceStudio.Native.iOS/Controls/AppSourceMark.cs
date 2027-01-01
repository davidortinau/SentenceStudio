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
        double textScale, string name = "")
    {
        var color = appearance.Source(source);
        return new(key)
        {
            Diameter = Diameter * textScale,
            FillLight = known ? color.Light : string.Empty,
            FillDark = known ? color.Dark : string.Empty,
            BorderLight = color.Light,
            BorderDark = color.Dark,
            BorderWidth = known ? 0 : Diameter / 2 * 0.42 * textScale,
            AccessibilityText = name,
            AccessibilityHidden = name.Length == 0,
        };
    }

    /// <summary>A resource's source: a dot beside its name.</summary>
    internal static AppCircle Resource(string key, string? source, ThemeAppearance appearance, double textScale) =>
        Word(key, source, known: true, appearance, textScale);
}
