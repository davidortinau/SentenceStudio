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
        Assert.Equal(regular, NextSplitLayout.IsRegular(null, isPhone, window));
        Assert.Equal(expectedWidth, NextSplitLayout.PlacePageWidth(regular, window));
    }

    [Theory]
    // The reported size class wins over the window-width estimate: a compact iPad window
    // wider than 678 points (a Split View half in landscape) and a regular width on any device.
    [InlineData("compact", false, 1210, false)]
    [InlineData("regular", false, 375, true)]
    [InlineData("regular", true, 393, true)]
    // An unknown or empty report falls back to the estimate.
    [InlineData("", false, 834, true)]
    [InlineData("other", true, 932, false)]
    public void TheReportedSizeClassChoosesRegularOrCompact(string reported, bool isPhone, double window, bool expected) =>
        Assert.Equal(expected, NextSplitLayout.IsRegular(reported, isPhone, window));

    [Theory]
    // Source SceneNavigation.ShowColumns:295-297: 240 (200-300) with nothing open, else 380 (300-560).
    [InlineData(0, 200, 240, 300)]
    [InlineData(1, 300, 380, 560)]
    [InlineData(3, 300, 380, 560)]
    public void TheContentColumnHasTheSourceWidthForTheOpenLevels(int levels, double min, double ideal, double max) =>
        Assert.Equal((min, ideal, max), NextSplitLayout.ContentColumnWidth(levels));

    [Theory]
    [InlineData(true, "all", true)]
    [InlineData(true, "doubleColumn", true)]
    // A portrait split reports "automatic" right after it goes detail-only.
    [InlineData(true, "automatic", false)]
    [InlineData(true, "detailOnly", false)]
    [InlineData(false, "all", false)]
    public void OnlyAShownColumnEndsFullScreen(bool fullScreen, string reported, bool expected) =>
        Assert.Equal(expected, NextSplitLayout.EndsFullScreen(fullScreen, reported));

    [Fact]
    public void ThePlaceGridHasTheSourceSingleColumnBesideTheSidebar()
    {
        // Source BrowserPage: the page's own width chooses the grid; the content column is
        // never 768 points wide, so the iPad grid is one column, and a phone keeps its columns.
        Assert.Equal(1, SentenceStudio.Native.iOS.Styling.SourceUiLayout.ResourceColumns(
            NextSplitLayout.PlacePageWidth(regular: true, windowWidth: 1210)));
        Assert.Equal(SentenceStudio.Native.iOS.Styling.SourceUiLayout.ResourceColumns(932),
            SentenceStudio.Native.iOS.Styling.SourceUiLayout.ResourceColumns(
                NextSplitLayout.PlacePageWidth(regular: false, windowWidth: 932)));
    }

    [Theory]
    // Source ApplicationScene.cs:745-753: an editor hides the tab bar; a smart resource you read keeps it.
    [InlineData(true, false, true)]
    [InlineData(true, true, true)]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    public void OnlyAReadSmartResourceKeepsTheTabBar(bool creating, bool smartResource, bool expected) =>
        Assert.Equal(expected, NextSplitLayout.ResourceFormHidesTabBar(creating, smartResource));

    [Theory]
    // Source tabBarVisibility: the Library word is in the split (compact only); the import word
    // is on the full-width Import stack (every width).
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void TheImportWordHidesTheTabBarInEveryWidth(bool fromImport, bool compactOnly) =>
        Assert.Equal(compactOnly, NextSplitLayout.WordPageHidesTabBarOnlyInCompactWidth(fromImport));
}
