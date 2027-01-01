using System.Diagnostics;
using CoreFoundation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Maui.Networking;
using Microsoft.SwiftUI;
using SentenceStudio.Native.Adapters;
using SentenceStudio.Native.iOS.Platform;

namespace SentenceStudio.Native.iOS.App;

/// <summary>The tab shell and the scene phase (source ApplicationController.Library/Recovery).</summary>
/// <remarks>
/// Coming back to the app reloads a Study whose load the trip away broke, without being asked:
/// at once, and once more a few seconds later if the network was not up yet. A healthy Study is
/// never reloaded behind the learner's back.
/// </remarks>
internal sealed partial class AppController
{
    internal const string StudyTab = "native.tab.study";
    internal const string SettingsTab = "native.tab.settings";

    /// <summary>The wait before the second automatic reload (the radio may not be up at the return).</summary>
    private static readonly TimeSpan SecondReloadDelay = TimeSpan.FromSeconds(4);

    private NativeSyncMonitor? _syncMonitor;
    private NativeConnections? _connections;
    private SwiftUIScenePhase _scenePhase = SwiftUIScenePhase.Active;
    private bool _awayFromForeground;
    private bool _studyReloadArmed;
    private long _leftForegroundAt;
    private int _studyReloadsLeft;

    internal string SelectedTab { get; private set; } = StudyTab;

    private bool IsOnStudyPage => !IsQuizOpen && !IsActivityOpen && !IsStudyPairsOpen;

    internal void SelectTab(string tab)
    {
        if (!HasAuthenticatedShell || SelectedTab == tab)
            return;
        // Source ApplicationScene: Sam's slot opens Sam over the current tab and is never selected.
        if (tab == SamTab)
        {
            OpenSamFromTab();
            Publish();
            return;
        }
        SelectedTab = tab is SettingsTab or LibraryTab ? tab : StudyTab;
        if (SelectedTab == LibraryTab)
            OnLibrarySelected();
        if (SelectedTab == SettingsTab)
        {
            OnSettingsSelected();
            RefreshIntroductions();
        }
        // A Study whose load the trip away broke is reloaded once the learner is looking at it.
        if (SelectedTab == StudyTab)
        {
            ReloadStudyIfDue();
            RefreshStudyWordCounts();
        }
        Publish();
    }

    // Words added, deleted or marked in the Library: the header's counts follow, without a reload of the plan.
    private void RefreshStudyWordCounts()
    {
        if (_dashboard is not { } dashboard || Dashboard.Phase is NativePhase.Loading or NativePhase.Blocked)
            return;
        if (Dashboard.IsNewUser)
        {
            ReloadStudyOfNewLearner();
            return;
        }
        ReadAsync().Observe(error => _logger?.LogWarning(error, "Study's word counts could not be read again."));

        async Task ReadAsync()
        {
            var state = await dashboard.RefreshVocabularyAsync(_lifetime.Token);
            if (_disposed || !ReferenceEquals(_dashboard, dashboard) || state.VocabSummary is not { } summary
                || summary == Dashboard.VocabSummary)
                return;
            Dashboard = Dashboard with { VocabSummary = summary };
            Publish();
        }
    }

    private void StartSyncMonitor(IServiceProvider provider)
    {
        _connections = provider.GetService<NativeConnections>();
        Connectivity.Current.ConnectivityChanged += OnConnectivityChanged;
        _syncMonitor = provider.GetRequiredService<NativeSyncMonitor>();
        _syncMonitor.Changed += OnSyncChanged;
    }

    private void OnConnectivityChanged(object? sender, ConnectivityChangedEventArgs change) => _connections?.Renew();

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
                _logger?.LogInformation(
                    "The app left the foreground on tab {Tab} (Study {StudyPhase}, action running: {Busy}).",
                    SelectedTab, Dashboard.Phase, IsBusy);
                // A suspended app sends nothing: the waiting warnings and errors go now.
                NativeTelemetry.FlushOnLeavingForeground();
                (_activity as IActivitySuspends)?.Suspend();
                LeftForeground?.Invoke();
            }
            _awayFromForeground = true;
            return;
        }
        if (phase != SwiftUIScenePhase.Active)
            return;
        // Airplane mode is switched in Control Center or Settings, and a suspended app loses its connections.
        _connections?.Renew();
        // Also after an alert or the app switcher: it stood still meanwhile, or the learner's day is another one.
        FollowStudyMountain(again: true);
        // With the same words nothing is raised for them, and what came in half goes on from here.
        StudyMountainChanged?.Invoke();
        if (!_awayFromForeground)
            return;
        _awayFromForeground = false;
        _logger?.LogInformation(
            "The app returned to the foreground after {AwaySeconds:F0} s on tab {Tab} (Study {StudyPhase}, action running: {Busy}).",
            Stopwatch.GetElapsedTime(_leftForegroundAt).TotalSeconds,
            SelectedTab, Dashboard.Phase, IsBusy);
        // Whatever was left unconfirmed when the app was suspended is tried now.
        _syncMonitor?.Nudge();
        // Armed only by what the trip away could have broken: a Study load that was running,
        // or one that had already failed.
        _studyReloadArmed = _dashboard is not null && HasAuthenticatedShell && IsOnStudyPage
            && (IsBusy || Dashboard.Phase is NativePhase.Error or NativePhase.Loading);
        _studyReloadsLeft = 2;
        ReloadStudyIfDue();
    }

    /// <summary>
    /// Reloads a Study that shows the failure the trip away left. Run on the return, each time
    /// an action ends, and when the Study tab is chosen: the reload waits for the learner to
    /// look at Study, so it never holds up another screen.
    /// </summary>
    private void ReloadStudyIfDue()
    {
        if (!_studyReloadArmed || _disposed || _dashboard is null
            || _scenePhase != SwiftUIScenePhase.Active)
            return;
        if (!IsOnStudyPage)
        {
            // The learner went on into an activity or the quiz: what Study does later is theirs.
            _studyReloadArmed = false;
            return;
        }
        if (IsBusy || Dashboard.Phase == NativePhase.Loading)
            return;
        if (Dashboard.Phase != NativePhase.Error)
        {
            _studyReloadArmed = false;
            return;
        }
        if (SelectedTab != StudyTab)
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
            if (_disposed || IsBusy || _dashboard is null
                || _scenePhase != SwiftUIScenePhase.Active
                || !IsOnStudyPage
                || SelectedTab != StudyTab
                || Dashboard.Phase != NativePhase.Error)
                return;
            _logger?.LogInformation("Study is loaded once more after the first reload failed.");
            RefreshDashboard();
        });
    }
}
