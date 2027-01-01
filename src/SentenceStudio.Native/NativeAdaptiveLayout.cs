namespace SentenceStudio.Native;

/// <summary>A step of an activity: one column, two side by side, or one half on each side of a hinge.</summary>
public enum NativeActivityLayout { Column, SideBySide, Halves }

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

    /// <summary>The Study page's focus column where it sits beside the Activities card.</summary>
    public const double StudyFocusColumnWidth = 300;

    /// <summary>
    /// The Study page's focus column sits beside the Activities card from this width
    /// (<see cref="SentenceStudio.Services.Progress.StudyBoardRules.SideBySideWidth"/>); narrower, they stack.
    /// </summary>
    public static bool StudyBoardSideBySide(double width) =>
        width >= SentenceStudio.Services.Progress.StudyBoardRules.SideBySideWidth;

    /// <summary>The same at a text size: very large text stacks them, as the focus column would cut its words.</summary>
    public static bool StudyBoardSideBySide(double width, double textScale) =>
        StudyBoardSideBySide(width) && TextScale(textScale) <= ActivitySideBySideMaxTextScale;

    /// <summary>
    /// The Study header puts today's pill under the language when the row is narrower than the
    /// side-by-side board at the current text size, so the pill keeps its words on one line.
    /// </summary>
    public static bool StudyHeaderStacked(double width, double textScale) =>
        EffectiveWidth(width, textScale) < SentenceStudio.Services.Progress.StudyBoardRules.SideBySideWidth;

    /// <summary>
    /// The least width of a tile whose name is 17 points: room for the longest word of a name
    /// ("Conversation", "Vocabulary" in bold) between its insets.
    /// </summary>
    public const double TileMinWidth = 118;

    /// <summary>
    /// The Study page's activity tiles per row: up to five where the card is beside the focus
    /// column, fewer on narrow widths and as text grows, down to one where two would cut a word.
    /// </summary>
    public static int StudyTileColumns(double width, double textScale) =>
        StudyTileColumns(width, textScale, StudyBoardSideBySide(width, textScale));

    /// <summary>
    /// The tiles per row in a card <paramref name="besideFocus"/> or alone across
    /// <paramref name="width"/> (one of a foldable's two halves).
    /// </summary>
    public static int StudyTileColumns(double width, double textScale, bool besideFocus)
    {
        var available = besideFocus
            ? width - StudyFocusColumnWidth - 80
            : width - 64;
        return Math.Clamp((int)(available / (TileMinWidth * TextScale(textScale))), 1, 5);
    }

    /// <summary>The Library's Quick add tiles per row in a list this wide: two, or one where two would cut a word.</summary>
    public static int QuickAddColumns(double listWidth, double textScale) =>
        listWidth >= 2 * TileMinWidth * TextScale(textScale) ? 2 : 1;

    /// <summary>Whether a Quick add label may take two lines, so that every tile keeps room for them.</summary>
    public static bool QuickAddLabelsWrap(double listWidth, double textScale) =>
        listWidth / QuickAddColumns(listWidth, textScale) < 160 * TextScale(textScale);

    /// <summary>
    /// Whether a list row this wide puts what stands at its end under its name instead, without the
    /// symbol in front of it, so that very large text keeps whole words.
    /// </summary>
    public static bool RowsStack(double width, double textScale) => EffectiveWidth(width, textScale) < 240;

    // ---- Today's mountain on Study ------------------------------------------------------------

    /// <summary>Less height than this under the cards, and today's mountain is not drawn.</summary>
    public const double StudyMountainMinHeight = 60;

    /// <summary>Above this text size a phone's header needs its whole row.</summary>
    public const double StudyMountainMaxTextScale = 1.3;

    /// <summary>The room a mountain keeps from the card over it and from the header's text beside it.</summary>
    public const double StudyMountainGap = 16;

    /// <summary>
    /// The room for today's mountain under the cards of the focus column, or null. It takes what the cards
    /// leave of the page and no more, and is never higher than a mountain so wide can be: it stands at the
    /// bottom of the column, so no card moves for it.
    /// </summary>
    /// <param name="columnWidth">The focus column: <see cref="StudyFocusColumnWidth"/>, or its side of a hinge.</param>
    /// <param name="columnHeight">The page's height without scrolling, or the half's.</param>
    /// <param name="usedHeight">What the header and the cards take of it.</param>
    public static (double Width, double Height)? StudyMountainUnderCards(double columnWidth, double columnHeight, double usedHeight)
    {
        var height = Math.Min(columnHeight - usedHeight - StudyMountainGap, columnWidth * 0.866);
        return double.IsFinite(height) && height >= StudyMountainMinHeight && columnWidth >= StudyMountainMinHeight ? (columnWidth, height) : null;
    }

    /// <summary>
    /// The room beside the header's text where the cards are stacked (a phone), or null: at most as high as
    /// the text, so the header does not grow for it.
    /// </summary>
    /// <param name="textWidth">The widest line of the header's text beside it.</param>
    public static (double Width, double Height)? StudyMountainBesideHeader(double rowWidth, double textWidth, double textHeight, double textScale)
    {
        var width = Math.Min(rowWidth - textWidth - StudyMountainGap, textHeight / 0.866 * 1.5);
        return TextScale(textScale) <= StudyMountainMaxTextScale && double.IsFinite(width) && width >= StudyMountainMinHeight
            && textHeight >= StudyMountainMinHeight ? (width, textHeight) : null;
    }

    // ---- Library split view (iOS SplitLayout) ------------------------------------------------

    /// <summary>
    /// The Library is a list beside its open page from this window width on a device that is not
    /// a phone (iOS SplitLayout.RegularMinWidth, Apple's regular width; 1 pt is 1 dp).
    /// </summary>
    public const double LibrarySplitMinWidth = 678;

    /// <summary>The Library list beside the "Choose a place" placeholder (iOS sidebar, 320).</summary>
    public const double LibrarySidebarWidth = 320;

    /// <summary>The open place's page beside its item (iOS content column: 380, at least 300).</summary>
    public const double LibraryContentIdealWidth = 380;

    public const double LibraryContentMinWidth = 300;

    public static bool LibrarySplit(NativeWindowPosture window) =>
        !window.IsPhone && window.WidthDp >= LibrarySplitMinWidth;

    /// <summary>
    /// The width of the open place's page: 380, giving way to the item down to 300 in a narrow
    /// window. A foldable held as a book splits at its hinge instead, so neither side is folded.
    /// </summary>
    public static double LibraryContentWidth(NativeWindowPosture window, double contentStartDp = 0)
    {
        if (window.IsBook && HalfSplit(window, contentStartDp, window.WidthDp - contentStartDp) is { } split)
            return split.FirstDp;
        return Math.Clamp(window.WidthDp - LibraryContentIdealWidth, LibraryContentMinWidth,
            LibraryContentIdealWidth);
    }

    // ---- A foldable partly folded (iOS ArrangementView, Study in two halves) --------------------

    /// <summary>The least room a pane keeps on its side of the hinge; less, and the page stays whole.</summary>
    public const double FoldPaneMinLength = 160;

    /// <summary>
    /// Where a page that starts <paramref name="contentStartDp"/> into the window along the
    /// hinge's axis, and is <paramref name="contentLengthDp"/> long, meets the hinge: its first
    /// pane ends at the hinge and the second starts after it. Null when the window is not partly
    /// folded, or the hinge leaves either pane too small.
    /// </summary>
    public static NativeFoldSplit? HalfSplit(NativeWindowPosture window, double contentStartDp, double contentLengthDp)
    {
        if (!window.IsHalfOpen || !double.IsFinite(contentStartDp) || !double.IsFinite(contentLengthDp))
            return null;
        var vertical = window.Hinge == NativeHingeOrientation.Vertical;
        var first = (vertical ? window.HingeBounds.Left : window.HingeBounds.Top) - contentStartDp;
        var gap = Math.Max(0, vertical ? window.HingeBounds.Width : window.HingeBounds.Height);
        if (!double.IsFinite(first) || first < FoldPaneMinLength
            || contentLengthDp - first - gap < FoldPaneMinLength)
            return null;
        return new NativeFoldSplit(window.Hinge, first, gap);
    }

    /// <summary>
    /// Study in two halves (iOS DashboardSections.Halves): a partly folded foldable puts the
    /// header and focus on one side of the hinge and the Activities card on the other. The start
    /// view for a new learner stays whole.
    /// </summary>
    public static bool StudyInHalves(NativeWindowPosture window, bool newLearner) =>
        window.IsHalfOpen && !newLearner;

    /// <summary>
    /// Reading on a partly folded foldable: the text on the first side of the hinge and the word
    /// panel on the other (beside it held as a book, under it on a tabletop), so no line is folded.
    /// </summary>
    public static bool ReadingSplitsAtHinge(NativeWindowPosture window) => window.IsHalfOpen;

    // ---- A step of an activity --------------------------------------------------------------

    /// <summary>From this window width what is asked sits beside what is done about it.</summary>
    public const double ActivitySideBySideWidth = 700;

    /// <summary>The two side by side are at most this wide together; one column is at most <see cref="ActivityColumnWidth"/>.</summary>
    public const double ActivityMaxWidth = 960;

    public const double ActivityColumnWidth = 560;

    /// <summary>Above this text size half a window no longer holds a whole word of the prompt.</summary>
    public const double ActivitySideBySideMaxTextScale = 1.6;

    /// <summary>
    /// Where a step's two groups go, what is asked and what is done about it. A partly folded hinge
    /// comes first: held upright, the window is narrower than two columns need, and at any text size
    /// nothing may sit on the hinge.
    /// </summary>
    public static NativeActivityLayout ActivityLayout(NativeWindowPosture window, double textScale) =>
        window.IsHalfOpen ? NativeActivityLayout.Halves
        : window.WidthDp >= ActivitySideBySideWidth && TextScale(textScale) <= ActivitySideBySideMaxTextScale
            ? NativeActivityLayout.SideBySide : NativeActivityLayout.Column;

    /// <summary>
    /// On a tabletop the keyboard covers the half that lies flat, so a step that is typed is whole
    /// in the half that stands up.
    /// </summary>
    public static bool ActivityTypesAboveHinge(NativeWindowPosture window, bool types) => window.IsTabletop && types;

    /// <summary>A phone on its side.</summary>
    public static bool ActivityIsShort(double heightDp, double textScale) => heightDp / TextScale(textScale) < 480;

    /// <summary>
    /// The app bar gives its room to a field that would otherwise have none over the keyboard;
    /// <paramref name="roomDp"/> is the page's height above it. Back is the system's meanwhile.
    /// </summary>
    public static bool ActivityHidesBar(double roomDp, bool types) => types && roomDp < 280;

    // ---- Vocabulary on a wide page (iOS departures 61-65) -----------------------------------

    /// <summary>From this page width Vocabulary has a filter column beside the results.</summary>
    public const double VocabularyWideWidth = 768;

    public const double VocabularyFilterColumnMin = 280;
    public const double VocabularyFilterColumnMax = 400;

    /// <summary>The narrowest word card in the wide grid.</summary>
    public const double VocabularyCardMinWidth = 280;

    public static bool VocabularyWide(double pageWidth) => pageWidth >= VocabularyWideWidth;

    /// <summary>The filter column: a third of the page, 280 to 400, wider with larger text.</summary>
    public static double VocabularyFilterColumnWidth(double pageWidth, double textScale) =>
        Math.Clamp(pageWidth / 3 * TextScale(textScale), VocabularyFilterColumnMin, VocabularyFilterColumnMax);

    /// <summary>Word cards across the results: one in list view, otherwise two or three by width and text size.</summary>
    public static int VocabularyCardColumns(double resultsWidth, double textScale, bool listMode) =>
        listMode ? 1 : Math.Clamp((int)(EffectiveWidth(resultsWidth, textScale) / VocabularyCardMinWidth), 2, 3);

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
