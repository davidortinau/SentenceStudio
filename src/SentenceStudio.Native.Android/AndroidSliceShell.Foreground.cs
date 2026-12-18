using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Native;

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

    /// <summary>No quiz or activity is open over Study.</summary>
    private bool IsOnStudyPage => Destination is not (NativeDestination.VocabularyQuiz
        or NativeDestination.QuizSummary or NativeDestination.Activity);

    /// <summary>MainActivity.OnStop: the app is no longer on screen.</summary>
    public void OnLeftForeground() => Post(() =>
    {
        _inForeground = false;
        if (_awayFromForeground)
            return;
        _awayFromForeground = true;
        _leftForegroundAt = Stopwatch.GetTimestamp();
        global::Android.Util.Log.Info("SentenceStudio.Native",
            $"The app left the foreground on tab {_tab} (Study {Dashboard.Phase}, action running: {Busy.Value}).");
    });

    /// <summary>MainActivity.OnStart: the app is on screen again.</summary>
    public void OnReturnedToForeground() => Post(() =>
    {
        _inForeground = true;
        if (!_awayFromForeground)
            return;
        _awayFromForeground = false;
        global::Android.Util.Log.Info("SentenceStudio.Native",
            $"The app returned to the foreground after {Stopwatch.GetElapsedTime(_leftForegroundAt).TotalSeconds:F0} s "
            + $"on tab {_tab} (Study {Dashboard.Phase}, action running: {Busy.Value}).");
        if (_preview || !HasDashboardOwner(Auth.UserId))
            return;
        // Whatever was left unconfirmed while the app was away is tried now.
        _scope?.ServiceProvider.GetService<NativeSyncMonitor>()?.Nudge();
        _studyReload.Returned(_dashboard is not null && IsOnStudyPage
            && (Busy.Value || Dashboard.Phase is NativePhase.Error or NativePhase.Loading));
        ReloadStudyIfDue();
    });

    /// <summary>On the return, when an action ends and when the Study tab is chosen (UI thread).</summary>
    private void ReloadStudyIfDue()
    {
        if (!_studyReload.IsArmed || _disposed || _dashboard is null)
            return;
        switch (_studyReload.Next(_inForeground, IsOnStudyPage, Busy.Value, Dashboard.Phase,
                    _tab == ShellTab.Study))
        {
            case AndroidStudyReload.Now:
                global::Android.Util.Log.Info("SentenceStudio.Native",
                    "Study is loaded again after the app returned to the foreground.");
                RefreshPlan();
                break;
            case AndroidStudyReload.Later:
                _ = ReloadStudyLaterAsync();
                break;
        }
    }

    private async Task ReloadStudyLaterAsync()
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
            if (_disposed || Busy.Value || _dashboard is null || !_inForeground || !IsOnStudyPage
                || _tab != ShellTab.Study || Dashboard.Phase != NativePhase.Error)
                return;
            global::Android.Util.Log.Info("SentenceStudio.Native",
                "Study is loaded once more after the first reload failed.");
            RefreshPlan();
        });
    }
}
