using Microsoft.Extensions.Logging;
using Microsoft.SwiftUI;
using SentenceStudio.Native.Notices;

namespace SentenceStudio.Native.iOS.App;

/// <summary>
/// What Study does about a failure the learner did not cause (Captain, 2026-11-30: "Unable to
/// load plan: An unexpected error occurred" sat on Study for eleven minutes after the phone
/// suspended the app mid-request, and said nothing he could act on).
/// </summary>
/// <remarks>
/// A request that was cut off is named as that, never as an unexpected plan error. An error no
/// screen recognises says so plainly, keeps Retry, and is kept as a notice with its type, so
/// the detail is not lost with the message. Coming back to the app reloads a Study that is
/// showing a failure, once, without being asked.
/// </remarks>
internal sealed partial class ApplicationController
{
    /// <summary>An error that lands this soon after coming back belongs to the trip away.</summary>
    private static readonly TimeSpan ReturnRetryWindow = TimeSpan.FromSeconds(20);

    private SwiftUIScenePhase _scenePhase = SwiftUIScenePhase.Unknown;
    private bool _awayFromForeground;
    private long _returnedAt;
    private bool _returnRetryUsed = true;

    /// <summary>The scene's phase, from SwiftUI, on the main thread.</summary>
    internal void OnScenePhaseChanged(SwiftUIScenePhase phase)
    {
        if (_disposed)
            return;
        _scenePhase = phase;
        if (phase == SwiftUIScenePhase.Background)
        {
            _awayFromForeground = true;
            return;
        }
        if (phase != SwiftUIScenePhase.Active || !_awayFromForeground)
            return;
        _awayFromForeground = false;
        _returnedAt = System.Diagnostics.Stopwatch.GetTimestamp();
        _returnRetryUsed = false;
        // Whatever was left unconfirmed when the app was suspended is tried now.
        _syncMonitor?.Nudge();
        RetryStudyAfterReturnIfDue();
    }

    /// <summary>
    /// Study is showing a failed load and the app has just come back: load it again, once per
    /// return. Also run when an action ends, because a request cut off by the suspension can
    /// report its failure a moment after the app is active again.
    /// </summary>
    private void RetryStudyAfterReturnIfDue()
    {
        if (_disposed || _busy || _returnRetryUsed || _dashboard is null
            || _scenePhase != SwiftUIScenePhase.Active
            || _destination != NativeDestination.Dashboard
            || _dashboardState.Phase != NativePhase.Error
            || System.Diagnostics.Stopwatch.GetElapsedTime(_returnedAt) > ReturnRetryWindow)
            return;
        _returnRetryUsed = true;
        _logger?.LogInformation("Study is loaded again after the app returned to the foreground.");
        RefreshDashboard();
    }

    /// <summary>
    /// An action on Study threw what nothing recognised. A cut-off request is said as that; any
    /// other error is said plainly and kept as a notice with its type (never its message, which
    /// can carry request details). Either way Retry is offered and no section is left loading.
    /// </summary>
    private void OnStudyActionFailed(Exception exception)
    {
        var interrupted = NativeConnectionFailure.Is(exception, _lifetime.Token);
        _dashboardState = _dashboardState with
        {
            Phase = NativePhase.Error,
            ErrorKey = interrupted ? NativeText.ConnectionInterrupted : NativeText.SomethingWentWrong,
            StatisticsLoading = false
        };
        if (!interrupted)
            _notices?.Record("problem.study", NativeNoticeKind.Problem,
                "NativeNotice_StudyProblemTitle", "NativeNotice_ProblemBody",
                exception.GetType().Name);
    }
}
