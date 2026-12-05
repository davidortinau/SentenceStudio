using SentenceStudio.Native.iOS.Next;

namespace SentenceStudio.Native.iOS.Tests;

/// <summary>
/// The Next Library and Settings split views keep the source column rules
/// (App/SceneNavigation.cs LibrarySplitNavigation): which columns show, which column a compact
/// width shows, and which pages a Back in either form closes.
/// </summary>
public sealed class NativeNextSplitLayoutTests
{
    [Theory]
    // Nothing open: every column, the sidebar pinned.
    [InlineData(0, false, false, "all")]
    // A place, and a place with its item: content and detail beside each other.
    [InlineData(1, false, false, "doubleColumn")]
    [InlineData(2, false, false, "doubleColumn")]
    // Full screen hides the place only when an item is open.
    [InlineData(1, false, true, "doubleColumn")]
    [InlineData(2, false, true, "detailOnly")]
    // Import Content and YouTube Import start in the detail column.
    [InlineData(1, true, false, "detailOnly")]
    [InlineData(2, true, false, "detailOnly")]
    public void VisibilityFollowsTheOpenLevels(int levels, bool startsInDetail, bool fullScreen, string expected) =>
        Assert.Equal(expected, NextSplitLayout.Visibility(levels, startsInDetail, fullScreen));

    [Theory]
    [InlineData(0, false, "sidebar")]
    [InlineData(1, false, "content")]
    [InlineData(2, false, "detail")]
    [InlineData(3, false, "detail")]
    [InlineData(1, true, "detail")]
    [InlineData(2, true, "detail")]
    public void ACompactWidthShowsTheDeepestOpenLevel(int levels, bool startsInDetail, string expected) =>
        Assert.Equal(expected, NextSplitLayout.CompactColumn(levels, startsInDetail));

    [Theory]
    [InlineData("sidebar", 3, false, 0)]
    // Back to the place closes its item and every page above it.
    [InlineData("content", 3, false, 1)]
    [InlineData("content", 1, false, 1)]
    // A page that starts in the detail column has no place: Back closes its top page only.
    [InlineData("content", 2, true, 1)]
    [InlineData("content", 1, true, 0)]
    [InlineData("detail", 3, false, 3)]
    public void ACollapsedBackKeepsTheLevelsBelowItsColumn(string column, int levels, bool startsInDetail, int expected) =>
        Assert.Equal(expected, NextSplitLayout.LevelsKeptForCompactColumn(column, levels, startsInDetail));

    [Theory]
    // The place and the detail root stay; the detail stack's pages are above them.
    [InlineData(0, 3, false, 2)]
    [InlineData(1, 3, false, 3)]
    [InlineData(0, 2, true, 1)]
    [InlineData(5, 2, false, 2)]
    public void ABackOnTheDetailStackKeepsTheDetailRoot(int detailPath, int levels, bool startsInDetail, int expected) =>
        Assert.Equal(expected, NextSplitLayout.LevelsForDetailPath(detailPath, levels, startsInDetail));

    [Theory]
    // A phone is compact in either orientation, also wider than 678 points in landscape.
    [InlineData(true, 932, false, 932)]
    [InlineData(true, 393, false, 393)]
    // An iPad beside the sidebar draws a place in the content column (at most 560 points).
    [InlineData(false, 834, true, 560)]
    [InlineData(false, 1210, true, 560)]
    [InlineData(false, 678, true, 560)]
    // An iPad in a narrow multitasking width is compact: one column, the window's width.
    [InlineData(false, 375, false, 375)]
    public void APlacePageUsesTheContentColumnWidthOnlyInARegularWidth(bool isPhone, double window,
        bool regular, double expectedWidth)
    {
        Assert.Equal(regular, NextSplitLayout.IsRegularWidth(isPhone, window));
        Assert.Equal(expectedWidth, NextSplitLayout.PlacePageWidth(isPhone, window));
    }

    [Fact]
    public void ThePlaceGridHasTheSourceSingleColumnBesideTheSidebar()
    {
        // Source BrowserPage: the page's own width chooses the grid; the content column is
        // never 768 points wide, so the iPad grid is one column, and a phone keeps its columns.
        Assert.Equal(1, SentenceStudio.Native.iOS.Styling.SourceUiLayout.ResourceColumns(
            NextSplitLayout.PlacePageWidth(isPhone: false, windowWidth: 1210)));
        Assert.Equal(SentenceStudio.Native.iOS.Styling.SourceUiLayout.ResourceColumns(932),
            SentenceStudio.Native.iOS.Styling.SourceUiLayout.ResourceColumns(
                NextSplitLayout.PlacePageWidth(isPhone: true, windowWidth: 932)));
    }
}
