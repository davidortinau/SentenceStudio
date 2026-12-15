using SentenceStudio.Native.iOS.App;

namespace SentenceStudio.Native.iOS.Tests;

/// <summary>
/// The Next Library and Settings split views keep the source column rules
/// (App/SceneNavigation.cs LibrarySplitNavigation): which columns show, which column a compact
/// width shows, and which pages a Back in either form closes.
/// </summary>
public sealed class NativeSplitLayoutTests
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
        Assert.Equal(expected, SplitLayout.Visibility(levels, startsInDetail, fullScreen));

    [Theory]
    [InlineData(0, false, "sidebar")]
    [InlineData(1, false, "content")]
    [InlineData(2, false, "detail")]
    [InlineData(3, false, "detail")]
    [InlineData(1, true, "detail")]
    [InlineData(2, true, "detail")]
    public void ACompactWidthShowsTheDeepestOpenLevel(int levels, bool startsInDetail, string expected) =>
        Assert.Equal(expected, SplitLayout.CompactColumn(levels, startsInDetail));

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
        Assert.Equal(expected, SplitLayout.LevelsKeptForCompactColumn(column, levels, startsInDetail));

    [Theory]
    // The place and the detail root stay; the detail stack's pages are above them.
    [InlineData(0, 3, false, 2)]
    [InlineData(1, 3, false, 3)]
    [InlineData(0, 2, true, 1)]
    [InlineData(5, 2, false, 2)]
    public void ABackOnTheDetailStackKeepsTheDetailRoot(int detailPath, int levels, bool startsInDetail, int expected) =>
        Assert.Equal(expected, SplitLayout.LevelsForDetailPath(detailPath, levels, startsInDetail));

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
        Assert.Equal(regular, SplitLayout.IsRegularWidth(isPhone, window));
        Assert.Equal(regular, SplitLayout.IsRegular(null, isPhone, window));
        Assert.Equal(expectedWidth, SplitLayout.PlacePageWidth(regular, window));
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
        Assert.Equal(expected, SplitLayout.IsRegular(reported, isPhone, window));

    [Theory]
    // Source SceneNavigation.ShowColumns:295-297: 240 (200-300) with nothing open, else 380 (300-560).
    [InlineData(0, 200, 240, 300)]
    [InlineData(1, 300, 380, 560)]
    [InlineData(3, 300, 380, 560)]
    public void TheContentColumnHasTheSourceWidthForTheOpenLevels(int levels, double min, double ideal, double max) =>
        Assert.Equal((min, ideal, max), SplitLayout.ContentColumnWidth(levels));

    [Theory]
    [InlineData(true, "all", true)]
    [InlineData(true, "doubleColumn", true)]
    // A portrait split reports "automatic" right after it goes detail-only.
    [InlineData(true, "automatic", false)]
    [InlineData(true, "detailOnly", false)]
    [InlineData(false, "all", false)]
    public void OnlyAShownColumnEndsFullScreen(bool fullScreen, string reported, bool expected) =>
        Assert.Equal(expected, SplitLayout.EndsFullScreen(fullScreen, reported));

    [Fact]
    public void ThePlaceGridHasTheSourceSingleColumnBesideTheSidebar()
    {
        // Source BrowserPage: the page's own width chooses the grid; the content column is
        // never 768 points wide, so the iPad grid is one column, and a phone keeps its columns.
        Assert.Equal(1, SentenceStudio.Native.iOS.Styling.LayoutMetrics.ResourceColumns(
            SplitLayout.PlacePageWidth(regular: true, windowWidth: 1210)));
        Assert.Equal(SentenceStudio.Native.iOS.Styling.LayoutMetrics.ResourceColumns(932),
            SentenceStudio.Native.iOS.Styling.LayoutMetrics.ResourceColumns(
                SplitLayout.PlacePageWidth(regular: false, windowWidth: 932)));
    }

    [Theory]
    // Source ApplicationScene.cs:745-753: an editor hides the tab bar; a smart resource you read
    // keeps it, unless Study opened it (IsResourceFormFromStudy).
    [InlineData(true, false, false, true)]
    [InlineData(true, true, false, true)]
    [InlineData(false, false, false, true)]
    [InlineData(false, true, false, false)]
    [InlineData(false, true, true, true)]
    [InlineData(false, false, true, true)]
    public void OnlyASmartResourceReadFromTheLibraryKeepsTheTabBar(bool creating, bool smartResource,
        bool fromStudy, bool expected) =>
        Assert.Equal(expected, SplitLayout.ResourceFormHidesTabBar(creating, smartResource, fromStudy));

    // Issue 846: the editor stays on the saved word only beside the Vocabulary list. The import
    // results (no list, no toast host) and the duplicate page are where Save returns, as before.
    [Theory]
    [InlineData(true, false, false, true)]   // iPad, Vocabulary list beside the editor
    [InlineData(false, false, false, false)] // compact: the editor is a page over the list
    [InlineData(true, true, false, false)]   // iPad, an imported word over the import results
    [InlineData(true, false, true, false)]   // iPad, a copy opened from the duplicate page
    [InlineData(true, true, true, false)]
    public void VocabularyEditor_StaysAfterSaveOnlyBesideTheList(
        bool regular, bool importOpen, bool fromDuplicates, bool expected) =>
        Assert.Equal(expected,
            SplitLayout.VocabularyEditorStaysAfterSave(regular, importOpen, fromDuplicates));

    [Fact]
    public void VocabularyWordEditor_AsksTheSameContextTheRootMountsItIn()
    {
        var component = File.ReadAllText(Path.Combine(
            Path.GetDirectoryName(CurrentFile())!, "../../src/SentenceStudio.Native.iOS",
            "Views/Library/VocabularyWordComponent.cs"));

        // The root mounts the editor over the import results exactly when ImportContent is open.
        Assert.Contains("SplitLayout.VocabularyEditorStaysAfterSave(", component);
        Assert.Contains("controller.ImportContent is not null", component);
        Assert.Contains("browser.WordFromDuplicates", component);
    }

    private static string CurrentFile([System.Runtime.CompilerServices.CallerFilePath] string path = "") => path;
}
