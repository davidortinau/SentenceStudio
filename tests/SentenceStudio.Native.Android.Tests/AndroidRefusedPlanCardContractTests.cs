using System.Reflection;

namespace SentenceStudio.Native.Android.Tests;

/// <summary>
/// A refused Today's Plan card on Android reloads the plan and stays on it with the notice
/// (as on iOS, issue 549), instead of the "no longer available for the active profile" error.
/// The head cannot be built here, so these read the shell sources; the presenter's own
/// behavior is covered in NativeDashboardProjectionTests.
/// </summary>
public sealed class AndroidRefusedPlanCardContractTests
{
    [Fact]
    public void RefusedQuizCardGoesThroughThePresenterReload()
    {
        var shell = Source("AndroidSliceShell.cs");
        var open = Between(shell, "public void OpenQuiz(", "public void OpenChooseOwnQuiz(");
        Assert.Contains("_dashboard.OpenQuizCardAsync(", open);
        Assert.Contains("CloseRefusedQuiz", open);
    }

    [Fact]
    public void RefusedActivityCardGoesThroughThePresenterReload()
    {
        var activities = Source("AndroidSliceShell.Activities.cs");
        var open = Between(activities, "private void OpenPlanCard(", "private void OpenChooseOwnActivity(");
        Assert.Contains("_dashboard.LaunchActivityCardAsync(", open);
        Assert.DoesNotContain("ShowError", open);
        Assert.Contains("_dashboard.OpenActivityCardPageAsync(", activities);
    }

    [Fact]
    public void RefusedCardNoticeIsDrawnAboveTheCards()
    {
        var compose = Source("AndroidSliceShell.Compose.cs");
        var dashboard = Between(compose, "private ComposableNode RenderDashboard(", "RenderPlanCard(card, palette)");
        var notice = dashboard.IndexOf("state.RefusedCard", StringComparison.Ordinal);
        Assert.True(notice >= 0, "the dashboard does not read RefusedCard");
        Assert.Contains("NativeText.CardRefused", dashboard);
        Assert.Contains("native.dashboard.card-refused", dashboard);
    }

    private static string Between(string source, string start, string end)
    {
        var from = source.IndexOf(start, StringComparison.Ordinal);
        Assert.True(from >= 0, $"{start} is not in the source");
        var to = source.IndexOf(end, from, StringComparison.Ordinal);
        Assert.True(to > from, $"{end} does not follow {start}");
        return source[from..to];
    }

    private static string Source(string name)
    {
        var root = typeof(AndroidRefusedPlanCardContractTests).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "NativeAndroidHeadRoot").Value!;
        return File.ReadAllText(Path.Combine(root, name));
    }
}
