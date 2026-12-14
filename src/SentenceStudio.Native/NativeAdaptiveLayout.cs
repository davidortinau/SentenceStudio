namespace SentenceStudio.Native;

/// <summary>
/// Platform-neutral adaptive layout rules shared by the iOS and Android heads.
/// </summary>
public static class NativeAdaptiveLayout
{
    /// <summary>
    /// Below this text-scaled width a label-and-icon tile gets a full row.
    /// It is the narrowest window either platform lays out (320 pt or dp), so at
    /// the default text size every real window keeps the source's two columns.
    /// </summary>
    public const double SingleColumnWidth = 320;

    /// <summary>
    /// Choose My Own activity tiles: source Index.razor <c>col-6 col-md-4 col-lg-3</c>,
    /// two, three and four columns from 768 and 992 CSS pixels. Larger text
    /// counts as a narrower window, the way browser zoom shrinks the CSS width
    /// the web breakpoints measure, so a tile's label keeps whole words (Apple HIG
    /// Typography and Material 3 adaptive layout: reduce columns as text grows).
    /// Smaller-than-default text never adds columns.
    /// </summary>
    public static int ActivityColumns(double width, double textScale = 1)
    {
        var scale = TextScale(textScale);
        var effective = width / scale;
        if (scale > 1 && effective < SingleColumnWidth)
            return 1;
        return effective < 768 ? 2 : effective < 992 ? 3 : 4;
    }

    /// <summary>The width the layout breakpoints see at this text scale.</summary>
    public static double EffectiveWidth(double width, double textScale) =>
        width / TextScale(textScale);

    /// <summary>Quiz column cap at a compact width (issue 810: the phone width stays as it was).</summary>
    public const double QuizColumnCompact = 500;

    /// <summary>Quiz column cap from 768 effective points, so an iPad does not show a phone-width column.</summary>
    public const double QuizColumnRegular = 640;

    /// <summary>The longest option, in characters, that still shares a row in the quiz's 2x2 grid.</summary>
    public const int QuizGridOptionLength = 24;

    /// <summary>Width cap for the quiz prompt, options, feedback and answer field.</summary>
    public static double QuizColumnWidth(double width, double textScale) =>
        EffectiveWidth(width, textScale) >= 768 ? QuizColumnRegular : QuizColumnCompact;

    /// <summary>
    /// Exactly four text options, none with audio and all short, sit in a 2x2 grid at the regular
    /// width; audio-letter and long options stay one per row.
    /// </summary>
    public static bool QuizOptionsAsGrid(double width, double textScale, IReadOnlyList<string> options, bool audio) =>
        !audio && options.Count == 4 && EffectiveWidth(width, textScale) >= 768
        && options.All(option => option.Trim().Length <= QuizGridOptionLength);

    private static double TextScale(double textScale) =>
        double.IsFinite(textScale) && textScale > 1 ? textScale : 1;
}
