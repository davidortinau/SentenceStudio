using System.Reflection;
using System.Runtime.CompilerServices;

namespace SentenceStudio.Native.iOS.Tests;

// Slice 8B part 3: every Choose My Own tile opens its activity on Next, Activity Log and Recent
// lookups have their Next pages, and a Library row swipes right for Study This.
public sealed class NativeChooseOwnActivitiesContractTests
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
    public void EveryCatalogActivity_IsASupportedRoute(string route)
    {
        var activities = Source("App/AppController.Activities.cs");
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
    public void EveryChooseOwnTile_CanLaunch(string route)
    {
        if (route == "vocab-quiz")
            return;
        Assert.True(NativeActivityCatalog.IsImplemented(route), route);
        var activities = Source("App/AppController.Activities.cs");
        var start = activities.IndexOf("static bool SupportsRoute(", StringComparison.Ordinal);
        Assert.Contains($"NativeActivityCatalog.{ConstantFor(route)}", activities[start..activities.IndexOf(';', start)]);
    }

    // Source OpenLibraryQuickAdd/OpenLibraryPage refuse while any resource form is open, so a
    // resource Study opened keeps Library rows and Quick Add from opening a page beneath it.
    [Fact]
    public void LibraryEntries_AreRefusedWhileStudyResourceFormIsOpen()
    {
        var resources = Source("App/AppController.Resources.cs");
        var start = resources.IndexOf("private bool IsLibraryPageOpen =>", StringComparison.Ordinal);
        var guard = resources[start..resources.IndexOf(';', start)];

        Assert.Contains("IsResourceFormFromStudy", guard);
    }

    [Fact]
    public void LibraryRow_OnlyClosesAStudyResourceForm()
    {
        var shell = Source("App/AppRootComponent.cs");
        var start = shell.IndexOf("void Select(LibraryPlace target, Action open)", StringComparison.Ordinal);
        var select = shell[start..shell.IndexOf("open();", start, StringComparison.Ordinal)];

        Assert.Contains("CloseTo(0);", select);
        Assert.Contains("studyResourceOpen", select);
    }

    // Next runtime .24 gives a re-added ToolbarItem a new bar button, so the wand keeps its
    // stable source key (iPad: wand after a fresh Library Vocabulary page).
    [Fact]
    public void StudyToolbar_RegenerateItemKeepsAStableKey()
    {
        var shell = Source("App/AppRootComponent.cs");
        var start = shell.IndexOf("private Toolbar StudyToolbar(Element page)", StringComparison.Ordinal);
        var toolbar = shell[start..shell.IndexOf("return new Toolbar(", start, StringComparison.Ordinal)];

        Assert.Contains("StudyToolbarItem(\"native.dashboard.regenerate\"", toolbar);
        Assert.DoesNotContain("_regenerateItemGeneration", shell);
        Assert.Contains("Action action) => new(id + \".item\")", shell);
    }

    [Fact]
    public void MinimalPairs_FromChooseOwnOpensTheStudyPairList()
    {
        var activities = Source("App/AppController.Activities.cs");
        var pairs = Source("App/AppController.MinimalPairs.cs");

        Assert.Contains("NativeActivityCatalog.MinimalPairs", activities);
        Assert.Contains("OpenStudyPairs", pairs);
    }

    [Fact]
    public void ActivityLog_OpensFromTheStudyToolbarWithAnOwnerCheck()
    {
        var shell = Source("App/AppRootComponent.cs");
        var controller = Source("App/AppController.ActivityLog.cs");
        var page = Source("Views/Dashboard/ActivityLogComponent.cs");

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
        var list = Source("Views/Library/VocabularyListComponent.cs");
        var controller = Source("App/AppController.Lookups.cs");
        var page = Source("Views/Library/RecentLookupsComponent.cs");

        Assert.Contains("RecentLookupsAccess.Open", list);
        Assert.DoesNotContain("Waits for Next runtime: Recent lookups", list);
        Assert.Contains("refused an absent owner", controller);
        Assert.Contains("RecentLookupsAccess.Page", page);
        Assert.DoesNotContain("UIKit", page);
    }

    [Theory]
    [InlineData("Views/Library/VocabularyListComponent.cs", "browser.StudyResourceIds(word.Id)")]
    [InlineData("Views/Library/ResourcesListComponent.cs", "StudyResources([resource.Id])")]
    public void LibraryRow_SwipesRightForStudyThis(string file, string call)
    {
        var page = Source(file);

        Assert.Contains("\"Library_StudyThis\"", page);
        Assert.Contains("SwipeActions(HorizontalEdge.Leading", page);
        Assert.Contains("\"graduationcap\"", page);
        Assert.Contains(call, page);
    }

    [Fact]
    public void StudyThis_WithNothingOffered_KeepsTheChoiceAndFocus_AndSaysWhy()
    {
        var controller = Source("App/AppController.ChooseOwn.cs");
        var start = controller.IndexOf("internal void StudyResources(", StringComparison.Ordinal);
        var body = controller[start..controller.IndexOf("internal void LaunchChooseOwnActivity", start, StringComparison.Ordinal)];

        Assert.Contains("await dashboard.StudyThisAsync(resourceIds, _lifetime.Token)", body);
        Assert.Contains("outcome == NativeStudyThisOutcome.NotOffered", body);
        Assert.Contains("GuidedLaunchErrorKey = \"Study_StudyThisNotOffered\"", body);
        Assert.DoesNotContain("SetMode(", body);
        Assert.DoesNotContain("SelectChooseOwn(", body);
    }

    // Source IsSamReviewBlockedByScreen: Sam cannot start a review or an activity over the log.
    [Theory]
    [InlineData("OnSamVocabularyReview")]
    [InlineData("OnSamActivityRequested")]
    public void SamRequests_AreBlockedWhileThePracticeLogIsOpen(string handler)
    {
        var sam = Source("App/AppController.Sam.cs");
        var start = sam.IndexOf($"private void {handler}(", StringComparison.Ordinal);
        var guard = sam[start..sam.IndexOf("Run(async", start, StringComparison.Ordinal)];

        Assert.Contains("ActivityLog is not null", guard);
    }

    // Back from a word opened over Recent lookups closes only the word.
    [Fact]
    public void RecentLookups_ClosesOnlyWhenItsOwnPageIsPopped()
    {
        var shell = Source("App/AppRootComponent.cs");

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
