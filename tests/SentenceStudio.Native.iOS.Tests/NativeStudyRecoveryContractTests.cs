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
    public void EveryStudyLoadsEndAsksWhetherAReloadIsDue()
    {
        // An action through the shared runner, the first load after sign-in (which sets busy
        // by hand), the refresh after Sam changes the plan, and choosing the Study tab.
        Assert.Contains("ReloadStudyIfDue();",
            SourceSlice.From(Source("App/ApplicationController.cs"), "_busy = false;")[..200]);
        Assert.Contains("ReloadStudyIfDue();", SourceSlice.From(Source("App/ApplicationController.cs"),
            "await _dashboard.LoadAfterSignInAsync(_lifetime.Token);")[..400]);
        Assert.Contains("ReloadStudyIfDue();", SourceSlice.From(Source("App/ApplicationController.Sam.cs"),
            "private async Task RefreshDashboardForSamAsync()")[..700]);
        Assert.Contains("ReloadStudyIfDue();", SourceSlice.From(Source("App/ApplicationController.Library.cs"),
            "_selectedTab = index is NativeTabs.Library or NativeTabs.Settings")[..400]);
    }

    [Fact]
    public void AFailedActionInTheShell_IsNeverLabelledAsThePlan_AndStudyIsBlamedOnlyOnStudy()
    {
        var controller = Source("App/ApplicationController.cs");
        var handler = SourceSlice.From(controller, "private async Task RunSafelyAsync(")[..1600];
        Assert.Contains("OnShellActionFailed(ex);", handler);
        Assert.DoesNotContain("ErrorKey = NativeText.PlanError", handler);
        var failed = SourceSlice.From(Source("App/ApplicationController.Recovery.cs"),
            "private void OnShellActionFailed(");
        Assert.Contains("NativeConnectionFailure.Is(exception, _lifetime.Token)", failed);
        Assert.Contains("NativeText.ConnectionInterrupted : NativeText.SomethingWentWrong", failed);
        // The presenter's own state becomes the failure, so nothing is left loading.
        Assert.Contains("_dashboard?.ReportFailure(key)", failed);
        Assert.Contains("var onStudy = _selectedTab == NativeTabs.Study;", failed);
        Assert.Contains("if (!onStudy)\n            ShowShellNotice(", failed);
        // The detail is kept as a notice: the types only, never the message.
        Assert.Contains("NativeConnectionFailure.Describe(exception)", failed);
        Assert.DoesNotContain("exception.Message", failed);
    }

    [Theory]
    [InlineData("AppResources.resx")]
    [InlineData("AppResources.ko.resx")]
    public void TheNewTextsExistInEnglishAndKorean(string file)
    {
        var names = XDocument.Load(Path.Combine(ResourcesPath, file)).Descendants("data")
            .Where(entry => !string.IsNullOrWhiteSpace(entry.Element("value")?.Value))
            .Select(entry => entry.Attribute("name")!.Value)
            .ToHashSet(StringComparer.Ordinal);
        var source = Source("App/ApplicationController.Recovery.cs")
            + File.ReadAllText(Path.Combine(HeadPath, "../SentenceStudio.Native/NativeSliceContracts.cs"));
        var keys = Regex.Matches(source, "\"(NativeCommon_[A-Za-z]+|NativeNotice_[A-Za-z]+)\"")
            .Select(match => match.Groups[1].Value).Distinct().ToArray();
        Assert.True(keys.Length >= 7, $"Expected the recovery texts, found {keys.Length}.");
        Assert.All(keys, key => Assert.Contains(key, names));
    }

    private static string Source(string relative) => File.ReadAllText(Path.Combine(HeadPath, relative));

    private static string HeadPath => Path.GetFullPath(Path.Combine(
        Path.GetDirectoryName(CurrentFile())!, "../../src/SentenceStudio.Native.iOS"));

    private static string ResourcesPath => Path.GetFullPath(Path.Combine(
        Path.GetDirectoryName(CurrentFile())!, "../../src/SentenceStudio.Shared/Resources/Strings"));

    private static string CurrentFile([CallerFilePath] string path = "") => path;
}
