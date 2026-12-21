using System.Reflection;

namespace SentenceStudio.Native.Android.Tests;

/// <summary>
/// An activity whose open threw shows the shared error with Go Back, as iOS
/// ActivityOpenFailureView (AppRootComponent.ActivityPage), instead of the activity's own
/// loading page with an error only the Study page draws.
/// </summary>
public sealed class AndroidActivityOpenFailureContractTests
{
    [Fact]
    public void AnOpenThatThrowsMarksThePageItOpenedAsFailed()
    {
        var activities = Source("AndroidSliceShell.Activities.cs");
        var open = SourceSlice.Between(activities, "private async Task OpenActivityOutsideBusyAsync(",
            "private async Task OpenActivityPresenterAsync(");
        Assert.Contains("catch (Exception ex) when (!ReferenceEquals(_activityScope, scope))", open);
        Assert.Contains("if (ReferenceEquals(_activityScope, scope))\n                    _activityOpenFailed = true;", open);
        Assert.DoesNotContain("ShowFailure(ex)", open);
        // A new activity starts clean.
        var release = SourceSlice.Between(activities, "private void ReleaseActivity()", "ResetActivityToast();");
        Assert.Contains("_activityOpenFailed = false;", release);
    }

    [Fact]
    public void TheFailedPageShowsTheErrorUnderTheActivityTitleWithGoBack()
    {
        var activities = Source("AndroidSliceShell.Activities.cs");
        Assert.Contains("private ComposableNode RenderActivity(AndroidVisualPalette palette) => _activityOpenFailed\n"
            + "        ? RenderActivityOpenFailure(palette)", activities);
        var page = SourceSlice.Between(activities, "private ComposableNode RenderActivityOpenFailure(",
            "private static string ActivityTitleKey(");
        Assert.Contains("ScreenHeader(Localize(ActivityTitleKey(_activityRoute))", page);
        Assert.Contains("Localize(NativeText.UnexpectedError)", page);
        Assert.Contains("\"native.activity.open-failed.message\"", page);
        Assert.Contains("Action(Localize(\"Common_GoBack\"), \"native.activity.open-failed.back\",\n"
            + "                ExitActivity, !Busy.Value", page);
        // Every route the head opens has its page title.
        var titles = SourceSlice.Between(activities, "private static string ActivityTitleKey(", "private void ExitActivity()");
        foreach (var route in new[]
                 {
                     "VocabularyMatching", "Cloze", "Translation", "NumberDrill", "Writing", "Reading",
                     "Shadowing", "HowDoYouSay", "WordAssociation", "Conversation", "Diary",
                     "VideoWatching", "FlashcardPreview", "Scene", "MinimalPairs",
                 })
            Assert.Contains($"NativeActivityCatalog.{route} =>", titles);
    }

    [Fact]
    public void GoBackFromAFailedPageReleasesItEvenWhenItsExitThrows()
    {
        var activities = Source("AndroidSliceShell.Activities.cs");
        var back = SourceSlice.Between(activities, "private void ExitActivity()", "private void ExitActivityToDashboard()");
        Assert.Contains("!_activityOpenFailed && _activityRoute == NativeActivityCatalog.Diary", back);
        Assert.Contains("!_activityOpenFailed && _activityRoute == NativeActivityCatalog.MinimalPairs", back);
        var exit = SourceSlice.Between(activities, "private void ExitActivityToDashboard()",
            "private async Task ExitActivityPresenterAsync(");
        Assert.Contains("await ExitActivityPresenterAsync(cancellationToken);", exit);
        Assert.Contains("catch (Exception ex) when (ex is not OperationCanceledException", exit);
        Assert.Matches(@"}\s*ReleaseActivity\(\);\s*Publish\(\(\) => Destination = NativeDestination\.Dashboard\);", exit);
    }

    private static string Source(string name)
    {
        var root = typeof(AndroidActivityOpenFailureContractTests).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "NativeAndroidHeadRoot").Value!;
        return File.ReadAllText(Path.Combine(root, name));
    }
}
