using AndroidX.Compose;
using ComposeMaterialTheme = AndroidX.Compose.MaterialTheme;

namespace SentenceStudio.Native.Android;

/// <summary>
/// The faces of a theme that has its own: Moeum's Instrument Sans for text and Bricolage Grotesque for
/// large headings and numbers (Resources/font; provenance in the iOS head's font-provenance.json). They
/// have no Hangul, which Android takes from the system's font. Every other theme keeps the system's.
/// </summary>
internal static class AndroidThemeFonts
{
    private static FontFamily? s_text;
    private static FontFamily? s_heading;
    private static AndroidX.Compose.Material3.Typography? s_typography;

    private static FontFamily InstrumentSans => s_text ??= FontFamily.FromFonts(
        Font.Resource(Resource.Font.instrument_sans_regular),
        Font.Resource(Resource.Font.instrument_sans_medium, FontWeight.Medium),
        Font.Resource(Resource.Font.instrument_sans_semibold, FontWeight.SemiBold),
        Font.Resource(Resource.Font.instrument_sans_bold, FontWeight.Bold));

    private static FontFamily BricolageGrotesque => s_heading ??= FontFamily.FromFonts(
        Font.Resource(Resource.Font.bricolage_grotesque_extrabold, FontWeight.ExtraBold));

    internal static FontFamily? Heading(string? themeId) => themeId == "moeum" ? BricolageGrotesque : null;

    /// <summary>Material 3's own sizes in the theme's faces, without Roboto's letter spacing; null leaves Material's typography.</summary>
    internal static AndroidX.Compose.Material3.Typography? Typography(string? themeId) =>
        themeId != "moeum" ? null : s_typography ??= ComposeMaterialTheme.BuildTypography(
            displayLarge: Large(57, 64), displayMedium: Large(45, 52), displaySmall: Large(36, 44),
            headlineLarge: Large(32, 40), headlineMedium: Large(28, 36), headlineSmall: Large(24, 32),
            titleLarge: Large(22, 28),
            titleMedium: Text(16, 24, FontWeight.Medium), titleSmall: Text(14, 20, FontWeight.Medium),
            bodyLarge: Text(16, 24), bodyMedium: Text(14, 20), bodySmall: Text(12, 16),
            labelLarge: Text(14, 20, FontWeight.Medium), labelMedium: Text(12, 16, FontWeight.Medium),
            labelSmall: Text(11, 16, FontWeight.Medium));

    private static TextStyle Large(float size, float line) => new()
    {
        FontFamily = BricolageGrotesque, FontWeight = FontWeight.ExtraBold,
        FontSize = new Sp(size), LineHeight = new Sp(line), LetterSpacing = new Sp(0),
    };

    private static TextStyle Text(float size, float line, FontWeight? weight = null) => new()
    {
        FontFamily = InstrumentSans, FontWeight = weight ?? FontWeight.Normal,
        FontSize = new Sp(size), LineHeight = new Sp(line), LetterSpacing = new Sp(0),
    };
}
