using System.Runtime.CompilerServices;
using SentenceStudio.Native.iOS.App;

namespace SentenceStudio.Native.iOS.Tests;

/// <summary>
/// The Captain's phone, 2026-11-30 9:41 PM CST: Done on the quiz was shown as "an unexpected
/// error" on Study. The app's log named it: "Back navigation is disabled while this operation
/// is in progress", thrown by the stack when the scene, drawn again for Study's "loading"
/// while the action that left the quiz was still running, tried to pop the quiz page. Saying
/// so then drew the scene again and threw the same way inside the failure handler.
/// </summary>
public sealed class NativeClosedPagePopContractTests
{
    [Theory]
    // An action is running and the page is on the stack: wait.
    [InlineData(false, 1, true)]
    [InlineData(false, 3, true)]
    // The action has ended: pop now.
    [InlineData(true, 1, false)]
    // Nothing is on the stack (the system's Back already took it): nothing to wait for.
    [InlineData(false, 0, false)]
    [InlineData(true, 0, false)]
    public void APageTheAppClosedWaitsForTheRunningActionToEnd(
        bool canNavigateBack, int depth, bool waits) =>
        Assert.Equal(waits, ApplicationFormRoutes.MustWaitToPopClosedPage(canNavigateBack, depth));

    [Fact]
    public void TheQuizAndTheActivityAskBeforeTheyPop()
    {
        var quiz = Source("App/ApplicationScene.cs");
        var pop = quiz.IndexOf("_dashboardStack.Pop();\n            _quizSlot = null;", StringComparison.Ordinal);
        Assert.True(pop > 0, "The quiz's pop was not found.");
        Assert.Contains("ApplicationFormRoutes.MustWaitToPopClosedPage(", quiz[(pop - 320)..pop]);

        var activity = Source("App/ApplicationScene.Activities.cs");
        var loop = activity.IndexOf(
            "for (var index = 0; index < depth && _dashboardStack.NavigationPath.Count > 0; index++)",
            StringComparison.Ordinal);
        Assert.True(loop > 0, "The activity's pop was not found.");
        var wait = activity.LastIndexOf("ApplicationFormRoutes.MustWaitToPopClosedPage(", loop,
            StringComparison.Ordinal);
        Assert.True(wait > 0 && loop - wait < 700, "The activity pops without asking.");
        // The references are let go only with the pop: let go earlier, the next update would
        // find no page to pop and leave it on the stack.
        Assert.True(wait < activity.IndexOf("_activitySlot = null;", wait, StringComparison.Ordinal));

        // The resource form: Sam closes one opened from Study inside the action that starts a
        // quiz or an activity (review of this change).
        var form = quiz.IndexOf("_libraryStack.Pop();\n            DropFormReferences();", StringComparison.Ordinal);
        Assert.True(form > 0, "The resource form's pop was not found.");
        Assert.Contains("ApplicationFormRoutes.MustWaitToPopClosedPage(", quiz[(form - 260)..form]);
    }

    [Fact]
    public void ASceneThatCannotBeDrawnNeverFailsALoadOrTheHandlingOfAFailure()
    {
        // Study's progress is raised from inside the presenter's load.
        var progress = Source("App/ApplicationController.DashboardEntries.cs");
        Assert.Contains("\"Native iOS render of Study's progress failed.\"", progress);
        // The failure handler runs in a task nobody awaits.
        var controller = Source("App/ApplicationController.cs");
        var handler = controller.IndexOf("OnShellActionFailed(ex);", StringComparison.Ordinal);
        var logged = controller.IndexOf("\"Native iOS failure handling failed.\"", StringComparison.Ordinal);
        var cleared = controller.IndexOf("_busy = false;", handler, StringComparison.Ordinal);
        Assert.True(handler > 0 && handler < logged && logged < cleared);
    }

    private static string Source(string relative) => File.ReadAllText(Path.Combine(HeadPath, relative));

    private static string HeadPath => Path.GetFullPath(Path.Combine(
        Path.GetDirectoryName(CurrentFile())!, "../../src/SentenceStudio.Native.iOS"));

    private static string CurrentFile([CallerFilePath] string path = "") => path;
}
