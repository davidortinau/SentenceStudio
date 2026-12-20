using System.Globalization;
using SentenceStudio.Native;

namespace SentenceStudio.Native.Tests;

public sealed class NativeSyncNowTextTests
{
    private static readonly TimeZoneInfo Chicago = TimeZoneInfo.FindSystemTimeZoneById("America/Chicago");
    private static readonly DateTimeOffset Now = new(2026, 12, 15, 20, 0, 0, TimeSpan.Zero); // 2:00 PM CST

    private static string Text(string key) => key switch
    {
        NativeSyncNowText.Syncing => "Syncing",
        NativeSyncNowText.LastSynced => "Last synced {0}",
        "NativeNotice_SyncFailedOffline" => "Could not sync: this device is offline.",
        "NativeNotice_SyncFailedServer" => "Could not sync: the server is not answering.",
        "NativeNotice_SyncOfflineManyWaiting" => "Couldn't sync: you're offline. {0} changes are waiting.",
        _ => throw new ArgumentOutOfRangeException(nameof(key), key, null),
    };

    // ICU puts a narrow no-break space before AM/PM.
    private static string? Spaced(string? text) => text?.Replace('\u202F', ' ');

    [Theory]
    [InlineData(NativeSyncOutcome.Confirmed, null)]
    [InlineData(NativeSyncOutcome.Offline, "NativeNotice_SyncFailedOffline")]
    [InlineData(NativeSyncOutcome.Unconfirmed, "NativeNotice_SyncFailedServer")]
    // The server took the upload; the download failed: not "the server isn't answering".
    [InlineData(NativeSyncOutcome.DownloadFailed, "NativeNotice_SyncNotArriving")]
    public void FailureKey_NamesWhyTheSyncFailed(NativeSyncOutcome outcome, string? expected) =>
        Assert.Equal(expected, NativeSyncNowText.FailureKey(outcome));

    [Fact]
    public void Caption_SaysSyncing_WhileItRuns()
    {
        Assert.Equal("Syncing", NativeSyncNowText.Caption(true,
            new("NativeNotice_SyncFailedServer", Now), Now, Now, Chicago, Text));
    }

    [Fact]
    public void Caption_SaysTheFailure_OverTheLastConfirmedTime()
    {
        Assert.Equal("Could not sync: this device is offline.", NativeSyncNowText.Caption(false,
            NativeSyncNowText.Failure(NativeSyncOutcome.Offline, Now), Now.AddHours(-1), Now, Chicago, Text));
    }

    [Fact]
    public void Caption_SaysHowManyChangesWait_WhenTheMonitorCountedThem()
    {
        Assert.Equal("Couldn't sync: you're offline. 3 changes are waiting.", NativeSyncNowText.Caption(false,
            NativeSyncNowText.Failure(NativeSyncOutcome.Offline, Now, waitingChanges: 3), null, Now, Chicago, Text));
        Assert.Null(NativeSyncNowText.Failure(NativeSyncOutcome.Confirmed, Now, waitingChanges: 3));
    }

    [Fact]
    public void Caption_DropsTheFailure_WhenALaterSyncIsConfirmed()
    {
        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            // A background sync confirmed a minute after the failed Sync now: 2:01 PM in St. Louis.
            Assert.Equal("Last synced 2:01 PM", Spaced(NativeSyncNowText.Caption(false,
                NativeSyncNowText.Failure(NativeSyncOutcome.Unconfirmed, Now), Now.AddMinutes(1),
                Now.AddMinutes(1), Chicago, Text)));
            Assert.Null(NativeSyncNowText.Failure(NativeSyncOutcome.Confirmed, Now));
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    [Fact]
    public void Caption_IsEmpty_BeforeAnyConfirmedSync()
    {
        Assert.Null(NativeSyncNowText.Caption(false, null, null, Now, Chicago, Text));
    }

    [Fact]
    public void Caption_ShowsLocalTime_TodayAndDateOnAnEarlierDay()
    {
        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            // 7:42 PM UTC is 1:42 PM in St. Louis, the same day.
            Assert.Equal("Last synced 1:42 PM", Spaced(NativeSyncNowText.Caption(false, null,
                new DateTimeOffset(2026, 12, 15, 19, 42, 0, TimeSpan.Zero), Now, Chicago, Text)));
            // 3:05 AM UTC on the 15th is 9:05 PM on the 14th in St. Louis: yesterday, so dated.
            Assert.Equal("Last synced 12/14/2026 9:05 PM", Spaced(NativeSyncNowText.Caption(false, null,
                new DateTimeOffset(2026, 12, 15, 3, 5, 0, TimeSpan.Zero), Now, Chicago, Text)));
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }
}
