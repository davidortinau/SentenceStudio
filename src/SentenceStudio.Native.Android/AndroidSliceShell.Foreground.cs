using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Native;
using SentenceStudio.Native.Adapters;

namespace SentenceStudio.Native.Android;

/// <summary>
/// Leaving and returning to the app (iOS AppController.Shell OnScenePhaseChanged): on the return
/// sync is asked to try what was left unconfirmed, and a Study load the trip away broke is loaded
/// again (<see cref="AndroidStudyReloadPolicy"/>).
/// </summary>
internal sealed partial class AndroidSliceShell
{
    private readonly AndroidStudyReloadPolicy _studyReload = new();
    private bool _inForeground = true;
    private bool _awayFromForeground;
    private long _leftForegroundAt;

    /// <summary>No quiz or activity is open over Study, and it is not Sign In or onboarding.</summary>
    private bool IsOnStudyPage => AndroidStudyReloadPolicy.IsStudyPage(Destination);

    /// <summary>MainActivity.OnStop: the app is no longer on screen.</summary>
    public void OnLeftForeground() => Post(() =>
    {
        _inForeground = false;
        if (_awayFromForeground)
            return;
        _awayFromForeground = true;
        _leftForegroundAt = Stopwatch.GetTimestamp();
        SuspendDailyReview();
        PauseOverTime();
        ShellLog.LogInformation(
            "The app left the foreground on tab {Tab} (Study {StudyPhase}, action running: {Busy}).",
            _tab, Dashboard.Phase, Busy.Value);
    });

    /// <summary>MainActivity.OnStart: the app is on screen again.</summary>
    public void OnReturnedToForeground() => Post(() =>
    {
        _inForeground = true;
        if (!_awayFromForeground)
            return;
        _awayFromForeground = false;
        ShellLog.LogInformation(
            "The app returned to the foreground after {AwaySeconds:F0} s on tab {Tab} (Study {StudyPhase}, action running: {Busy}).",
            Stopwatch.GetElapsedTime(_leftForegroundAt).TotalSeconds, _tab, Dashboard.Phase, Busy.Value);
        if (_preview || !HasDashboardOwner(Auth.UserId))
            return;
        // Whatever was left unconfirmed while the app was away is tried now.
        _scope?.ServiceProvider.GetService<NativeSyncMonitor>()?.Nudge();
        _studyReload.Returned(_dashboard is not null && IsOnStudyPage
            && (Busy.Value || Dashboard.Phase is NativePhase.Error or NativePhase.Loading));
        ReloadStudyIfDue();
    });

    /// <summary>The next request opens its own connection; one under way goes on (any thread).</summary>
    public void OnNetworkChanged() => Post(() =>
    {
        ShellLog.LogInformation("The network changed: the next requests open new connections.");
        _scope?.ServiceProvider.GetService<NativeConnections>()?.Renew();
    });

    /// <summary>On the return, when an action ends and when the Study tab is chosen (UI thread).</summary>
    private void ReloadStudyIfDue()
    {
        if (!_studyReload.IsArmed || _disposed || _dashboard is null)
            return;
        switch (_studyReload.Next(HasDashboardOwner(Auth.UserId), _inForeground, Destination,
                    Busy.Value, Dashboard.Phase, _tab == ShellTab.Study))
        {
            case AndroidStudyReload.Now:
                ShellLog.LogInformation("Study is loaded again after the app returned to the foreground.");
                RefreshPlan();
                break;
            case AndroidStudyReload.Later:
                _ = ReloadStudyLaterAsync(Auth.UserId);
                break;
        }
    }

    private async Task ReloadStudyLaterAsync(string? owner)
    {
        try
        {
            await Task.Delay(AndroidStudyReloadPolicy.SecondReloadDelay, _lifetime.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        Post(() =>
        {
            if (_disposed || _dashboard is null
                || !AndroidStudyReloadPolicy.LaterReloadStillDue(owner, Auth.UserId,
                    HasDashboardOwner(Auth.UserId), _inForeground, Destination, Busy.Value,
                    Dashboard.Phase, _tab == ShellTab.Study))
                return;
            ShellLog.LogInformation("Study is loaded once more after the first reload failed.");
            RefreshPlan();
        });
    }
}
