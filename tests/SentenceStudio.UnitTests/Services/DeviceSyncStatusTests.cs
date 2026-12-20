using FluentAssertions;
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


    private sealed class SteppedClock : TimeProvider
    {
        public DateTimeOffset Now { get; private set; } = new(2026, 12, 18, 3, 0, 0, TimeSpan.Zero);

        public void Advance() => Now = Now.AddMinutes(1);

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
