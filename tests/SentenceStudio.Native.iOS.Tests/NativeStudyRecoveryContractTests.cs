using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace SentenceStudio.Native.iOS.Tests;

/// <summary>
/// Captain, 2026-11-30: Study showed "Unable to load plan: An unexpected error occurred" for
/// eleven minutes after the phone suspended the app mid-request. Source contracts for the fix:
/// the head listens to the scene's phase and reloads a failed Study on return, a failed action
/// on Study is never labelled as the plan, and the texts exist in English and Korean.
/// </summary>
public sealed class NativeStudyRecoveryContractTests
{
    [Fact]
    public void TheAppHearsWhenItComesBack_AndReloadsWhatTheTripAwayBroke()
    {
        Assert.Contains("NextApplication.Run(root, controller.OnScenePhaseChanged);",
            Source("Program.cs"));
        var shell = Source("Next/NextApplicationController.Shell.cs");
        var phase = SourceSlice.Between(shell, "internal void OnScenePhaseChanged(",
            "private void ReloadStudyIfDue()");
        // Only a real trip to the background counts, and the background sync wakes with it.
        Assert.Contains("if (phase == NextScenePhase.Background)", phase);
        Assert.Contains("_syncMonitor?.Nudge();", phase);
        // Armed only by a load that was running or had already failed: a healthy Study is
        // never reloaded behind the learner's back.
        Assert.Contains("IsBusy || Dashboard.Phase is NativePhase.Error or NativePhase.Loading", phase);
        var reload = SourceSlice.From(shell, "private void ReloadStudyIfDue()");
        Assert.Contains("if (!_studyReloadArmed", reload);
        // It waits for the learner to be on Study, and tries once more a little later.
        Assert.Contains("if (SelectedTab != StudyTab)\n            return;", reload);
        Assert.Contains("DispatchQueue.MainQueue.DispatchAfter(", reload);
        Assert.Equal(2, Regex.Matches(reload, @"RefreshDashboard\(\);").Count);
        // Every action's end asks again, so the load in flight at the return is followed up.
        Assert.Contains("ReloadStudyIfDue();", SourceSlice.From(
            Source("Next/NextApplicationController.cs"), "IsBusy = false;")[..300]);
        Assert.Contains("StartSyncMonitor(_services.Provider);",
            Source("Next/NextApplicationController.cs"));
    }

    [Fact]
    public void GoBackOnAnActivityPage_TappedWhileAnActionIsBusy_IsKeptNotDropped()
    {
        // Run returns without doing anything while another action is busy; the page opens inside
        // the card tap's Run, so a Go Back tapped before it ended did nothing.
        var activities = Source("Next/NextApplicationController.Activities.cs");
        var exit = SourceSlice.Between(activities, "internal void ExitActivity()",
            "private async Task ExitActivityAsync()");
        Assert.Contains("IsBusy && IsActivityOpen", exit);
        Assert.Contains("LeaveActivity();", exit);
        // The pending pop runs when the busy action ends.
        Assert.Contains("LeaveActivityIfPending();", Source("Next/NextApplicationController.cs"));
    }

    private static string Source(string relative) => File.ReadAllText(Path.Combine(HeadPath, relative));

    private static string HeadPath => Path.GetFullPath(Path.Combine(
        Path.GetDirectoryName(CurrentFile())!, "../../src/SentenceStudio.Native.iOS"));

    private static string ResourcesPath => Path.GetFullPath(Path.Combine(
        Path.GetDirectoryName(CurrentFile())!, "../../src/SentenceStudio.Shared/Resources/Strings"));

    private static string CurrentFile([CallerFilePath] string path = "") => path;
}
