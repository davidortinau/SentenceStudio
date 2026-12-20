using System.Reflection;

namespace SentenceStudio.Native.Android.Tests;

/// <summary>
/// Study recovery as on iOS (docs/parity-plan-2026-12.md, step 1): a refused plan card reloads
/// the plan and names the card, Regenerate Plan says whether the plan changed, and returning to
/// the app reloads a Study load the trip away broke and asks sync to retry. The Compose code
/// needs the Android workload, so the shell's wiring is read from source; the reload rules are
/// run as code.
/// </summary>
public sealed class AndroidStudyRecoveryContractTests
{
    [Fact]
    public void ActivityPlanCardsOpenThroughTheSharedRecoveringLaunch()
    {
        var activities = Source("AndroidSliceShell.Activities.cs");
        var open = SourceSlice.Between(activities, "private void OpenPlanCard(string planItemId)",
            "private void OpenChooseOwnActivity(");
        Assert.Contains("OpenQuizCard(card);", open);
        Assert.Contains("_dashboard.LaunchActivityCardAsync(card,", open);
        Assert.Contains("if (result.Launch is not { } launch)", open);
        Assert.Contains("planCard: card, launchOwner: result.LaunchOwner", open);
        // The old path showed an error and left the plan as it was.
        Assert.DoesNotContain("FromPlanCardAsync", open);

        var page = SourceSlice.Between(activities, "private async Task OpenActivityOutsideBusyAsync(",
            "private async Task OpenActivityPresenterAsync(");
        Assert.Contains("dashboard.OpenActivityCardPageAsync(planCard, launchOwner,", page);
        Assert.Contains("GetRequiredService<NativeActivityLaunchOutcome>()", page);
        Assert.Contains("() => ReferenceEquals(_activityScope, scope)", page);
        Assert.Contains("ReleaseActivity();", page);
        Assert.Contains("Destination = NativeDestination.Dashboard", page);
    }

    [Fact]
    public void QuizPlanCardsOpenThroughTheSharedRecoveringOpen()
    {
        var shell = Source("AndroidSliceShell.cs");
        var open = SourceSlice.Between(shell, "private void OpenQuizCard(NativePlanCard card)",
            "public void OpenChooseOwnQuiz()");
        Assert.Contains("_dashboard.OpenQuizCardAsync(card,", open);
        Assert.Contains("launch => OpenQuizPageAsync(launch, cancellationToken)", open);
        Assert.Contains("Destination = NativeDestination.Dashboard;", open);
        Assert.Contains("ResetQuizHeadState();", open);
        Assert.Contains("if (result.Opened is { } opened)", open);
        Assert.Contains("private Task<NativeQuizState> OpenQuizPageAsync(", shell);
    }

    [Fact]
    public void TheReloadedPlanNamesTheRefusedCard()
    {
        // On the Guided card, as on iOS (Study redesign).
        var compose = Source("AndroidSliceShell.StudyBoard.Compose.cs");
        Assert.Contains("if (state.RefusedCard is { } refused)", compose);
        Assert.Contains("Localize(NativeText.CardRefused)", compose);
        Assert.Contains("refused.TitleKey is { } refusedKey ? Localize(refusedKey) : refused.Title", compose);
        Assert.Contains("automationId: \"native.plan.refused\"", compose);
    }

    [Fact]
    public void RegeneratePlanShowsThePlanNoticeAsAToast()
    {
        var compose = Source("AndroidSliceShell.Compose.cs");
        Assert.Contains("_ => WithDashboardToast(composer, RenderDashboard(palette)),", compose);
        var messages = Source("AndroidSliceShell.Messages.Compose.cs");
        Assert.Contains("NativeMessages.LatestToast(Dashboard.PlanNotice)", messages);
        var shell = Source("AndroidSliceShell.cs");
        // Another account never sees the previous one's notice.
        Assert.Contains("_dashboardToasts?.Reset();", shell);
    }

    [Fact]
    public void ReturningToTheAppNudgesSyncAndArmsTheStudyReload()
    {
        var activity = Source("MainActivity.cs");
        Assert.Contains("_shell?.OnReturnedToForeground();", activity);
        Assert.Contains("_shell?.OnLeftForeground();", activity);

        var foreground = Source("AndroidSliceShell.Foreground.cs");
        var returned = SourceSlice.Between(foreground, "public void OnReturnedToForeground()",
            "private void ReloadStudyIfDue()");
        Assert.Contains("GetService<NativeSyncMonitor>()?.Nudge();", returned);
        Assert.Contains("Dashboard.Phase is NativePhase.Error or NativePhase.Loading", returned);
        Assert.Contains("if (_preview || !HasDashboardOwner(Auth.UserId))", returned);

        // Checked each time an action ends and when the Study tab is chosen.
        Assert.Matches(@"Busy\.Value = false;\s*ReloadStudyIfDue\(\);", Source("AndroidSliceShell.cs"));
        var tabs = Source("AndroidSliceShell.Tabs.cs");
        var study = SourceSlice.Between(tabs, "Destination = _studyDestination;", "EnterLibrary();");
        Assert.Contains("ReloadStudyIfDue();", study);
    }

    [Fact]
    public void AStudyThatLoadedOrWasNotBrokenIsLeftAlone()
    {
        var policy = new AndroidStudyReloadPolicy();
        policy.Returned(couldHaveBroken: false);
        Assert.Equal(AndroidStudyReload.None, policy.Next(true, true, Study, false, NativePhase.Error, true));

        policy.Returned(couldHaveBroken: true);
        Assert.Equal(AndroidStudyReload.None, policy.Next(true, true, Study, false, NativePhase.Ready, true));
        Assert.False(policy.IsArmed);
    }

    [Fact]
    public void ABrokenStudyReloadsOnceThenOnceMoreLaterThenStops()
    {
        var policy = new AndroidStudyReloadPolicy();
        policy.Returned(couldHaveBroken: true);
        // Still loading or busy: wait.
        Assert.Equal(AndroidStudyReload.None, policy.Next(true, true, Study, true, NativePhase.Error, true));
        Assert.Equal(AndroidStudyReload.None, policy.Next(true, true, Study, false, NativePhase.Loading, true));
        // Another tab is shown: wait for the learner to look at Study.
        Assert.Equal(AndroidStudyReload.None, policy.Next(true, true, Study, false, NativePhase.Error, false));
        Assert.True(policy.IsArmed);
        Assert.Equal(AndroidStudyReload.Now, policy.Next(true, true, Study, false, NativePhase.Error, true));
        Assert.Equal(AndroidStudyReload.Later, policy.Next(true, true, Study, false, NativePhase.Error, true));
        Assert.False(policy.IsArmed);
        Assert.Equal(AndroidStudyReload.None, policy.Next(true, true, Study, false, NativePhase.Error, true));
    }

    [Fact]
    public void GoingIntoAnActivityOrLeavingTheAppDisarmsOrWaits()
    {
        var policy = new AndroidStudyReloadPolicy();
        policy.Returned(couldHaveBroken: true);
        Assert.Equal(AndroidStudyReload.None, policy.Next(true, false, Study, false, NativePhase.Error, true));
        Assert.True(policy.IsArmed);
        Assert.Equal(AndroidStudyReload.None,
            policy.Next(true, true, NativeDestination.Activity, false, NativePhase.Error, true));
        Assert.False(policy.IsArmed);
    }

    [Fact]
    public void AnAccountChangeDisarmsTheReloadTheLastAccountArmed()
    {
        // Disarmed by the shell's owner-change block: the next account's failed Study is not reloaded.
        var policy = new AndroidStudyReloadPolicy();
        policy.Returned(couldHaveBroken: true);
        policy.Disarm();
        Assert.False(policy.IsArmed);
        Assert.Equal(AndroidStudyReload.None, policy.Next(true, true, Study, false, NativePhase.Error, true));

        // Without an owner for the open Study (signed out, or blocked) nothing reloads, and it stays off.
        policy.Returned(couldHaveBroken: true);
        Assert.Equal(AndroidStudyReload.None, policy.Next(false, true, Study, false, NativePhase.Error, true));
        Assert.False(policy.IsArmed);
        Assert.Equal(AndroidStudyReload.None, policy.Next(true, true, Study, false, NativePhase.Error, true));
    }

    [Theory]
    [InlineData(NativeDestination.SignIn)]
    [InlineData(NativeDestination.Onboarding)]
    [InlineData(NativeDestination.VocabularyQuiz)]
    [InlineData(NativeDestination.QuizSummary)]
    [InlineData(NativeDestination.Activity)]
    public void SignInOnboardingQuizAndActivitiesAreNotStudy(NativeDestination destination)
    {
        Assert.False(AndroidStudyReloadPolicy.IsStudyPage(destination));
        var policy = new AndroidStudyReloadPolicy();
        policy.Returned(couldHaveBroken: true);
        Assert.Equal(AndroidStudyReload.None, policy.Next(true, true, destination, false, NativePhase.Error, true));
        Assert.False(policy.IsArmed);
    }

    [Theory]
    [InlineData(NativeDestination.Dashboard)]
    [InlineData(NativeDestination.TodaysPlan)]
    public void StudyAndTodaysPlanAreStudy(NativeDestination destination) =>
        Assert.True(AndroidStudyReloadPolicy.IsStudyPage(destination));

    [Fact]
    public void TheLaterReloadIsOnlyForTheLearnerItWasScheduledFor()
    {
        Assert.True(AndroidStudyReloadPolicy.LaterReloadStillDue("a", "a", true, true, Study, false, NativePhase.Error, true));
        // Another learner signed in, or none, in the four seconds.
        Assert.False(AndroidStudyReloadPolicy.LaterReloadStillDue("a", "b", true, true, Study, false, NativePhase.Error, true));
        Assert.False(AndroidStudyReloadPolicy.LaterReloadStillDue("a", null, false, true, Study, false, NativePhase.Error, true));
        Assert.False(AndroidStudyReloadPolicy.LaterReloadStillDue(null, null, true, true, Study, false, NativePhase.Error, true));
        // The same learner, but the session is no longer theirs to load (blocked owner store).
        Assert.False(AndroidStudyReloadPolicy.LaterReloadStillDue("a", "a", false, true, Study, false, NativePhase.Error, true));
        // Moved on, away, busy, another tab, or Study recovered.
        Assert.False(AndroidStudyReloadPolicy.LaterReloadStillDue("a", "a", true, true, NativeDestination.SignIn, false, NativePhase.Error, true));
        Assert.False(AndroidStudyReloadPolicy.LaterReloadStillDue("a", "a", true, false, Study, false, NativePhase.Error, true));
        Assert.False(AndroidStudyReloadPolicy.LaterReloadStillDue("a", "a", true, true, Study, true, NativePhase.Error, true));
        Assert.False(AndroidStudyReloadPolicy.LaterReloadStillDue("a", "a", true, true, Study, false, NativePhase.Error, false));
        Assert.False(AndroidStudyReloadPolicy.LaterReloadStillDue("a", "a", true, true, Study, false, NativePhase.Ready, true));
    }

    [Fact]
    public void TheShellDisarmsOnAnAccountChangeAndPassesTheOwner()
    {
        // Wiring only; the rules above run as code.
        var shell = Source("AndroidSliceShell.cs");
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(shell,
            @"ReleaseActivity\(\);\s*(//[^\n]*\s*)?_studyReload\.Disarm\(\);").Count);
        var foreground = Source("AndroidSliceShell.Foreground.cs");
        Assert.Contains("_studyReload.Next(HasDashboardOwner(Auth.UserId), _inForeground, Destination,", foreground);
        Assert.Contains("ReloadStudyLaterAsync(Auth.UserId)", foreground);
        Assert.Contains("AndroidStudyReloadPolicy.LaterReloadStillDue(owner, Auth.UserId,", foreground);
    }

    private const NativeDestination Study = NativeDestination.Dashboard;

    private static string Source(string name)
    {
        var root = typeof(AndroidStudyRecoveryContractTests).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "NativeAndroidHeadRoot").Value!;
        return File.ReadAllText(Path.Combine(root, name));
    }
}
