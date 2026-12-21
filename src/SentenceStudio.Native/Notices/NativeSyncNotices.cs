using System.Globalization;
using SentenceStudio.Native;
using SentenceStudio.Services;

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
            if (status.FailedAttempts < AnnounceAfterFailedAttempts)
                return;
            // Said while something waits, or once failures have gone on long enough that other
            // devices' changes may be missing (SyncNoticeText.Shows). With nothing left on the
            // device before that, the learner's changes reached the server though syncing still
            // fails: the notice ends saying so, not "Synced".
            if (SyncNoticeText.Shows(status.WaitingChanges, status.FailedAttempts))
                _center.Raise(owner, WaitingKey, NativeNoticeKind.Sync, NativeNoticeSeverity.Warning,
                    SyncNoticeText.WaitingTitle,
                    SyncNoticeText.BodyKey(offline: status.LastOutcome == NativeSyncOutcome.Offline,
                        status.WaitingChanges, download: status.LastOutcome == NativeSyncOutcome.DownloadFailed),
                    status.WaitingChanges?.ToString(CultureInfo.InvariantCulture),
                    actions: [NativeNoticeAction.SyncNow]);
            else
                _center.Resolve(owner, WaitingKey, SyncNoticeText.SentTitle, SyncNoticeText.SentBody);
            return;
        }
        // Nothing is failing: a sync just confirmed, or nothing is pending at all. The second
        // covers a notice kept from an earlier run of the app (or from before a sign-in whose
        // own sync cleared the flag): the pending flag is cleared only by a confirmed sync,
        // so the stored notice is over even though this run saw no outcome.
        if (!status.Syncing
            && (status.LastOutcome == NativeSyncOutcome.Confirmed || !status.HasPendingWrites))
            _center.Resolve(owner, WaitingKey, SyncNoticeText.SyncedTitle, SyncNoticeText.SyncedBody);
    }
}
