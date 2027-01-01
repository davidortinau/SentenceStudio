using System.Reflection;
using SentenceStudio.Native;
using SentenceStudio.Native.Android;

namespace SentenceStudio.Native.Android.Tests;

public sealed class AndroidRoutePolicyTests
{
    [Fact]
    public void DashboardAndResourcesAreTheOnlyBottomTabs()
    {
        Assert.Equal([NativeDestination.Dashboard, NativeDestination.Resources],
            AndroidRoutePolicy.TopLevelDestinations.ToArray());
        Assert.True(AndroidRoutePolicy.UsesBottomTabs);
        Assert.True(AndroidRoutePolicy.IsTopLevel(NativeDestination.TodaysPlan));
        Assert.True(AndroidRoutePolicy.IsTopLevel(NativeDestination.Resources));
        Assert.False(AndroidRoutePolicy.IsTopLevel(NativeDestination.VocabularyQuiz));
        Assert.False(AndroidRoutePolicy.IsTopLevel(NativeDestination.QuizSummary));
        Assert.False(AndroidRoutePolicy.IsTopLevel(NativeDestination.SignIn));
        Assert.False(AndroidRoutePolicy.IsTopLevel(NativeDestination.Onboarding));
    }

    [Fact]
    public void OnlyReadyAuthenticatedDashboardOpensPlan()
    {
        // The start comes first for everybody, and opens Study when nothing is missing.
        Assert.Equal(NativeDestination.Onboarding,
            AndroidRoutePolicy.AfterAuth(new(
                NativePhase.Ready, NativeDestination.Dashboard, "isolated-user")));
        Assert.Equal(NativeDestination.SignIn,
            AndroidRoutePolicy.AfterAuth(new(NativePhase.Ready, NativeDestination.SignIn)));
        Assert.Equal(NativeDestination.SignIn,
            AndroidRoutePolicy.AfterAuth(new(
                NativePhase.PendingSync, NativeDestination.Dashboard,
                "isolated-user", NativeText.ConnectionError)));
        Assert.Equal(NativeDestination.SignIn,
            AndroidRoutePolicy.AfterAuth(new(
                NativePhase.Error, NativeDestination.SignIn,
                ErrorKey: NativeText.InvalidCredentials)));
    }

    [Fact]
    public void OnboardingRemainsAnExplicitNativeDestination()
    {
        Assert.Equal(NativeDestination.Onboarding,
            AndroidRoutePolicy.AfterAuth(new(
                NativePhase.Ready, NativeDestination.Onboarding, "isolated-user")));
    }

    [Fact]
    public void QuizBackAndDoneRespectDurablePresenterDestinations()
    {
        Assert.True(AndroidRoutePolicy.HandlesBack(NativeDestination.VocabularyQuiz));
        Assert.True(AndroidRoutePolicy.HandlesBack(NativeDestination.QuizSummary));
        Assert.False(AndroidRoutePolicy.HandlesBack(NativeDestination.Dashboard));

        Assert.Equal(NativeDestination.QuizSummary,
            AndroidRoutePolicy.AfterQuiz(new(
                NativePhase.Summary, NativeDestination.QuizSummary)));
        Assert.Equal(NativeDestination.Dashboard,
            AndroidRoutePolicy.AfterQuiz(new(
                NativePhase.Ready, NativeDestination.TodaysPlan)));
        Assert.Equal(NativeDestination.VocabularyQuiz,
            AndroidRoutePolicy.AfterQuiz(new(
                NativePhase.Error, NativeDestination.TodaysPlan,
                ErrorKey: NativeText.SaveFailed)));
        Assert.Equal(NativeDestination.Dashboard,
            AndroidRoutePolicy.AfterQuizBack(new(
                NativePhase.Blocked, NativeDestination.VocabularyQuiz,
                ErrorKey: NativeText.QuizUnavailable)));
    }

    [Fact]
    public void ResumeChoiceBackDelegatesToThePresenterAndFollowsItsDestination()
    {
        var root = typeof(AndroidRoutePolicyTests).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "NativeAndroidHeadRoot").Value!;
        var source = File.ReadAllText(Path.Combine(root, "AndroidSliceShell.cs"));
        var handle = HandleBackSlice(source);
        Assert.Contains("BackFromQuiz();", handle);
        var quiz = File.ReadAllText(Path.Combine(root, "AndroidSliceShell.Quiz.cs"));
        var back = SourceSlice.Between(quiz,
            "private void BackFromQuiz()", "private async Task ReportQuizPhotoRenderedAsync(");
        Assert.Contains("await _quiz.BackAsync(cancellationToken)", back);
        Assert.Contains("AndroidQuizTurnPolicy.BackLeavesQuiz(state)", back);
        Assert.Contains("await ApplyQuizStateAsync(state, cancellationToken)", back);
        Assert.DoesNotContain("ExitResumeChoiceWithoutSaving", back);
        Assert.DoesNotContain("SaveSnapshot", back);
        Assert.Equal(NativeDestination.Dashboard,
            AndroidRoutePolicy.AfterQuiz(new(
                NativePhase.Ready, NativeDestination.TodaysPlan)));
    }

    // Issue 415. The slice the test above reads the shell's back handler through, run here on
    // text made for the test with one marker renamed. It must fail by naming that marker; the
    // slice it replaced, source[source.IndexOf(start)..source.IndexOf(end)], threw an
    // ArgumentOutOfRangeException that named neither the marker nor the source.
    [Theory]
    [InlineData(
        "public bool HandleBackRenamed() { BackFromQuiz(); } public void SignIn() { }",
        "start", "public bool HandleBack()")]
    [InlineData(
        "public bool HandleBack() { BackFromQuiz(); } public void SignInRenamed() { }",
        "end", "public void SignIn()")]
    public void TheBackHandlerSliceFailsByNamingAMarkerThatMoved(
        string renamed, string role, string marker)
    {
        var failure = Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => HandleBackSlice(renamed));

        Assert.Contains(
            $"The {role} marker \"{marker}\" was not found in 'source'", failure.Message);
    }

    private static string HandleBackSlice(string source) =>
        SourceSlice.Between(source, "public bool HandleBack()", "public void SignIn()");
}
