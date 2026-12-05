using System.Reflection;
using System.Runtime.CompilerServices;

namespace SentenceStudio.Native.iOS.Tests;

// Slice 8B part 3: every Choose My Own tile opens its activity on Next, Activity Log and Recent
// lookups have their Next pages, and a Library row swipes right for Study This.
public sealed class NativeNextSlice8B3ContractTests
{
    public static TheoryData<string> CatalogRoutes()
    {
        var data = new TheoryData<string>();
        foreach (var activity in NativeActivityCatalog.Implemented)
            data.Add(activity.Route);
        return data;
    }

    [Theory]
    [MemberData(nameof(CatalogRoutes))]
    public void EveryCatalogActivity_IsASupportedNextRoute(string route)
    {
        var activities = Source("Next/NextApplicationController.Activities.cs");
        var start = activities.IndexOf("static bool SupportsRoute(", StringComparison.Ordinal);
        var end = activities.IndexOf(';', start);
        var supported = activities[start..end];

        Assert.Contains($"NativeActivityCatalog.{ConstantFor(route)}", supported);
    }

    public static TheoryData<string> ChooseOwnTiles()
    {
        var data = new TheoryData<string>();
        foreach (var tile in NativeDashboardPresenter.ChooseOwnActivities)
            data.Add(tile.Route);
        return data;
    }

    // Source LaunchChooseOwnActivity: the quiz tile, or a catalog activity Next can draw.
    [Theory]
    [MemberData(nameof(ChooseOwnTiles))]
    public void EveryChooseOwnTile_CanLaunchOnNext(string route)
    {
        if (route == "vocab-quiz")
            return;
        Assert.True(NativeActivityCatalog.IsImplemented(route), route);
        var activities = Source("Next/NextApplicationController.Activities.cs");
        var start = activities.IndexOf("static bool SupportsRoute(", StringComparison.Ordinal);
        Assert.Contains($"NativeActivityCatalog.{ConstantFor(route)}", activities[start..activities.IndexOf(';', start)]);
    }

    // Source OpenLibraryQuickAdd/OpenLibraryPage refuse while any resource form is open, so a
    // resource Study opened keeps Library rows and Quick Add from opening a page beneath it.
    [Fact]
    public void LibraryEntries_AreRefusedWhileStudyResourceFormIsOpen()
    {
        var resources = Source("Next/NextApplicationController.Resources.cs");
        var start = resources.IndexOf("private bool IsLibraryPageOpen =>", StringComparison.Ordinal);
        var guard = resources[start..resources.IndexOf(';', start)];

        Assert.Contains("IsResourceFormFromStudy", guard);
    }

    [Fact]
    public void LibraryRow_OnlyClosesAStudyResourceForm()
    {
        var shell = Source("Next/NextAppComponent.cs");
        var start = shell.IndexOf("void Select(LibraryPlace target, Action open)", StringComparison.Ordinal);
        var select = shell[start..shell.IndexOf("open();", start, StringComparison.Ordinal)];

        Assert.Contains("CloseTo(0);", select);
        Assert.Contains("studyResourceOpen", select);
    }

    // A regenerate item re-inserted under its old key keeps SwiftUI's stale bar button, which is
    // dead once the removed node is collected (iPad: wand after a fresh Library Vocabulary page).
    [Fact]
    public void StudyToolbar_RegenerateItemGetsANewKeyEachTimeItReappears()
    {
        var shell = Source("Next/NextAppComponent.cs");
        var start = shell.IndexOf("private Toolbar StudyToolbar(Element page)", StringComparison.Ordinal);
        var toolbar = shell[start..shell.IndexOf("return new Toolbar(", start, StringComparison.Ordinal)];

        Assert.Contains("if (showRegenerate && !_regenerateShown)", toolbar);
        Assert.Contains("_regenerateItemGeneration++;", toolbar);
        Assert.Contains("$\"native.dashboard.regenerate.item.{_regenerateItemGeneration}\"", toolbar);
    }

    [Fact]
    public void MinimalPairs_FromChooseOwnOpensTheStudyPairList()
    {
        var activities = Source("Next/NextApplicationController.Activities.cs");
        var pairs = Source("Next/NextApplicationController.MinimalPairs.cs");

        Assert.Contains("NativeActivityCatalog.MinimalPairs", activities);
        Assert.Contains("OpenStudyPairs", pairs);
    }

    [Fact]
    public void ActivityLog_OpensFromTheStudyToolbarWithAnOwnerCheck()
    {
        var shell = Source("Next/NextAppComponent.cs");
        var controller = Source("Next/NextApplicationController.ActivityLog.cs");
        var page = Source("Next/ActivityLogComponent.cs");

        Assert.Contains("\"native.study.history\"", shell);
        Assert.Contains("OpenActivityLog", shell);
        Assert.Contains("TryGetUserProfileId", controller);
        Assert.Contains("refused an absent or untrusted owner", controller);
        Assert.Contains("\"native.activity-log\"", page);
        Assert.Contains("Prefix + \".screen\"", page);
        Assert.DoesNotContain("UIKit", page);
    }

    [Fact]
    public void RecentLookups_OpensFromVocabularyAndRefusesAnAbsentOwner()
    {
        var list = Source("Next/VocabularyListComponent.cs");
        var controller = Source("Next/NextApplicationController.Lookups.cs");
        var page = Source("Next/RecentLookupsComponent.cs");

        Assert.Contains("RecentLookupsAccess.Open", list);
        Assert.DoesNotContain("Waits for Next runtime: Recent lookups", list);
        Assert.Contains("refused an absent owner", controller);
        Assert.Contains("RecentLookupsAccess.Page", page);
        Assert.DoesNotContain("UIKit", page);
    }

    [Theory]
    [InlineData("Next/VocabularyListComponent.cs", "browser.StudyResourceIds(word.Id)")]
    [InlineData("Next/ResourcesListComponent.cs", "StudyResources([resource.Id])")]
    public void LibraryRow_SwipesRightForStudyThis(string file, string call)
    {
        var page = Source(file);

        Assert.Contains("\"Library_StudyThis\"", page);
        Assert.Contains("Edge = \"leading\"", page);
        Assert.Contains("\"graduationcap\"", page);
        Assert.Contains(call, page);
    }

    // Source IsSamReviewBlockedByScreen: Sam cannot start a review or an activity over the log.
    [Theory]
    [InlineData("OnSamVocabularyReview")]
    [InlineData("OnSamActivityRequested")]
    public void SamRequests_AreBlockedWhileThePracticeLogIsOpen(string handler)
    {
        var sam = Source("Next/NextApplicationController.Sam.cs");
        var start = sam.IndexOf($"private void {handler}(", StringComparison.Ordinal);
        var guard = sam[start..sam.IndexOf("Run(async", start, StringComparison.Ordinal)];

        Assert.Contains("ActivityLog is not null", guard);
    }

    // Back from a word opened over Recent lookups closes only the word.
    [Fact]
    public void RecentLookups_ClosesOnlyWhenItsOwnPageIsPopped()
    {
        var shell = Source("Next/NextAppComponent.cs");

        Assert.Contains("if (lookupsOpen && count <= 1)", shell);
        Assert.DoesNotContain("if (lookupsOpen && count < shown)", shell);
    }

    private static string ConstantFor(string route) =>
        typeof(NativeActivityCatalog).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Single(field => field.IsLiteral && (string?)field.GetRawConstantValue() == route).Name;

    private static string Source(string relative) =>
        File.ReadAllText(Path.Combine(HeadPath, relative));

    private static string HeadPath => Path.GetFullPath(Path.Combine(
        Path.GetDirectoryName(CurrentFile())!, "../../src/SentenceStudio.Native.iOS"));

    private static string CurrentFile([CallerFilePath] string path = "") => path;
}
