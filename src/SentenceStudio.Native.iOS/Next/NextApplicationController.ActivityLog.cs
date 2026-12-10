using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Native.Features.ActivityLog;
using SentenceStudio.Services;
using SentenceStudio.Services.Progress;

namespace SentenceStudio.Native.iOS.Next;

/// <summary>
/// Source ApplicationController.ActivityLog: History on the Study toolbar pushes the practice log
/// on the Study stack, on the shared owner-gated <see cref="ActivityLogCoordinator"/>.
/// </summary>
internal sealed partial class NextApplicationController
{
    private ActivityLogCoordinator? _activityLog;

    /// <summary>The open log, or null when the Study page shows.</summary>
    internal ActivityLogCoordinator? ActivityLog => _activityLog is { IsOpen: true } log ? log : null;

    internal ActivityLogState ActivityLogState => ActivityLog?.State
        ?? new(ActivityLogPhase.Closed, [], null, null, false, 8);

    /// <summary>Source DashboardView History: disabled while the shell is busy.</summary>
    internal bool CanOpenActivityLog => !IsBusy && SelectedTab == StudyTab && !IsQuizOpen
        && !IsActivityOpen && !IsStudyPairsOpen && ChooseOwnSelector is null && ActivityLog is null;

    internal void OpenActivityLog()
    {
        if (_disposed || _services is null || !CanOpenActivityLog)
            return;
        var scope = _services.Provider.GetRequiredService<DeviceUserScopeProvider>();
        var expectedOwner = HasAuthenticatedShell ? Auth.UserId : null;
        if (string.IsNullOrWhiteSpace(expectedOwner)
            || !scope.TryGetUserProfileId(out var activeOwner)
            || !string.Equals(expectedOwner, activeOwner, StringComparison.Ordinal))
        {
            _logger?.LogWarning("Activity Log navigation refused an absent or untrusted owner.");
            return;
        }
        _activityLog ??= new ActivityLogCoordinator(
            new ActivityLogReader(
                _services.Provider.GetRequiredService<IServiceScopeFactory>(),
                _services.Provider.GetRequiredService<ILogger<ActivityLogReader>>()),
            scope, _services.Provider.GetRequiredService<ILogger<ActivityLogCoordinator>>());
        _activityLog.Changed -= OnActivityLogChanged;
        _activityLog.Changed += OnActivityLogChanged;
        Run(async () => await _activityLog.OpenAsync(expectedOwner, _lifetime.Token));
    }

    internal void RefreshActivityLog() =>
        RunActivityLog(log => log.RefreshAsync(_lifetime.Token), "refresh");

    internal void FilterActivityLog(ActivityCategory? filter) =>
        RunActivityLog(log => log.FilterAsync(filter, _lifetime.Token), "filter");

    internal void LoadMoreActivityLog() =>
        RunActivityLog(log => log.LoadMoreAsync(_lifetime.Token), "load more");

    internal void SelectActivityLogDay(DateTime date) => ActivityLog?.ToggleDay(date);

    /// <summary>The stack popped the log (Back or the swipe).</summary>
    internal void CloseActivityLog()
    {
        _activityLog?.Close();
        Publish();
    }

    /// <summary>
    /// The coordinator serializes its own reads and drops stale ones, so a read does not hold
    /// the shell's busy gate; its task is observed, not discarded.
    /// </summary>
    private void RunActivityLog(Func<ActivityLogCoordinator, Task> action, string name)
    {
        if (_disposed || ActivityLog is not { } log)
            return;
        action(log).Observe(error =>
            _logger?.LogError(error, "Activity Log {Action} failed.", name));
    }

    private void OnActivityLogChanged() => OnMain(Publish);

    private void ReleaseActivityLog()
    {
        if (_activityLog is not { } log)
            return;
        _activityLog = null;
        log.Changed -= OnActivityLogChanged;
        log.Dispose();
    }
}
