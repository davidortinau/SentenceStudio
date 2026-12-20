using SentenceStudio.Native;

namespace SentenceStudio.Native.Tests;

/// <summary>
/// Tablet and foldable layouts (docs/parity-plan-2026-12.md, step 7): the window posture, the
/// Library split view at iOS's thresholds, where a partly folded hinge splits a page, Study in
/// two halves, Reading at the hinge, and the wide Vocabulary page's columns.
/// </summary>
public sealed class NativeWindowPostureTests
{
    // Pixel 9 Pro Fold, unfolded and upright: 2076 x 2152 px at density 2.625 (791 x 820 dp).
    private static NativeWindowPosture Unfolded(NativeFoldState fold, NativeHingeOrientation hinge,
        NativeWindowRect bounds) => new(791, 820, 791, fold, hinge, bounds);

    [Theory]
    [InlineData(412, NativeWindowWidthClass.Compact)]
    [InlineData(599, NativeWindowWidthClass.Compact)]
    [InlineData(600, NativeWindowWidthClass.Medium)]
    [InlineData(839, NativeWindowWidthClass.Medium)]
    [InlineData(840, NativeWindowWidthClass.Expanded)]
    [InlineData(1280, NativeWindowWidthClass.Expanded)]
    public void WidthClass_FollowsMaterialBreakpoints(double width, NativeWindowWidthClass expected) =>
        Assert.Equal(expected, new NativeWindowPosture(width, 800, Math.Min(width, 800)).WidthClass);

    [Fact]
    public void PartlyFolded_NeedsAHinge_AndNamesItsPosture()
    {
        var book = Unfolded(NativeFoldState.HalfOpen, NativeHingeOrientation.Vertical, new(395, 0, 395, 820));
        Assert.True(book.IsHalfOpen);
        Assert.True(book.IsBook);
        Assert.False(book.IsTabletop);
        var tabletop = book with { Hinge = NativeHingeOrientation.Horizontal };
        Assert.True(tabletop.IsTabletop);
        Assert.False(tabletop.IsBook);
        Assert.False((book with { Fold = NativeFoldState.Flat }).IsHalfOpen);
        Assert.False((book with { Hinge = NativeHingeOrientation.None }).IsHalfOpen);
        Assert.False(new NativeWindowPosture(412, 915, 412).IsHalfOpen);
    }

    [Theory]
    // A phone never splits, even on its side.
    [InlineData(915, 412, 412, false)]
    // Pixel Tablet: portrait and landscape.
    [InlineData(800, 1280, 800, true)]
    [InlineData(1280, 800, 800, true)]
    // An unfolded foldable.
    [InlineData(791, 820, 791, true)]
    // A tablet window narrower than Apple's regular width (split screen).
    [InlineData(677, 800, 800, false)]
    [InlineData(678, 800, 800, true)]
    public void LibrarySplit_IsIOSRegularWidthOffAPhone(double width, double height, double smallest, bool split) =>
        Assert.Equal(split, NativeAdaptiveLayout.LibrarySplit(new NativeWindowPosture(width, height, smallest)));

    [Theory]
    [InlineData(678, 300)]
    [InlineData(700, 320)]
    [InlineData(760, 380)]
    [InlineData(1280, 380)]
    public void LibraryContentWidth_Is380_GivingWayDownTo300(double width, double expected) =>
        Assert.Equal(expected, NativeAdaptiveLayout.LibraryContentWidth(new NativeWindowPosture(width, 800, 800)));

    [Fact]
    public void LibraryContentWidth_HeldAsABook_EndsAtTheHinge()
    {
        var book = Unfolded(NativeFoldState.HalfOpen, NativeHingeOrientation.Vertical, new(395, 0, 396, 820));
        Assert.Equal(395, NativeAdaptiveLayout.LibraryContentWidth(book));
        // Flat, the hinge is no edge: the usual column.
        Assert.Equal(380, NativeAdaptiveLayout.LibraryContentWidth(book with { Fold = NativeFoldState.Flat }));
    }

    [Fact]
    public void HalfSplit_MeasuresFromThePagesOwnStart()
    {
        var tabletop = Unfolded(NativeFoldState.HalfOpen, NativeHingeOrientation.Horizontal, new(0, 410, 791, 410));
        // The page starts under a 24 dp status bar and a 64 dp app bar.
        var split = NativeAdaptiveLayout.HalfSplit(tabletop, 88, 820 - 88);
        Assert.Equal(new NativeFoldSplit(NativeHingeOrientation.Horizontal, 322, 0), split);

        var book = Unfolded(NativeFoldState.HalfOpen, NativeHingeOrientation.Vertical, new(390, 0, 400, 820));
        Assert.Equal(new NativeFoldSplit(NativeHingeOrientation.Vertical, 390, 10),
            NativeAdaptiveLayout.HalfSplit(book, 0, 791));
    }

    [Fact]
    public void HalfSplit_LeavesThePageWhole_WhenFlatOrASideIsTooSmall()
    {
        var tabletop = Unfolded(NativeFoldState.HalfOpen, NativeHingeOrientation.Horizontal, new(0, 410, 791, 410));
        Assert.Null(NativeAdaptiveLayout.HalfSplit(tabletop with { Fold = NativeFoldState.Flat }, 0, 820));
        // The hinge above the page's start, or too near either end.
        Assert.Null(NativeAdaptiveLayout.HalfSplit(tabletop, 500, 320));
        Assert.Null(NativeAdaptiveLayout.HalfSplit(tabletop, 300, 520));
        Assert.Null(NativeAdaptiveLayout.HalfSplit(tabletop, 0, 520));
        Assert.Null(NativeAdaptiveLayout.HalfSplit(tabletop, double.NaN, 820));
    }

    [Fact]
    public void StudyInHalves_PartlyFolded_ButNotTheStartView()
    {
        var folded = Unfolded(NativeFoldState.HalfOpen, NativeHingeOrientation.Vertical, new(395, 0, 395, 820));
        Assert.True(NativeAdaptiveLayout.StudyInHalves(folded, newLearner: false));
        Assert.False(NativeAdaptiveLayout.StudyInHalves(folded, newLearner: true));
        // Opened flat it is the wide board (the focus column beside the Activities card).
        Assert.False(NativeAdaptiveLayout.StudyInHalves(folded with { Fold = NativeFoldState.Flat }, false));
        Assert.True(NativeAdaptiveLayout.StudyBoardSideBySide(folded.WidthDp));
    }

    [Fact]
    public void ReadingSplitsAtTheHinge_OnlyPartlyFolded()
    {
        var folded = Unfolded(NativeFoldState.HalfOpen, NativeHingeOrientation.Horizontal, new(0, 410, 791, 410));
        Assert.True(NativeAdaptiveLayout.ReadingSplitsAtHinge(folded));
        Assert.False(NativeAdaptiveLayout.ReadingSplitsAtHinge(folded with { Fold = NativeFoldState.Flat }));
    }

    [Theory]
    // A half's own width: the cards alone across it, never beside the focus column.
    [InlineData(395, 1.0, 3)]
    [InlineData(791, 1.0, 5)]
    [InlineData(300, 1.0, 2)]
    [InlineData(395, 2.0, 2)]
    public void StudyTiles_AloneInAHalf(double width, double textScale, int columns) =>
        Assert.Equal(columns, NativeAdaptiveLayout.StudyTileColumns(width, textScale, besideFocus: false));

    [Theory]
    [InlineData(767, false)]
    [InlineData(768, true)]
    public void VocabularyWide_From768(double width, bool wide) =>
        Assert.Equal(wide, NativeAdaptiveLayout.VocabularyWide(width));

    [Theory]
    // A third of the page, 280 to 400, wider with larger text.
    [InlineData(768, 1.0, 280)]
    [InlineData(915, 1.0, 305)]
    [InlineData(1280, 1.0, 400)]
    [InlineData(915, 1.3, 396.5)]
    public void VocabularyFilterColumn_IsAThirdWithinItsBounds(double width, double textScale, double expected) =>
        Assert.Equal(expected, NativeAdaptiveLayout.VocabularyFilterColumnWidth(width, textScale), 1);

    [Theory]
    [InlineData(560, 1.0, false, 2)]
    [InlineData(880, 1.0, false, 3)]
    [InlineData(880, 2.0, false, 2)]
    [InlineData(880, 1.0, true, 1)]
    public void VocabularyCards_TwoOrThreeAcross_OneInListView(double width, double textScale, bool list, int columns) =>
        Assert.Equal(columns, NativeAdaptiveLayout.VocabularyCardColumns(width, textScale, list));
}
