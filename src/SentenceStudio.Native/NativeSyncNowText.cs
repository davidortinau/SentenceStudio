using SentenceStudio.Services;

namespace SentenceStudio.Native;

/// <summary>
/// The line under Settings' Sync now on the native heads; the rule is the shared
/// <see cref="SyncNowText"/>, which the web and MAUI Settings read too.
/// </summary>
public static class NativeSyncNowText
{
    public const string SyncNow = SyncNowText.SyncNow;
    public const string Syncing = SyncNowText.Syncing;
    public const string LastSynced = SyncNowText.LastSynced;

    /// <summary>The failure said under the row, or null when the sync was confirmed.</summary>
    public static string? FailureKey(NativeSyncOutcome outcome) =>
        outcome == NativeSyncOutcome.Confirmed
            ? null
            : SyncNowText.FailureKey(offline: outcome == NativeSyncOutcome.Offline);

    /// <inheritdoc cref="SyncNowText.Caption"/>
    public static string? Caption(bool busy, string? failureKey, DateTimeOffset? lastConfirmedAt,
        DateTimeOffset now, TimeZoneInfo zone, Func<string, string> text) =>
        SyncNowText.Caption(busy, failureKey, lastConfirmedAt, now, zone, text);
}
