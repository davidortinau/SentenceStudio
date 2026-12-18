using CoreSync;
using FluentAssertions;
using CoreSync.Http.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using SentenceStudio.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.UnitTests.Abstractions;

namespace SentenceStudio.UnitTests.Services;

/// <summary>
/// The device sync status the MAUI apps' Sync now and sync notice read (parity plan, "MAUI Sync
/// now and pending notice"): per owner, a run of failures that a confirmed sync ends, and
/// recorded by <see cref="SyncService"/> only where the host registers it.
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

    [Fact]
    public async Task SyncService_RecordsAFailedRunForTheSignedInOwner_AsOfflineWhenTheDeviceIsOffline()
    {
        var preferences = new FakePreferences();
        preferences.Set(UserProfileRepository.ActiveProfileIdKey, OwnerA);
        var offline = new Mock<IConnectivityService>();
        offline.SetupGet(connectivity => connectivity.IsInternetAvailable).Returns(false);
        using var services = new ServiceCollection()
            .AddSingleton<DeviceSyncStatus>()
            .AddSingleton<IPreferencesService>(preferences)
            .AddSingleton(offline.Object)
            .BuildServiceProvider();
        var sync = FailingSync(services);
        var status = services.GetRequiredService<DeviceSyncStatus>();

        await sync.TriggerSyncAsync();
        status.For(OwnerA).Should().Match<DeviceSyncState>(state =>
            state.LastOutcome == DeviceSyncOutcome.Offline && state.FailedAttempts == 1 && !state.Syncing);

        offline.SetupGet(connectivity => connectivity.IsInternetAvailable).Returns(true);
        await Assert.ThrowsAnyAsync<Exception>(() =>
            ((IRemoteSyncCompletion)sync).SynchronizeForReadinessAsync(CancellationToken.None));
        status.For(OwnerA).Should().Match<DeviceSyncState>(state =>
            state.LastOutcome == DeviceSyncOutcome.Failed && state.FailedAttempts == 2);
        status.For(OwnerB).Should().Be(DeviceSyncState.Idle);
    }

    [Fact]
    public async Task SyncService_WithNoOwnerSignedIn_RecordsNothing()
    {
        using var services = new ServiceCollection()
            .AddSingleton<DeviceSyncStatus>()
            .AddSingleton<IPreferencesService>(new FakePreferences())
            .BuildServiceProvider();

        await FailingSync(services).TriggerSyncAsync();

        services.GetRequiredService<DeviceSyncStatus>().For(OwnerA).Should().Be(DeviceSyncState.Idle);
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

    private static SyncService FailingSync(IServiceProvider services)
    {
        var local = new Mock<ISyncProvider>();
        local.Setup(provider => provider.ApplyProvisionAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("Synthetic failure."));
        return new SyncService(local.Object, new Mock<ISyncProviderHttpClient>().Object,
            NullLogger<SyncService>.Instance, services);
    }

    private sealed class SteppedClock : TimeProvider
    {
        public DateTimeOffset Now { get; private set; } = new(2026, 12, 18, 3, 0, 0, TimeSpan.Zero);

        public void Advance() => Now = Now.AddMinutes(1);

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
