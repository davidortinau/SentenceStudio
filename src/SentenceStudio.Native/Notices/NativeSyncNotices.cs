using SentenceStudio.Native;

namespace SentenceStudio.Native.Notices;

/// <summary>
/// Turns the sync monitor's status into the one sync notice. A sync that fails is retried
/// quietly first; only after several failed attempts in a row (about a minute) does the learner
/// hear about it, and the notice resolves by itself when a sync confirms.
/// </summary>
public sealed class NativeSyncNotices : IDisposable
{
    public const string WaitingKey = "sync.waiting";

    /// <summary>Attempts at 0, 5, 20 and 50 seconds have failed by the time the notice appears.</summary>
    internal const int AnnounceAfterFailedAttempts = 4;

    private readonly NativeSyncMonitor _monitor;
    private readonly NativeNoticeCenter _center;

    public NativeSyncNotices(NativeSyncMonitor monitor, NativeNoticeCenter center)
    {
        _monitor = monitor;
        _center = center;
        _monitor.Changed += Apply;
    }

    public void Dispose() => _monitor.Changed -= Apply;

    internal void Apply(string owner, NativeSyncStatus status)
    {
        if (string.IsNullOrEmpty(owner))
            return;
        if (status.FailingSince is not null)
        {
            if (status.FailedAttempts >= AnnounceAfterFailedAttempts)
                _center.Raise(owner, WaitingKey, NativeNoticeKind.Sync, NativeNoticeSeverity.Warning,
                    "NativeNotice_SyncWaitingTitle",
                    status.LastOutcome == NativeSyncOutcome.Offline
                        ? "NativeNotice_SyncWaitingOffline" : "NativeNotice_SyncWaitingServer",
                    actions: [NativeNoticeAction.SyncNow, NativeNoticeAction.AskSam]);
            return;
        }
        if (status is { LastOutcome: NativeSyncOutcome.Confirmed, Syncing: false })
            _center.Resolve(owner, WaitingKey, "NativeNotice_SyncedTitle", "NativeNotice_SyncedBody");
    }
}
