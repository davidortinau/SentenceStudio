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

    /// <summary>The Study page's focus column where it sits beside the Activities card.</summary>
    public const double StudyFocusColumnWidth = 300;

    /// <summary>
    /// The Study page's focus column sits beside the Activities card from this width
    /// (<see cref="SentenceStudio.Services.Progress.StudyBoardRules.SideBySideWidth"/>); narrower, they stack.
    /// </summary>
    public static bool StudyBoardSideBySide(double width) =>
        width >= SentenceStudio.Services.Progress.StudyBoardRules.SideBySideWidth;

    /// <summary>
    /// The Study header puts today's pill under the language when the row is narrower than the
    /// side-by-side board at the current text size, so the pill keeps its words on one line.
    /// </summary>
    public static bool StudyHeaderStacked(double width, double textScale) =>
        EffectiveWidth(width, textScale) < SentenceStudio.Services.Progress.StudyBoardRules.SideBySideWidth;

    /// <summary>
    /// The Study page's activity tiles per row: five where the card is beside the focus column,
    /// fewer on narrow widths and at large text sizes (two to five), as on iOS.
    /// </summary>
    public static int StudyTileColumns(double width, double textScale)
    {
        var available = StudyBoardSideBySide(width)
            ? width - StudyFocusColumnWidth - 80
            : width - 64;
        var tileWidth = 104 * TextScale(textScale);
        return Math.Clamp((int)(available / tileWidth), 2, 5);
    }

    /// <summary>
    /// What a selected segment draws beside its label: the check mark (18), its gap (8) and
    /// the room left at the edges (4).
    /// </summary>
    public const double SegmentChrome = 30;

    /// <summary>
    /// Whether a row of equal segments this wide shows every label whole at this text scale,
    /// each one also when it is the selected one with its check mark. A label is measured
    /// as the 14-unit label text draws it on average: 6.5 for a letter, 13 for a Korean,
    /// Japanese or Chinese character, 3.5 for a space. A row that does not fit is drawn as
    /// a menu, which never cuts a label.
    /// </summary>
    public static bool SegmentLabelsFit(double rowWidth, double textScale, IReadOnlyList<string> labels)
    {
        if (labels.Count == 0 || !double.IsFinite(rowWidth) || rowWidth <= 0)
            return false;
        var scale = double.IsFinite(textScale) && textScale > 0 ? textScale : 1;
        var segment = rowWidth / labels.Count;
        return labels.All(label => SegmentChrome + SegmentLabelWidth(label) * scale <= segment);
    }

    private static double SegmentLabelWidth(string label)
    {
        var width = 0d;
        foreach (var rune in label.Trim().EnumerateRunes())
            width += System.Text.Rune.IsWhiteSpace(rune) ? 3.5 : IsWideRune(rune.Value) ? 13 : 6.5;
        return width;
    }

    // Hangul, kana, CJK ideographs and full-width forms, and everything past the basic plane.
    private static bool IsWideRune(int value) =>
        value is >= 0x1100 and <= 0x11FF or >= 0x2E80 and <= 0xA4CF or >= 0xAC00 and <= 0xD7A3
            or >= 0xF900 and <= 0xFAFF or >= 0xFF00 and <= 0xFF60 or >= 0xFFE0 and <= 0xFFE6
            or >= 0x10000;

    private static double TextScale(double textScale) =>
        double.IsFinite(textScale) && textScale > 1 ? textScale : 1;
}
