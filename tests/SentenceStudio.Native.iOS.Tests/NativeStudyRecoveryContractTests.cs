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
    public void TheAppHearsWhenItComesBack_AndReloadsAFailedStudyOncePerReturn()
    {
        Assert.Contains("SwiftUIApplication.Run(scene.Root, controller.OnScenePhaseChanged);",
            Source("Program.cs"));
        var recovery = Source("App/ApplicationController.Recovery.cs");
        var phase = SourceSlice.Between(recovery, "internal void OnScenePhaseChanged(",
            "private void RetryStudyAfterReturnIfDue()");
        // Only a real trip to the background counts, and the background sync wakes with it.
        Assert.Contains("if (phase == SwiftUIScenePhase.Background)", phase);
        Assert.Contains("_syncMonitor?.Nudge();", phase);
        Assert.Contains("RetryStudyAfterReturnIfDue();", phase);
        var retry = SourceSlice.Between(recovery, "private void RetryStudyAfterReturnIfDue()",
            "private void OnStudyActionFailed(");
        Assert.Contains("_returnRetryUsed", retry);
        Assert.Contains("_dashboardState.Phase != NativePhase.Error", retry);
        Assert.Contains("RefreshDashboard();", retry);
        // A failure reported just after the return is retried too.
        Assert.Contains("RetryStudyAfterReturnIfDue();",
            SourceSlice.From(Source("App/ApplicationController.cs"), "_busy = false;")[..200]);
    }

    [Fact]
    public void AFailedActionOnStudy_IsNeverLabelledAsThePlan_AndLeavesNothingLoading()
    {
        var controller = Source("App/ApplicationController.cs");
        var handler = SourceSlice.From(controller, "private async Task RunSafelyAsync(")[..1600];
        Assert.Contains("OnStudyActionFailed(ex);", handler);
        Assert.DoesNotContain("ErrorKey = NativeText.PlanError", handler);
        var failed = SourceSlice.From(Source("App/ApplicationController.Recovery.cs"),
            "private void OnStudyActionFailed(");
        Assert.Contains("NativeConnectionFailure.Is(exception, _lifetime.Token)", failed);
        Assert.Contains("NativeText.ConnectionInterrupted : NativeText.SomethingWentWrong", failed);
        Assert.Contains("StatisticsLoading = false", failed);
        // The detail is kept as a notice: the type only, never the message.
        Assert.Contains("_notices?.Record(\"problem.study\", NativeNoticeKind.Problem,", failed);
        Assert.Contains("exception.GetType().Name", failed);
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
        var keys = Regex.Matches(source, "\"(NativeCommon_(?:ConnectionInterrupted|SomethingWentWrong)|NativeNotice_[A-Za-z]+)\"")
            .Select(match => match.Groups[1].Value).Distinct().ToArray();
        Assert.Equal(4, keys.Length);
        Assert.All(keys, key => Assert.Contains(key, names));
    }

    private static string Source(string relative) => File.ReadAllText(Path.Combine(HeadPath, relative));

    private static string HeadPath => Path.GetFullPath(Path.Combine(
        Path.GetDirectoryName(CurrentFile())!, "../../src/SentenceStudio.Native.iOS"));

    private static string ResourcesPath => Path.GetFullPath(Path.Combine(
        Path.GetDirectoryName(CurrentFile())!, "../../src/SentenceStudio.Shared/Resources/Strings"));

    private static string CurrentFile([CallerFilePath] string path = "") => path;
}
