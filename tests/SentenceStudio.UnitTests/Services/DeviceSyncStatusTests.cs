using System.Globalization;
using FluentAssertions;
using SentenceStudio.Resources.Strings;
using SentenceStudio.Services;

namespace SentenceStudio.UnitTests.Services;

/// <summary>
/// The device sync status the MAUI apps' Sync now and sync notice read (parity plan, "MAUI Sync
/// now and pending notice"): per owner, a run of failures that a confirmed sync ends, and
/// recorded by the device sync (ActiveProfileDeviceSync, tested in the native tests) only where the host registers it.
/// </summary>
public sealed class DeviceSyncStatusTests
{
    private const string OwnerA = "owner-a";
    private const string OwnerB = "owner-b";

    [Fact]
    public void ARunOfFailures_IsCounted_AndAConfirmedSyncEndsIt()
    {
        var clock = new SteppedClock();
        var status = new DeviceSyncStatus(clock);

        status.Started(OwnerA);
        status.For(OwnerA).Syncing.Should().BeTrue();
        status.Finished(OwnerA, DeviceSyncOutcome.Offline);
        var firstFailure = clock.Now;
        clock.Advance();
        status.Finished(OwnerA, DeviceSyncOutcome.Failed);

        var failing = status.For(OwnerA);
        failing.Should().Be(new DeviceSyncState(false, DeviceSyncOutcome.Failed, null, firstFailure, 2));

        clock.Advance();
        status.Finished(OwnerA, DeviceSyncOutcome.Confirmed);
        status.For(OwnerA).Should().Be(new DeviceSyncState(false, DeviceSyncOutcome.Confirmed, clock.Now, null, 0));
    }

    [Fact]
    public void AnotherOwner_SeesNothingOfTheFirsts_AndALateEndOfTheFirstsRunIsNotRecordedOverTheirs()
    {
        var status = new DeviceSyncStatus();
        status.Started(OwnerA);
        status.Finished(OwnerA, DeviceSyncOutcome.Offline);

        status.For(OwnerB).Should().Be(DeviceSyncState.Idle);
        status.For("").Should().Be(DeviceSyncState.Idle);

        status.Started(OwnerA);
        status.Started(OwnerB);
        status.Finished(OwnerA, DeviceSyncOutcome.Confirmed);

        status.For(OwnerB).Should().Be(DeviceSyncState.Idle with { Syncing = true });
        status.For(OwnerA).Should().Be(DeviceSyncState.Idle, "the device moved on to the second owner");
    }

    [Fact]
    public void ACancelledRun_IsNoLongerSyncing_AndRecordsNoOutcome()
    {
        var status = new DeviceSyncStatus();
        status.Started(OwnerA);
        status.Abandoned(OwnerA);

        status.For(OwnerA).Should().Be(DeviceSyncState.Idle);
    }



    [Theory]
    [InlineData(true, "NativeNotice_SyncFailedOffline", "NativeNotice_SyncWaitingOffline")]
    [InlineData(false, "NativeNotice_SyncFailedServer", "NativeNotice_SyncWaitingServer")]
    public void TheWords_NameWhySyncDidNotReachTheServer(bool offline, string failure, string waiting)
    {
        SyncNowText.FailureKey(offline).Should().Be(failure);
        SyncNoticeText.WaitingBody(offline).Should().Be(waiting);
    }

    [Fact]
    public void Caption_DropsTheFailure_OnceALaterSyncIsConfirmed()
    {
        var failedAt = new DateTimeOffset(2026, 12, 15, 20, 0, 0, TimeSpan.Zero);
        var failure = new SyncNowFailure("NativeNotice_SyncFailedServer", failedAt);
        string Text(string key) => key == SyncNowText.LastSynced ? "Last synced {0}" : key;

        SyncNowText.Caption(false, failure, failedAt.AddMinutes(-5), failedAt, TimeZoneInfo.Utc, Text)
            .Should().Be("NativeNotice_SyncFailedServer");
        SyncNowText.Caption(false, failure, failedAt.AddMinutes(1), failedAt.AddMinutes(1), TimeZoneInfo.Utc, Text)
            .Should().StartWith("Last synced ");
    }


    [Theory]
    [InlineData(true, 0, "NativeNotice_SyncOfflineNothingWaiting")]
    [InlineData(true, 1, "NativeNotice_SyncOfflineOneWaiting")]
    [InlineData(true, 3, "NativeNotice_SyncOfflineManyWaiting")]
    [InlineData(false, 0, "NativeNotice_SyncServerNothingWaiting")]
    [InlineData(false, 1, "NativeNotice_SyncServerOneWaiting")]
    [InlineData(false, 12, "NativeNotice_SyncServerManyWaiting")]
    public void TheNotice_SaysWhetherAnythingWaits_NoneOneOrSeveral(bool offline, int waiting, string key)
    {
        // The notice with nothing waiting shows only once failures go on, and says something else.
        if (waiting > 0)
            SyncNoticeText.BodyKey(offline, waiting).Should().Be(key);
        SyncNowText.Failure(offline, waiting, DateTimeOffset.UnixEpoch)
            .Should().Be(new SyncNowFailure(key, DateTimeOffset.UnixEpoch, waiting));
    }

    [Theory]
    [InlineData(true, "NativeNotice_SyncWaitingOffline", "NativeNotice_SyncFailedOffline")]
    [InlineData(false, "NativeNotice_SyncWaitingServer", "NativeNotice_SyncFailedServer")]
    public void WithoutACount_TheWordsStayAsTheyWere(bool offline, string body, string failure)
    {
        SyncNoticeText.BodyKey(offline, null).Should().Be(body);
        SyncNoticeText.Shows(null, 1).Should().BeTrue("what waits is unknown, so it may be the learner's work");
        SyncNowText.Failure(offline, null, DateTimeOffset.UnixEpoch)
            .Should().Be(new SyncNowFailure(failure, DateTimeOffset.UnixEpoch));
    }

    [Theory]
    [InlineData(0, 1, false)]
    [InlineData(0, 9, false)]
    [InlineData(1, 1, true)]
    [InlineData(5, 1, true)]
    // Failures that go on with nothing waiting: other devices' changes may not be arriving.
    [InlineData(0, 10, true)]
    [InlineData(0, 25, true)]
    public void TheNotice_ShowsWhileSomethingWaits_OrOnceFailuresGoOn(int waiting, int failedAttempts, bool shows) =>
        SyncNoticeText.Shows(waiting, failedAttempts).Should().Be(shows);

    [Fact]
    public void AFailedDownload_IsNotTheServerNotAnswering()
    {
        // The server took the upload; bringing its changes down failed.
        SyncNowText.FailureKey(offline: false, download: true).Should().Be(SyncNoticeText.NotArrivingBody);
        SyncNowText.Failure(false, 0, DateTimeOffset.UnixEpoch, download: true)
            .Should().Be(new SyncNowFailure(SyncNoticeText.NotArrivingBody, DateTimeOffset.UnixEpoch));
        SyncNowText.Failure(false, null, DateTimeOffset.UnixEpoch, download: true).Key
            .Should().Be(SyncNoticeText.NotArrivingBody);
        SyncNoticeText.BodyKey(false, 0, download: true).Should().Be(SyncNoticeText.NotArrivingBody);
        SyncNoticeText.BodyKey(false, 2, download: true).Should().Be(SyncNoticeText.NotArrivingBody);
        // Offline says offline, whatever stage it stopped at.
        SyncNowText.Failure(true, 0, DateTimeOffset.UnixEpoch, download: true).Key
            .Should().Be("NativeNotice_SyncOfflineNothingWaiting");
    }

    [Theory]
    [InlineData(true, "NativeNotice_SyncNotArrivingOffline")]
    [InlineData(false, "NativeNotice_SyncNotArriving")]
    public void TheNotice_WithNothingWaiting_SaysOtherDevicesChangesMayBeMissing(bool offline, string key) =>
        SyncNoticeText.BodyKey(offline, 0).Should().Be(key);

    [Theory]
    [InlineData("en", true, "Couldn't get the latest changes: you're offline. Changes from your other devices may not be showing here yet.")]
    [InlineData("en", false, "Couldn't get the latest changes from the server. Changes from your other devices may not be showing here yet.")]
    [InlineData("ko", true, "최신 변경 사항을 받아오지 못했습니다. 이 기기가 오프라인 상태입니다. 다른 기기에서 한 변경 사항이 아직 여기에 표시되지 않을 수 있습니다.")]
    [InlineData("ko", false, "서버에서 최신 변경 사항을 받아오지 못했습니다. 다른 기기에서 한 변경 사항이 아직 여기에 표시되지 않을 수 있습니다.")]
    public void TheLongFailureNotice_ReadsInEnglishAndKorean(string language, bool offline, string expected)
    {
        var culture = CultureInfo.GetCultureInfo(language);
        SyncNoticeText.Body(offline, 0, key => LocalizationManager.Instance.GetString(key, culture))
            .Should().Be(expected);
    }

    [Theory]
    [InlineData("en", true, "Couldn't sync: you're offline.")]
    [InlineData("en", false, "Couldn't sync: the server isn't answering.")]
    [InlineData("ko", true, "동기화하지 못했습니다. 이 기기가 오프라인 상태입니다.")]
    public void TheFailureWithoutACount_HasTheSameStyle(string language, bool offline, string expected) =>
        LocalizationManager.Instance.GetString(SyncNowText.FailureKey(offline), CultureInfo.GetCultureInfo(language))
            .Should().Be(expected);

    [Theory]
    [InlineData("en", true, 0, "Couldn't sync: you're offline. Nothing is waiting to sync.")]
    [InlineData("en", true, 1, "Couldn't sync: you're offline. 1 change is waiting and will sync when you're back online.")]
    [InlineData("en", true, 3, "Couldn't sync: you're offline. 3 changes are waiting and will sync when you're back online.")]
    [InlineData("en", false, 0, "Couldn't sync: the server isn't answering. Nothing is waiting to sync.")]
    [InlineData("en", false, 1, "Couldn't sync: the server isn't answering. 1 change is waiting and will sync when the server answers.")]
    [InlineData("en", false, 4, "Couldn't sync: the server isn't answering. 4 changes are waiting and will sync when the server answers.")]
    [InlineData("ko", true, 0, "동기화하지 못했습니다. 이 기기가 오프라인 상태입니다. 동기화를 기다리는 변경 사항이 없습니다.")]
    [InlineData("ko", true, 1, "동기화하지 못했습니다. 이 기기가 오프라인 상태입니다. 변경 사항 1건이 대기 중이며, 다시 연결되면 동기화됩니다.")]
    [InlineData("ko", true, 3, "동기화하지 못했습니다. 이 기기가 오프라인 상태입니다. 변경 사항 3건이 대기 중이며, 다시 연결되면 동기화됩니다.")]
    [InlineData("ko", false, 0, "동기화하지 못했습니다. 서버가 응답하지 않습니다. 동기화를 기다리는 변경 사항이 없습니다.")]
    [InlineData("ko", false, 1, "동기화하지 못했습니다. 서버가 응답하지 않습니다. 변경 사항 1건이 대기 중이며, 서버가 응답하면 동기화됩니다.")]
    [InlineData("ko", false, 4, "동기화하지 못했습니다. 서버가 응답하지 않습니다. 변경 사항 4건이 대기 중이며, 서버가 응답하면 동기화됩니다.")]
    public void TheWords_ReadInEnglishAndKorean_InTheNoticeAndUnderSyncNow(
        string language, bool offline, int waiting, string expected)
    {
        var culture = CultureInfo.GetCultureInfo(language);
        string Text(string key) => LocalizationManager.Instance.GetString(key, culture);

        // With nothing waiting the notice says something else (it shows only after failures go on).
        if (waiting > 0)
            SyncNoticeText.Body(offline, waiting, Text).Should().Be(expected);
        var failedAt = new DateTimeOffset(2026, 12, 20, 18, 0, 0, TimeSpan.Zero);
        SyncNowText.Caption(false, SyncNowText.Failure(offline, waiting, failedAt), null, failedAt,
            TimeZoneInfo.Utc, Text).Should().Be(expected);
    }

    [Fact]
    public void AFailure_RecordsWhatWaits_AndAConfirmedSyncForgetsIt()
    {
        var status = new DeviceSyncStatus();
        status.Started(OwnerA);
        status.Finished(OwnerA, DeviceSyncOutcome.Offline, waitingChanges: 3);
        status.For(OwnerA).WaitingChanges.Should().Be(3);
        status.For(OwnerB).WaitingChanges.Should().BeNull("another owner sees nothing of the first's");

        status.Finished(OwnerA, DeviceSyncOutcome.Offline, waitingChanges: 4);
        status.For(OwnerA).Should().Match<DeviceSyncState>(state => state.WaitingChanges == 4 && state.FailedAttempts == 2);

        status.Finished(OwnerA, DeviceSyncOutcome.Confirmed);
        status.For(OwnerA).WaitingChanges.Should().BeNull();
    }

    private sealed class SteppedClock : TimeProvider
    {
        public DateTimeOffset Now { get; private set; } = new(2026, 12, 18, 3, 0, 0, TimeSpan.Zero);

        public void Advance() => Now = Now.AddMinutes(1);

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
