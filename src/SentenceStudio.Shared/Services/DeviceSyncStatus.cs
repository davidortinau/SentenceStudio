using System.Globalization;

namespace SentenceStudio.Services;

/// <summary>
/// How a device sync ended. <see cref="DownloadFailed"/>: the server answered this sync's upload,
/// then bringing its changes down failed (DeviceSyncFailure).
/// </summary>
public enum DeviceSyncOutcome { Confirmed, Offline, Failed, DownloadFailed }

/// <summary>
/// What a device that syncs knows about the signed-in learner's last syncs. <see cref="FailingSince"/>
/// is the first failure of the present run of failures; a confirmed sync ends the run.
/// <see cref="WaitingChanges"/> is how many of the learner's changes were still on the device,
/// not yet on the server, when the last failed sync ended; null when unknown.
/// </summary>
public sealed record DeviceSyncState(
    bool Syncing,
    DeviceSyncOutcome? LastOutcome,
    DateTimeOffset? LastConfirmedAt,
    DateTimeOffset? FailingSince,
    int FailedAttempts,
    int? WaitingChanges = null)
{
    public static DeviceSyncState Idle { get; } = new(false, null, null, null, 0);
}

/// <summary>
/// The sync status of a host whose device database syncs with the server (the MAUI apps; the
/// web has no device sync and never registers it, which is how the shared pages know to offer
/// Sync now). The device sync (<c>ActiveProfileDeviceSync</c>, sync v2) records each of its runs
/// here, for the owner that was signed in when the run started. Kept for this run of the app only, per owner: another owner
/// on the same device never sees it. <see cref="Changed"/> is raised on the thread that recorded.
/// </summary>
public sealed class DeviceSyncStatus(TimeProvider? time = null)
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly object _gate = new();
    private string? _owner;
    private DeviceSyncState _state = DeviceSyncState.Idle;

    public event Action? Changed;

    /// <summary>The owner's state; <see cref="DeviceSyncState.Idle"/> for anyone else or no one.</summary>
    public DeviceSyncState For(string? owner)
    {
        if (string.IsNullOrWhiteSpace(owner))
            return DeviceSyncState.Idle;
        lock (_gate)
            return string.Equals(_owner, owner, StringComparison.Ordinal) ? _state : DeviceSyncState.Idle;
    }

    public void Started(string owner) => Update(owner, starts: true, state => state with { Syncing = true });

    /// <summary>A run that ended with no outcome (cancelled): no longer syncing, nothing else known.</summary>
    public void Abandoned(string owner) => Update(owner, starts: false, state => state with { Syncing = false });

    /// <param name="waitingChanges">For a failure: the owner's changes still waiting on the device, when counted.</param>
    public void Finished(string owner, DeviceSyncOutcome outcome, int? waitingChanges = null)
    {
        var now = _time.GetUtcNow();
        Update(owner, starts: false, state => outcome == DeviceSyncOutcome.Confirmed
            ? state with
            {
                Syncing = false, LastOutcome = outcome, LastConfirmedAt = now, FailingSince = null, FailedAttempts = 0,
                WaitingChanges = null
            }
            : state with
            {
                Syncing = false, LastOutcome = outcome,
                FailingSince = state.FailingSince ?? now, FailedAttempts = state.FailedAttempts + 1,
                WaitingChanges = waitingChanges
            });
    }

    private void Update(string owner, bool starts, Func<DeviceSyncState, DeviceSyncState> change)
    {
        if (string.IsNullOrWhiteSpace(owner))
            return;
        lock (_gate)
        {
            var same = string.Equals(_owner, owner, StringComparison.Ordinal);
            // A run that ends after another owner's started is not recorded over theirs.
            if (!same && !starts)
                return;
            // A new owner starts from nothing: the last owner's outcome is not theirs.
            _state = change(same ? _state : DeviceSyncState.Idle);
            _owner = owner;
        }
        Changed?.Invoke();
    }
}

/// <summary>
/// A Settings Sync now that failed: why, and when, so a sync confirmed after it replaces it.
/// <see cref="WaitingChanges"/> fills the {0} of <see cref="Key"/>'s text when it has one.
/// </summary>
public sealed record SyncNowFailure(string Key, DateTimeOffset At, int? WaitingChanges = null);

/// <summary>
/// The line under Settings' Sync now, the same on every client that has one: what is happening,
/// else why the learner's last Sync now failed (until a later sync is confirmed), else when the
/// server last confirmed the data.
/// </summary>
public static class SyncNowText
{
    public const string SyncNow = "NativeNotice_SyncNow";
    public const string Syncing = "NativeNotice_Syncing";
    public const string LastSynced = "Settings_LastSynced";

    /// <summary>
    /// The failure said for a sync that did not confirm, when nothing is known of what waits. A
    /// failed download (<paramref name="download"/>: the server took the upload) is not "the
    /// server isn't answering".
    /// </summary>
    public static string FailureKey(bool offline, bool download = false) =>
        offline ? "NativeNotice_SyncFailedOffline"
        : download ? SyncNoticeText.NotArrivingBody
        : "NativeNotice_SyncFailedServer";

    /// <summary>
    /// The failure said for a sync that did not confirm, with how many changes are still waiting
    /// (<see cref="SyncNoticeText.FailedBodyKey"/>); without a count, <see cref="FailureKey"/>.
    /// A failed download says that the latest changes did not arrive.
    /// </summary>
    public static SyncNowFailure Failure(bool offline, int? waitingChanges, DateTimeOffset at, bool download = false) =>
        waitingChanges is { } waiting && (offline || !download)
            ? new SyncNowFailure(SyncNoticeText.FailedBodyKey(offline, waiting), at, waiting)
            : new SyncNowFailure(FailureKey(offline, download), at);

    /// <param name="busy">A Sync now from Settings is running.</param>
    /// <param name="failure">The last Settings Sync now's failure, if it failed.</param>
    /// <param name="lastConfirmedAt">The last confirmed sync for the signed-in owner.</param>
    /// <param name="zone">The learner's time zone (the device's).</param>
    public static string? Caption(bool busy, SyncNowFailure? failure, DateTimeOffset? lastConfirmedAt,
        DateTimeOffset now, TimeZoneInfo zone, Func<string, string> text)
    {
        if (busy)
            return text(Syncing);
        // A background sync confirmed after the failure answers it.
        if (failure is not null && !(lastConfirmedAt > failure.At))
            return string.Format(CultureInfo.CurrentCulture, text(failure.Key), failure.WaitingChanges ?? 0);
        if (lastConfirmedAt is not { } confirmed)
            return null;
        var local = TimeZoneInfo.ConvertTime(confirmed, zone);
        var today = TimeZoneInfo.ConvertTime(now, zone).Date;
        var when = local.Date == today
            ? local.ToString("t", CultureInfo.CurrentCulture)
            : local.ToString("g", CultureInfo.CurrentCulture);
        return string.Format(CultureInfo.CurrentCulture, text(LastSynced), when);
    }
}

/// <summary>
/// The sync notice's words and when it shows, the same on every client that shows one: why the
/// sync failed (offline, the server, or the download after the server took the upload) and
/// whether anything of the learner's is still waiting on the device to reach the server.
/// </summary>
public static class SyncNoticeText
{
    public const string WaitingTitle = "NativeNotice_SyncWaitingTitle";
    public const string SyncedTitle = "NativeNotice_SyncedTitle";
    public const string SyncedBody = "NativeNotice_SyncedBody";

    /// <summary>A notice that ended because the changes went up while syncing still fails.</summary>
    public const string SentTitle = "NativeNotice_SyncSentTitle";
    public const string SentBody = "NativeNotice_SyncSentBody";

    /// <summary>The learner's other devices' changes may not have arrived (the download fails).</summary>
    public const string NotArrivingBody = "NativeNotice_SyncNotArriving";
    public const string NotArrivingOfflineBody = "NativeNotice_SyncNotArrivingOffline";

    /// <summary>
    /// Failed attempts in a row after which the notice shows with nothing waiting: by then the
    /// learner's other devices' changes may be missing here.
    /// </summary>
    public const int PersistentFailureAttempts = 10;

    /// <summary>The body when the waiting changes could not be counted.</summary>
    public static string WaitingBody(bool offline) =>
        offline ? "NativeNotice_SyncWaitingOffline" : "NativeNotice_SyncWaitingServer";

    /// <summary>
    /// "Couldn't sync", why, and how many changes wait: none, one, or several (the text's {0}).
    /// </summary>
    public static string FailedBodyKey(bool offline, int waitingChanges) => (offline, waitingChanges) switch
    {
        (true, <= 0) => "NativeNotice_SyncOfflineNothingWaiting",
        (true, 1) => "NativeNotice_SyncOfflineOneWaiting",
        (true, _) => "NativeNotice_SyncOfflineManyWaiting",
        (false, <= 0) => "NativeNotice_SyncServerNothingWaiting",
        (false, 1) => "NativeNotice_SyncServerOneWaiting",
        (false, _) => "NativeNotice_SyncServerManyWaiting",
    };

    /// <summary>
    /// The notice's body key: a failed download, or nothing waiting (shown only after
    /// <see cref="PersistentFailureAttempts"/>), says the latest changes did not arrive; else with
    /// a count, <see cref="FailedBodyKey"/>; without, <see cref="WaitingBody"/>.
    /// </summary>
    public static string BodyKey(bool offline, int? waitingChanges, bool download = false) =>
        download && !offline ? NotArrivingBody
        : waitingChanges is 0 ? (offline ? NotArrivingOfflineBody : NotArrivingBody)
        : waitingChanges is { } waiting ? FailedBodyKey(offline, waiting)
        : WaitingBody(offline);

    /// <summary>The notice's body, its count filled in.</summary>
    public static string Body(bool offline, int? waitingChanges, Func<string, string> text, bool download = false) =>
        string.Format(CultureInfo.CurrentCulture, text(BodyKey(offline, waitingChanges, download)), waitingChanges ?? 0);

    /// <summary>
    /// A failed sync is a notice while something is waiting to reach the server (or the count is
    /// unknown): with nothing waiting no work is at risk, and the device tries again after every
    /// change, so an offline learner who only reads would otherwise be told again and again.
    /// After <see cref="PersistentFailureAttempts"/> failures in a row it shows whatever the
    /// count, since the learner's other devices' changes may not be arriving.
    /// </summary>
    public static bool Shows(int? waitingChanges, int failedAttempts) =>
        waitingChanges is not 0 || failedAttempts >= PersistentFailureAttempts;
}
