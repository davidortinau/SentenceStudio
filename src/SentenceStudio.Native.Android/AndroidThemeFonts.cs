using AndroidX.Compose;
using ComposeMaterialTheme = AndroidX.Compose.MaterialTheme;

namespace SentenceStudio.Native.Android;

/// <summary>
/// The faces of a theme that has its own: Moeum's Instrument Sans for text and Bricolage Grotesque for
/// large headings and numbers (Resources/font; provenance in the iOS head's font-provenance.json). They
/// have no Hangul: that is Noto Sans KR at the weight of the text. Every other theme keeps the system's.
/// </summary>
internal static class AndroidThemeFonts
{
    private static FontFamily? s_text;
    private static FontFamily? s_heading;
    private static AndroidX.Compose.Material3.Typography? s_typography;
    private static AndroidX.Compose.Material3.Typography? s_plain;
    private static AndroidX.Compose.Material3.Typography? s_readable;
    private static AndroidX.Compose.Material3.Typography? s_readablePlain;

    private static FontFamily InstrumentSans => s_text ??= AndroidFaceFamily.Of(
        new(400, Resource.Font.instrument_sans_regular, Resource.Font.noto_sans_kr_regular),
        new(500, Resource.Font.instrument_sans_medium, Resource.Font.noto_sans_kr_medium),
        new(600, Resource.Font.instrument_sans_semibold, Resource.Font.noto_sans_kr_semibold),
        new(700, Resource.Font.instrument_sans_bold, Resource.Font.noto_sans_kr_bold));

    private static FontFamily BricolageGrotesque => s_heading ??= AndroidFaceFamily.Of(
        new AndroidFace(800, Resource.Font.bricolage_grotesque_extrabold, Resource.Font.noto_sans_kr_extrabold));

    internal static FontFamily? Heading(string? themeId) => themeId == "moeum" ? BricolageGrotesque : null;

    /// <summary>
    /// Material 3's own sizes in the theme's faces, without Roboto's letter spacing; Material's own for the
    /// other themes. Never null: Compose crashes when a theme changes between its default and one that is given.
    /// </summary>
    internal static AndroidX.Compose.Material3.Typography Typography(string? themeId) =>
        themeId == "moeum" ? s_typography ??= Build(InstrumentSans, smallest: 0) : s_plain ??= ComposeMaterialTheme.BuildTypography();

    /// <summary>The same for a page whose text is never smaller than <paramref name="smallest"/>: fields, buttons, menus and chips.</summary>
    internal static AndroidX.Compose.Material3.Typography Readable(string? themeId, int smallest) => themeId == "moeum"
        ? s_readable ??= Build(InstrumentSans, smallest) : s_readablePlain ??= Build(null, smallest);

    private static AndroidX.Compose.Material3.Typography Build(FontFamily? text, int smallest)
    {
        // A theme without faces of its own keeps Material's large styles.
        TextStyle? Large(float size, float line) => text is null ? null : Style(BricolageGrotesque, FontWeight.ExtraBold, size, line);
        TextStyle Text(float size, float line, FontWeight? weight = null) =>
            Style(text, weight ?? FontWeight.Normal, Math.Max(size, smallest), size < smallest ? smallest + 6 : line);
        return ComposeMaterialTheme.BuildTypography(
            displayLarge: Large(57, 64), displayMedium: Large(45, 52), displaySmall: Large(36, 44),
            headlineLarge: Large(32, 40), headlineMedium: Large(28, 36), headlineSmall: Large(24, 32),
            titleLarge: Large(22, 28),
            titleMedium: Text(16, 24, FontWeight.Medium), titleSmall: Text(14, 20, FontWeight.Medium),
            bodyLarge: Text(16, 24), bodyMedium: Text(14, 20), bodySmall: Text(12, 16),
            labelLarge: Text(14, 20, FontWeight.Medium), labelMedium: Text(12, 16, FontWeight.Medium),
            labelSmall: Text(11, 16, FontWeight.Medium));
    }

    private static TextStyle Style(FontFamily? face, FontWeight weight, float size, float line) => new()
    {
        FontFamily = face, FontWeight = weight,
        FontSize = new Sp(size), LineHeight = new Sp(line), LetterSpacing = new Sp(0),
    };
}
