namespace SentenceStudio.Native.iOS.Next;

/// <summary>
/// The column rules of the Library and Settings split views (source App/SceneNavigation.cs
/// LibrarySplitNavigation and App/ApplicationScene.Settings.cs), as pure functions of the open
/// levels. A level is one open Library page: the place (Resources, Vocabulary, Skills, Minimal
/// Pairs) is in the content column, the next page is the detail column's root, and deeper pages
/// are pushed on the detail column's stack. A page that does not start at a place (Import
/// Content, YouTube Import) starts in the detail column.
/// </summary>
internal static class NextSplitLayout
{
    internal const string All = "all";
    internal const string DoubleColumn = "doubleColumn";
    internal const string DetailOnly = "detailOnly";
    internal const string Sidebar = "sidebar";
    internal const string Content = "content";
    internal const string Detail = "detail";

    // Source SceneNavigation: the sidebar column 320 (280-400).
    internal const double SidebarMinWidth = 280;
    internal const double SidebarIdealWidth = 320;
    internal const double SidebarMaxWidth = 400;

    // Source SceneNavigation.ShowColumns:295-297: the content column is 240 (200-300) with
    // nothing open and 380 (300-560) with a place open, so a place page in it is never wider
    // than the 768 point wide-browse width.
    internal const double ContentEmptyMinWidth = 200;
    internal const double ContentEmptyIdealWidth = 240;
    internal const double ContentEmptyMaxWidth = 300;
    internal const double ContentMinWidth = 300;
    internal const double ContentIdealWidth = 380;
    internal const double ContentMaxWidth = 560;

    internal const string Compact = "compact";
    internal const string Regular = "regular";

    // Apple's horizontal size classes: an iPad window narrower than this (Slide Over, the
    // narrow Split View sizes) is compact. Used only before a split view reports the size class.
    internal const double RegularMinWidth = 678;

    /// <summary>
    /// Source ApplicationScene.cs:745-753: the resource editor hides the tab bar (Save or Cancel
    /// decides how you leave); a smart resource, which you only read, keeps it. The source also
    /// hides it when Study opened the resource; Study does not open a resource in Next yet
    /// (DashboardChooseOwn).
    /// </summary>
    internal static bool ResourceFormHidesTabBar(bool creating, bool smartResource) =>
        creating || !smartResource;

    /// <summary>
    /// Source SwiftUINode tabBarVisibility: a page in a Library split column hides the tab bar
    /// only in a compact width. A page pushed on the full-width Import stack (the import word,
    /// ApplicationScene.Import.cs:106) hides it in every width.
    /// </summary>
    internal static bool WordPageHidesTabBarOnlyInCompactWidth(bool fromImport) => !fromImport;

    /// <summary>The detail column's root level: 0 when the first page starts in the detail column.</summary>
    internal static int DetailRootIndex(bool startsInDetail) => startsInDetail ? 0 : 1;

    /// <summary>
    /// Source ShowColumns: nothing open shows all columns (the sidebar pinned); a place shows the
    /// content and detail columns (the sidebar is a drawer); a page that starts in the detail
    /// column, or full screen with a detail page, shows the detail column only.
    /// </summary>
    internal static string Visibility(int levels, bool startsInDetail, bool fullScreen) =>
        levels == 0 ? All
        : startsInDetail || fullScreen && levels > DetailRootIndex(startsInDetail) ? DetailOnly
        : DoubleColumn;

    /// <summary>
    /// Source OnVisibilityChanged: showing a column again (the sidebar button) ends full screen.
    /// SwiftUI reports "automatic" after a detail-only change in a portrait split; that keeps
    /// the detail column alone, so it does not end full screen.
    /// </summary>
    internal static bool EndsFullScreen(bool fullScreen, string reported) =>
        fullScreen && reported is All or DoubleColumn;

    /// <summary>Source ShowColumns: in a compact width the deepest open level is on top.</summary>
    internal static string CompactColumn(int levels, bool startsInDetail) =>
        levels == 0 ? Sidebar
        : levels - 1 < DetailRootIndex(startsInDetail) ? Content
        : Detail;

    /// <summary>
    /// Source OnCompactColumnChanged: the levels that stay open when the collapsed stack goes
    /// back to <paramref name="column"/>.
    /// </summary>
    internal static int LevelsKeptForCompactColumn(string column, int levels, bool startsInDetail) =>
        column switch
        {
            Sidebar => 0,
            Content => startsInDetail ? Math.Max(0, levels - 1) : Math.Min(levels, 1),
            _ => levels,
        };

    /// <summary>Source OnDetailRoutesChanged: the open levels after the detail stack has <paramref name="detailPath"/> pages.</summary>
    internal static int LevelsForDetailPath(int detailPath, int levels, bool startsInDetail) =>
        Math.Min(levels, DetailRootIndex(startsInDetail) + 1 + Math.Max(0, detailPath));

    /// <summary>Source ShowColumns: the content column width (min, ideal, max) for the open levels.</summary>
    internal static (double Min, double Ideal, double Max) ContentColumnWidth(int levels) =>
        levels == 0
            ? (ContentEmptyMinWidth, ContentEmptyIdealWidth, ContentEmptyMaxWidth)
            : (ContentMinWidth, ContentIdealWidth, ContentMaxWidth);

    /// <summary>
    /// The source sizes by the horizontal size class. A split view reports it
    /// (SplitView.HorizontalSizeClassChanged); before the first report the device idiom and the
    /// window width stand in, and a phone is compact.
    /// </summary>
    internal static bool IsRegular(string? reportedSizeClass, bool isPhone, double windowWidth) =>
        reportedSizeClass switch
        {
            Regular => true,
            Compact => false,
            _ => IsRegularWidth(isPhone, windowWidth),
        };

    /// <summary>The window-width estimate of the horizontal size class; a phone is compact here.</summary>
    internal static bool IsRegularWidth(bool isPhone, double windowWidth) =>
        !isPhone && windowWidth >= RegularMinWidth;

    /// <summary>
    /// The width a Library place page is drawn for (source BrowserPage.EffectiveWidth: the
    /// page's own width). Beside the sidebar it is the content column, at most 560 points.
    /// Waits for Next runtime: a view width report (SwiftUI onGeometryChange) for the column.
    /// </summary>
    internal static double PlacePageWidth(bool regular, double windowWidth) =>
        regular ? Math.Min(windowWidth, ContentMaxWidth) : windowWidth;
}
