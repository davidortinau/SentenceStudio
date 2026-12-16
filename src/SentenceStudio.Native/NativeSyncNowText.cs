using System.Globalization;

namespace SentenceStudio.Native;

/// <summary>
/// The line under Settings' Sync now row, the same on every native head: what is happening, else
/// why the learner's last Sync now failed, else when the server last confirmed this device's data.
/// </summary>
public static class NativeSyncNowText
{
    public const string SyncNow = "NativeNotice_SyncNow";
    public const string Syncing = "NativeNotice_Syncing";
    public const string LastSynced = "Settings_LastSynced";

    /// <summary>The failure said under the row, or null when the sync was confirmed.</summary>
    public static string? FailureKey(NativeSyncOutcome outcome) => outcome switch
    {
        NativeSyncOutcome.Confirmed => null,
        NativeSyncOutcome.Offline => "NativeNotice_SyncFailedOffline",
        _ => "NativeNotice_SyncFailedServer",
    };

    /// <param name="busy">A Sync now from Settings is running.</param>
    /// <param name="failureKey">The last Settings Sync now's failure, if it failed.</param>
    /// <param name="lastConfirmedAt">The monitor's last confirmed sync for the signed-in owner.</param>
    /// <param name="zone">The learner's time zone (the device's).</param>
    public static string? Caption(bool busy, string? failureKey, DateTimeOffset? lastConfirmedAt,
        DateTimeOffset now, TimeZoneInfo zone, Func<string, string> text)
    {
        if (busy)
            return text(Syncing);
        if (failureKey is not null)
            return text(failureKey);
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
