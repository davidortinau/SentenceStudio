using System.Diagnostics;
using CoreFoundation;
using Microsoft.Extensions.Logging;
using Microsoft.SwiftUI;
using SentenceStudio.Native.iOS.Platform;
using SentenceStudio.Native.Notices;

namespace SentenceStudio.Native.iOS.App;

/// <summary>
/// What the app does about a failure the learner did not cause (Captain, 2026-11-30: "Unable to
/// load plan: An unexpected error occurred" sat on Study for eleven minutes after the phone
/// suspended the app mid-request, and said nothing he could act on).
/// </summary>
/// <remarks>
/// A request that was cut off is named as that, never as an unexpected plan error. An error no
/// screen recognises says so plainly and is kept as a notice with its types, so the detail is
/// not lost with the message. Coming back to the app reloads a Study whose load the trip away
/// broke, without being asked: at once, and once more a few seconds later if the network was
/// not up yet.
/// </remarks>
internal sealed partial class ApplicationController
{
    /// <summary>The wait before the second automatic reload (the radio may not be up at the return).</summary>
    private static readonly TimeSpan SecondReloadDelay = TimeSpan.FromSeconds(4);

    private SwiftUIScenePhase _scenePhase = SwiftUIScenePhase.Unknown;
    private bool _awayFromForeground;
    private bool _studyReloadArmed;
    private long _leftForegroundAt;
    private int _studyReloadsLeft;

    /// <summary>The scene's phase, from SwiftUI, on the main thread.</summary>
    internal void OnScenePhaseChanged(SwiftUIScenePhase phase)
    {
        if (_disposed)
            return;
        _scenePhase = phase;
        if (phase == SwiftUIScenePhase.Background)
        {
            if (!_awayFromForeground)
            {
                _leftForegroundAt = Stopwatch.GetTimestamp();
                // What was running when the app left is what the system may cut off.
                _logger?.LogInformation(
                    "The app left the foreground at {Destination} on tab {Tab} (Study {StudyPhase}, action running: {Busy}).",
                    _destination, NativeTabs.Name(_selectedTab), _dashboardState.Phase, _busy || _dashboardRefreshing);
                // A suspended app sends nothing: the warnings and errors waiting in the
                // export's batch go now, off this thread.
                NativeTelemetry.FlushOnLeavingForeground();
            }
            _awayFromForeground = true;
            return;
        }
        if (phase != SwiftUIScenePhase.Active || !_awayFromForeground)
            return;
        _awayFromForeground = false;
        _logger?.LogInformation(
            "The app returned to the foreground after {AwaySeconds:F0} s at {Destination} on tab {Tab} (Study {StudyPhase}, action running: {Busy}).",
            Stopwatch.GetElapsedTime(_leftForegroundAt).TotalSeconds,
            _destination, NativeTabs.Name(_selectedTab), _dashboardState.Phase, _busy || _dashboardRefreshing);
        // Whatever was left unconfirmed when the app was suspended is tried now.
        _syncMonitor?.Nudge();
        // Armed only by what the trip away could have broken: a Study load that was running,
        // or one that had already failed. A healthy Study is never reloaded behind the
        // learner's back, and a failure they cause later is theirs to retry.
        _studyReloadArmed = _dashboard is not null && _destination == NativeDestination.Dashboard
            && (_busy || _dashboardRefreshing
                || _dashboardState.Phase is NativePhase.Error or NativePhase.Loading);
        _studyReloadsLeft = 2;
        ReloadStudyIfDue();
    }

    /// <summary>
    /// Reloads a Study that is showing the failure the trip away left. Run on the return, each
    /// time a load ends (the cut-off request may report only after the app is active again,
    /// however long that takes), and when the Study tab is chosen: the reload waits for the
    /// learner to be looking at Study, so it never holds up another screen.
    /// </summary>
    private void ReloadStudyIfDue()
    {
        if (!_studyReloadArmed || _disposed || _dashboard is null
            || _scenePhase != SwiftUIScenePhase.Active)
            return;
        if (_destination != NativeDestination.Dashboard)
        {
            // The learner went on into an activity or the quiz: what Study does later is
            // theirs, not the trip away's.
            _studyReloadArmed = false;
            return;
        }
        // The load in flight calls back here when it ends.
        if (_busy || _dashboardRefreshing || _dashboardState.Phase == NativePhase.Loading)
            return;
        if (_dashboardState.Phase != NativePhase.Error)
        {
            // It loaded (or is blocked for the owner): nothing to recover.
            _studyReloadArmed = false;
            return;
        }
        if (_selectedTab != NativeTabs.Study)
            return;
        if (_studyReloadsLeft == 2)
        {
            _studyReloadsLeft = 1;
            _logger?.LogInformation("Study is loaded again after the app returned to the foreground.");
            RefreshDashboard();
            return;
        }
        // The first reload failed too. One more, a little later, and then it is the learner's.
        _studyReloadArmed = false;
        if (_studyReloadsLeft != 1)
            return;
        _studyReloadsLeft = 0;
        DispatchQueue.MainQueue.DispatchAfter(new DispatchTime(DispatchTime.Now, SecondReloadDelay), () =>
        {
            if (_disposed || _busy || _dashboardRefreshing || _dashboard is null
                || _scenePhase != SwiftUIScenePhase.Active
                || _destination != NativeDestination.Dashboard
                || _selectedTab != NativeTabs.Study
                || _dashboardState.Phase != NativePhase.Error)
                return;
            _logger?.LogInformation("Study is loaded once more after the first reload failed.");
            RefreshDashboard();
        });
    }

    /// <summary>
    /// An action in the tab shell threw what nothing recognised. On Study the page says what
    /// happened and offers Retry, and the presenter's own state becomes the failure too, so no
    /// section is left loading. On another tab Study is not blamed: the shell says the action
    /// did not work. A cut-off request is said as that; any other error is kept as a notice
    /// with its types (never its message, which can carry request details).
    /// </summary>
    private void OnShellActionFailed(Exception exception)
    {
        var interrupted = NativeConnectionFailure.Is(exception, _lifetime.Token);
        var onStudy = _selectedTab == NativeTabs.Study;
        // The exception itself is in the line before this one (RunSafelyAsync); this one
        // says what the learner was shown for it.
        _logger?.LogWarning(
            "The failed action ({Failure}) was shown as {Shown} on tab {Tab}; kept as a notice: {Noticed}.",
            NativeConnectionFailure.Describe(exception),
            interrupted ? "a cut-off connection" : "an unknown error",
            NativeTabs.Name(_selectedTab), !interrupted);
        if (onStudy)
        {
            var key = interrupted ? NativeText.ConnectionInterrupted : NativeText.SomethingWentWrong;
            _dashboardState = _dashboard?.ReportFailure(key) ?? _dashboardState with
            {
                Phase = NativePhase.Error, ErrorKey = key, StatisticsLoading = false
            };
        }
        if (!interrupted)
            _notices?.Record(onStudy ? "problem.study" : "problem.app", NativeNoticeKind.Problem,
                onStudy ? "NativeNotice_StudyProblemTitle" : "NativeNotice_ProblemTitle",
                "NativeNotice_ProblemBody", NativeConnectionFailure.Describe(exception));
        if (!onStudy)
            ShowShellNotice(Text(interrupted
                ? "NativeCommon_ActionInterrupted" : "NativeCommon_ActionFailed"));
    }
}
