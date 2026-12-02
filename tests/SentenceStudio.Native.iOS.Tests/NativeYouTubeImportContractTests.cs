using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace SentenceStudio.Native.iOS.Tests;

/// <summary>
/// The Library's YouTube import page (source MediaImport.razor) on the native iOS head: a
/// browse page on the Library stack drawn in SwiftUI, released with the Library, blocked
/// (nothing shown) when the owner changes, and localized in English and Korean.
/// </summary>
public sealed class NativeYouTubeImportContractTests
{
    [Fact]
    public void ThePageIsABrowsePageOnTheLibraryStack()
    {
        var scene = Source("App/ApplicationScene.YouTube.cs");
        Assert.Contains("stack.Push(ApplicationYouTubeRoutes.YouTubeImport, page.WithTabBarHidden(false));", scene);
        Assert.Contains("if (stack.NavigationPath.Count != 0)\n                return;", scene);
        Assert.Contains("_app.OnYouTubeImportPopped();", scene);
        var library = Source("App/ApplicationScene.Library.cs");
        Assert.Contains("UpdateLibraryYouTube(appearanceChanged);", library);
        Assert.Contains("OnYouTubeRoutesChanged(routes);", library);
        Assert.Contains("DropYouTubeReferences();", library);

        var controller = Source("App/ApplicationController.cs");
        Assert.Contains("|| IsYouTubeImportNavigationBlocked", controller);
        // Released on sign-out and on dispose, and when a Study entry returns the Library to its list.
        Assert.Equal(2, Regex.Matches(controller, @"ReleaseYouTubeImport\(\);").Count);
        Assert.Contains("ReleaseYouTubeImport();", Source("App/ApplicationController.Library.cs"));
        Assert.Contains("_youTubeImportToasts?.Dispose();", controller);
    }

    [Fact]
    public void TheViewIsSwiftUIAndShowsNothingOnceBlocked()
    {
        foreach (var file in new[] { "Features/Import/YouTubeImportView.cs",
            "App/ApplicationController.YouTube.cs", "App/ApplicationScene.YouTube.cs" })
        {
            var source = Source(file);
            Assert.DoesNotContain("UIKit", source);
            Assert.DoesNotContain("UIView", source);
            Assert.DoesNotContain("WKWebView", source);
        }
        var view = Source("Features/Import/YouTubeImportView.cs");
        // A blocked page draws the tab group and the reason, never a tab's content.
        var blocked = view.IndexOf("if (state.Blocked)", StringComparison.Ordinal);
        Assert.InRange(blocked, 0, view.IndexOf("items.AddRange(state.Tab switch", StringComparison.Ordinal));
        // The link's Return fetches (source HandleUrlKeyDown), and typing updates Fetch in place.
        Assert.Contains(".OnSubmit(() => _ = import.FetchTranscriptsAsync()))", view);
        Assert.Contains("SetAvailability(fetch, style, import.CanFetch);", view);
        // The bridge refuses an unnamed spinner; one in a redraw would fault the action that drew it.
        Assert.DoesNotContain("IndeterminateProgress(string.Empty)", view);
        // The channel card's switch draws alone; its text is the accessible name (bridge preview.42).
        Assert.Contains(".WithLabelsHidden()", view);
        // Source: the channel column shows from the md breakpoint. Add Channel is a toolbar icon at
        // every width (Captain 2026-11-13, departure 90).
        Assert.Equal(1, Regex.Matches(view, @"style\.ViewportWidth >= 768").Count);
    }

    [Fact]
    public void TheChannelPageIsAnEditorAboveTheYouTubePage()
    {
        var scene = Source("App/ApplicationScene.YouTube.cs");
        Assert.Contains("stack.Push(ApplicationYouTubeRoutes.YouTubeChannel,\n                    WithSamToolbar(stack, route, _youTubeChannelSlot));", scene);
        Assert.Contains(".WithTabBarHidden();", scene);
        Assert.Contains("_app.OnYouTubeChannelPopped();", scene);
        // Save or Cancel decides how it closes: a Study entry shows it instead of closing it.
        Assert.Contains("|| IsImportWordOpen || IsYouTubeChannelOpen;", Source("App/ApplicationController.Library.cs"));
        var controller = Source("App/ApplicationController.YouTube.cs");
        Assert.Contains("|| _youTubeChannel?.IsNavigationBlocked == true;", controller);
        Assert.Contains("ReleaseYouTubeChannel();\n        _youTubeImportToasts?.Reset();", controller);
        var view = Source("Features/Import/YouTubeChannelView.cs");
        Assert.DoesNotContain("IndeterminateProgress(string.Empty)", view);
        // The bridge's picker refuses an empty value: "-- Select Language --" has a placeholder one.
        Assert.Contains("new(NoLanguage, text(\"ChannelDetail_SelectLanguage\"))", view);
        Assert.DoesNotContain("new(string.Empty,", view);
        Assert.DoesNotContain("UIKit", view);
    }

    [Fact]
    public void EveryColorIsASixDigitHex()
    {
        // The bridge refuses any other color (an #RRGGBBAA "transparent" fill faulted the history
        // and the channel page's redraws); an outline button leaves its fill unset instead.
        foreach (var file in new[] { "Features/Import/YouTubeImportView.cs", "Features/Import/YouTubeChannelView.cs" })
        {
            var source = Source(file);
            foreach (Match color in Regex.Matches(source, "\"#[0-9A-Fa-f]*\""))
                Assert.Matches("^\"#[0-9A-Fa-f]{6}\"$", color.Value);
            Assert.DoesNotContain("WithRoundedSurface(\"#00000000\"", source);
        }
        Assert.Contains("YouTubeImportView.OutlineWarningButton(label,", Source("Features/Import/YouTubeChannelView.cs"));
    }

    [Fact]
    public void AnOpenChannelPageReshapesItsFailedRowsWhenTheWidthCrossesTheBreakpoint()
    {
        // Issue 308: a failed video's row has two lines under 768 points and one from there, and
        // the row chose between them only when it was built, so a page open while the phone
        // turned kept the other width's shape. The scene tells the open page at the breakpoint
        // and the page changes those rows in place (drawn and measured across the turn in
        // tests/SentenceStudio.Native.SwiftUIViews.Tests).
        var scene = Source("App/ApplicationScene.cs");
        var viewport = SourceSlice.Between(scene,
            "private void ViewportChanged(",
            "private static SwiftView? FindFocusedInput(");
        var atBreakpoint = SourceSlice.From(viewport, "if (crossedDesktopBreakpoint)");
        Assert.Contains("if (_youTubeChannelContent is not null && _app.IsYouTubeChannelOpen)\n"
            + "                _app.YouTubeChannelViewportChanged(_youTubeChannelContent, _style);", atBreakpoint);
        Assert.Contains("YouTubeChannelView.ViewportChanged(mounted, channel, channel.State, style, Text);",
            Source("App/ApplicationController.YouTube.cs"));
        var view = Source("Features/Import/YouTubeChannelView.cs");
        Assert.Contains("private static bool FailedOnTwoLines(SourceUiStyle style) => style.ViewportWidth < 768;", view);
        Assert.Contains("(view.Children.Count > 1) == FailedOnTwoLines(style)", view);
    }

    [Fact]
    public void AnOpenImportPageReshapesItsHistoryRowsWhenTheWidthCrossesTheBreakpoint()
    {
        // Issue 352: every import history row has another shape on the other side of 768 points
        // (the channel column from there; the date and Retry on a second line under it), and the
        // row chose it only when it was built. The scene tells the open import page at the
        // breakpoint, also under an open channel page, and the page replaces those rows in place
        // (drawn and measured across the turn in tests/SentenceStudio.Native.SwiftUIViews.Tests).
        var scene = Source("App/ApplicationScene.cs");
        var viewport = scene[scene.IndexOf("private void ViewportChanged(", StringComparison.Ordinal)
            ..scene.IndexOf("private static SwiftView? FindFocusedInput(", StringComparison.Ordinal)];
        var atBreakpoint = viewport[viewport.IndexOf("if (crossedDesktopBreakpoint)", StringComparison.Ordinal)..];
        Assert.Contains("if (_youTubeSlot is not null && _app.IsYouTubeImportOpen)\n"
            + "                _app.YouTubeImportViewportChanged(_youTubeSlot, _style);", atBreakpoint);
        var controller = Source("App/ApplicationController.YouTube.cs");
        Assert.Contains("YouTubeImportView.ViewportChanged(mounted, import, import.State, style, Text,\n"
            + "                YouTubeImportPageActions());", controller);
        // The reshaped rows open what the page's own rows open.
        Assert.Contains("? YouTubeImportView.Page(import, style, Text, YouTubeImportPageActions())", controller);
        var view = Source("Features/Import/YouTubeImportView.cs");
        // The row and the reshape share one breakpoint, and a mounted row's shape is told by its channel.
        Assert.Contains("private static bool ShowsChannel(SourceUiStyle style) => style.ViewportWidth >= 768;", view);
        Assert.Contains("var second = row.CanRetry && !ShowsChannel(style) ? new List<SwiftView>() : null;", view);
        Assert.Contains("if (Has(child, $\"{id}.channel\") == showsChannel)", view);
    }

    [Fact]
    public void AWidthChangeAloneLeavesTheOpenImportPageToASectionSwap()
    {
        // Issue 430: the scene called any width change of half a point a reshape, and a reshaped
        // page is replaced whole, so after a turn of the phone (or an iPad window a point wider)
        // the next update lost the page's scroll position and built the Single Video tab's link
        // field and transcript editor again. The width is written into the same style object,
        // so without the comparison a width change alone leads to the Section swap.
        var update = SourceSlice.Between(Source("App/ApplicationScene.YouTube.cs"),
            "private void UpdateLibraryYouTube(", "private void UpdateYouTubeChannel(");
        Assert.DoesNotContain("ViewportWidth", update);
        Assert.Contains(
            "var reshaped = appearanceChanged || !ReferenceEquals(_renderedYouTubeStyle, _style);\n", update);
        Assert.Contains("if (reshaped || !TrySwapYouTubeScroll(_youTubeSlot, next))\n"
            + "                    Replace(_youTubeSlot, next);", update);
        Assert.Contains("_style.ViewportWidth = width;", Source("App/ApplicationScene.cs"));
    }

    [Fact]
    public void AnOpenImportPagesTranscriptEditorTakesTheNewWidthsHeightInPlace()
    {
        // Issue 430: besides the import rows and the fonts, one thing on the page takes the
        // width, the transcript editor's least height (twelve lines of the input font, which
        // has another size above 768 points). The page is no longer drawn again for a width, so
        // the scene gives the mounted editor its height at every width change: the font's
        // breakpoint is above 768 and the scene's is from 768, so this is not left to the
        // breakpoint block.
        var scene = Source("App/ApplicationScene.cs");
        var viewport = SourceSlice.Between(scene,
            "private void ViewportChanged(",
            "private static SwiftView? FindFocusedInput(");
        var everyWidth = SourceSlice.Until(viewport, "if (crossedDesktopBreakpoint)");
        Assert.Contains("if (_youTubeSlot is not null && _app.IsYouTubeImportOpen)\n"
            + "            YouTubeImportView.WidthChanged(_youTubeSlot, _style);", everyWidth);
        var view = Source("Features/Import/YouTubeImportView.cs");
        // The editor and its refresh share one id, one count of lines and one height.
        Assert.Contains("TranscriptId, import.SetTranscriptText, rows: TranscriptRows));", view);
        Assert.Contains("var height = NativeForm.EditorMinimumHeight(style, TranscriptRows);", view);
        var form = Source("Styling/NativeForm.cs");
        Assert.Contains(".WithMinimumHeight(EditorMinimumHeight(style, rows))", form);
        Assert.Contains("var font = SourceUiTypography.For(SourceTextRole.Input, style.ViewportWidth,", form);
    }

    [Fact]
    public void BadgesAndShortButtonsKeepTheirWidthBesideATruncatedTitle()
    {
        // Source badges are nowrap and the title truncates. A row offers each item an equal share
        // of its width first, so an item wider than that share wraps unless it is fixed-size: the
        // import's status badge, its date and Retry, and the video's badge are (issue 277, drawn
        // and measured in tests/SentenceStudio.Native.SwiftUIViews.Tests). Issue 260 had taken
        // the call off them after drawing only "Failed" and "Retry", which fit in the share.
        // Select All New shares its row with one caption and is not fixed-size.
        var import = Source("Features/Import/YouTubeImportView.cs");
        var channel = Source("Features/Import/YouTubeChannelView.cs");
        Assert.Equal(3, import.Split(".WithFixedSize()").Length - 1);
        Assert.Equal(1, channel.Split(".WithFixedSize()").Length - 1);
        Assert.Contains("SourceTextRole.Body2).WithLineLimit(1).WithFlexibleWidth()", channel);
    }

    [Fact]
    public void TheTextIsLocalizedInEnglishAndKorean()
    {
        var keys = Regex.Matches(Source("Features/Import/YouTubeImportView.cs")
                + Source("Features/Import/YouTubeChannelView.cs")
                + File.ReadAllText(Path.Combine(RepositoryPath,
                    "src/SentenceStudio.Native/Features/Import/YouTubeChannelCoordinator.cs"))
                + Source("App/ApplicationController.YouTube.cs")
                + File.ReadAllText(Path.Combine(RepositoryPath,
                    "src/SentenceStudio.Native/Features/Import/YouTubeImportCoordinator.cs")),
                "\"((?:Import|YouTubeImport|YouTubeChannel|ChannelDetail|Common)_[A-Za-z0-9_]+)\"")
            .Select(match => match.Groups[1].Value)
            .Distinct()
            .ToList();
        Assert.Contains("YouTubeImport_FetchTranscriptsError", keys);
        foreach (var key in keys)
            foreach (var culture in new[] { "", ".ko" })
                Assert.True(HasValue(culture, key), $"{key} is missing from AppResources{culture}.resx.");
        // The new keys say they are Korean drafts.
        var korean = XDocument.Load(Path.Combine(RepositoryPath,
            "src/SentenceStudio.Shared/Resources/Strings/AppResources.ko.resx"));
        Assert.All(korean.Root!.Elements("data")
                .Where(data => ((string?)data.Attribute("name")) is { } name
                    && (name.StartsWith("YouTubeImport_") || name.StartsWith("YouTubeChannel_"))),
            data => Assert.Contains("Korean draft", (string?)data.Element("comment") ?? string.Empty));
    }

    private static bool HasValue(string culture, string key)
    {
        var path = Path.Combine(RepositoryPath,
            $"src/SentenceStudio.Shared/Resources/Strings/AppResources{culture}.resx");
        return XDocument.Load(path).Root!.Elements("data").Any(data =>
            (string?)data.Attribute("name") == key
            && !string.IsNullOrWhiteSpace(data.Element("value")?.Value));
    }

    private static string RepositoryPath => Path.GetFullPath(Path.Combine(
        Path.GetDirectoryName(CurrentFile())!, "..", ".."));

    private static string HeadPath => Path.Combine(RepositoryPath, "src", "SentenceStudio.Native.iOS");

    private static string Source(string relativePath) =>
        File.ReadAllText(Path.Combine(HeadPath, relativePath));

    private static string CurrentFile([CallerFilePath] string path = "") => path;
}
