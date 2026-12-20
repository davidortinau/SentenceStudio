using System.Globalization;

namespace SentenceStudio.Services;

/// <summary>How a device sync ended.</summary>
public enum DeviceSyncOutcome { Confirmed, Offline, Failed }

/// <summary>
/// What a device that syncs knows about the signed-in learner's last syncs. <see cref="FailingSince"/>
/// is the first failure of the present run of failures; a confirmed sync ends the run.
/// </summary>
public sealed record DeviceSyncState(
    bool Syncing,
    DeviceSyncOutcome? LastOutcome,
    DateTimeOffset? LastConfirmedAt,
    DateTimeOffset? FailingSince,
    int FailedAttempts)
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

    public void Finished(string owner, DeviceSyncOutcome outcome)
    {
        var now = _time.GetUtcNow();
        Update(owner, starts: false, state => outcome == DeviceSyncOutcome.Confirmed
            ? state with { Syncing = false, LastOutcome = outcome, LastConfirmedAt = now, FailingSince = null, FailedAttempts = 0 }
            : state with
            {
                Syncing = false, LastOutcome = outcome,
                FailingSince = state.FailingSince ?? now, FailedAttempts = state.FailedAttempts + 1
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
/// </summary>
public sealed record SyncNowFailure(string Key, DateTimeOffset At);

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

    /// <summary>The failure said for a sync that did not confirm.</summary>
    public static string FailureKey(bool offline) =>
        offline ? "NativeNotice_SyncFailedOffline" : "NativeNotice_SyncFailedServer";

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
            return text(failure.Key);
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

/// <summary>The sync notice's words, the same on every client that shows one.</summary>
public static class SyncNoticeText
{
    public const string WaitingTitle = "NativeNotice_SyncWaitingTitle";
    public const string SyncedTitle = "NativeNotice_SyncedTitle";
    public const string SyncedBody = "NativeNotice_SyncedBody";

    public static string WaitingBody(bool offline) =>
        offline ? "NativeNotice_SyncWaitingOffline" : "NativeNotice_SyncWaitingServer";
}
