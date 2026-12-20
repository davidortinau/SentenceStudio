using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Contracts;
using SentenceStudio.Contracts.Sync;
using SentenceStudio.Native.Device.SharedUi;
using SentenceStudio.Services;

namespace SentenceStudio.Native.Tests.Device.Sync;

/// <summary>
/// The startup wait of a host on the shared Razor UI: a learner signed in from before whose device
/// database has never pulled waits for the first sync, or the router finds no profile and sends them
/// to onboarding. Only a sync that ran for the learner signed in now ends that wait (review finding
/// on the MAUI move: a sync started before the silent sign-in ended it early).
/// </summary>
public sealed class ActiveProfileDeviceSyncFirstSyncTests
{
    private const string Owner = DeviceTestDatabase.OwnerA;

    [Fact]
    public async Task A_sync_before_sign_in_leaves_the_wait_and_the_signed_in_sync_ends_it()
    {
        using var db = new DeviceTestDatabase();
        var auth = new SwitchableAuth { SignedIn = false, Owner = Owner };
        var server = new PullServer();
        using var sync = Create(db, auth, server);
        var completed = 0;
        sync.InitialSyncCompleted += () => Interlocked.Increment(ref completed);

        await sync.InitializeDatabaseAsync();
        Assert.True(sync.IsInitialSyncInProgress);

        // Startup syncs before the silent restore has signed the learner in: skipped, wait kept.
        await sync.TriggerSyncAsync();
        Assert.True(sync.IsInitialSyncInProgress);
        Assert.Equal(0, completed);
        Assert.Equal(0, server.Pulls);

        auth.SignedIn = true;
        await sync.TriggerSyncAsync();

        Assert.False(sync.IsInitialSyncInProgress);
        Assert.Equal(1, completed);
        Assert.Equal(1, server.Pulls);
        Assert.Equal(["1"], await db.QueryAsync(Owner, "SELECT \"Position\" FROM \"_sync_state\"",
            r => Convert.ToString(r.GetValue(0))!));
    }

    [Fact]
    public async Task A_database_that_has_pulled_does_not_wait()
    {
        using var db = new DeviceTestDatabase();
        var auth = new SwitchableAuth { SignedIn = true, Owner = Owner };
        using var sync = Create(db, auth, new PullServer());
        await sync.TriggerSyncAsync();

        await sync.InitializeDatabaseAsync();

        Assert.False(sync.IsInitialSyncInProgress);
    }

    [Fact]
    public async Task No_signed_in_owner_means_no_wait()
    {
        using var db = new DeviceTestDatabase(signedIn: null);
        using var sync = Create(db, new SwitchableAuth { SignedIn = false }, new PullServer());

        await sync.InitializeDatabaseAsync();

        Assert.False(sync.IsInitialSyncInProgress);
    }

    [Fact]
    public async Task A_sync_that_ends_after_the_account_switched_leaves_the_wait()
    {
        using var db = new DeviceTestDatabase();
        var auth = new SwitchableAuth { SignedIn = true, Owner = Owner };
        var server = new PullServer();
        using var sync = Create(db, auth, server);
        var completed = 0;
        sync.InitialSyncCompleted += () => Interlocked.Increment(ref completed);
        sync.BeginInitialSync();

        // The learner switches account while the pull for the first one is on the wire.
        server.DuringPull = () =>
        {
            db.Scope.Owner = DeviceTestDatabase.OwnerB;
            auth.Owner = DeviceTestDatabase.OwnerB;
        };
        await sync.TriggerSyncAsync();

        Assert.True(sync.IsInitialSyncInProgress);
        Assert.Equal(0, completed);
    }

    [Fact]
    public async Task A_failed_sync_for_the_signed_in_learner_ends_the_wait()
    {
        using var db = new DeviceTestDatabase();
        var auth = new SwitchableAuth { SignedIn = true, Owner = Owner };
        using var sync = Create(db, auth, new PullServer { Fail = true });
        var completed = 0;
        sync.InitialSyncCompleted += () => Interlocked.Increment(ref completed);
        sync.BeginInitialSync();

        await sync.TriggerSyncAsync();

        Assert.False(sync.IsInitialSyncInProgress);
        Assert.Equal(1, completed);
    }

    // The status the shared pages' Sync now and sync notice read (DeviceSyncStatus, the MAUI apps).

    [Fact]
    public async Task A_failed_sync_is_recorded_for_the_signed_in_learner_offline_when_the_device_is_and_a_confirmed_one_ends_the_run()
    {
        using var db = new DeviceTestDatabase();
        var auth = new SwitchableAuth { SignedIn = true, Owner = Owner };
        var server = new PullServer { Fail = true };
        var status = new DeviceSyncStatus();
        bool? online = false;
        using var sync = Create(db, auth, server, status, () => online);

        await sync.TriggerSyncAsync();
        var first = status.For(Owner);
        Assert.Equal(DeviceSyncOutcome.Offline, first.LastOutcome);
        Assert.Equal(1, first.FailedAttempts);
        Assert.False(first.Syncing);

        // Sync now lets the failure through, and it is counted as the server's.
        online = true;
        await Assert.ThrowsAnyAsync<Exception>(() => sync.SynchronizeForReadinessAsync(CancellationToken.None));
        Assert.Equal(DeviceSyncOutcome.Failed, status.For(Owner).LastOutcome);
        Assert.Equal(2, status.For(Owner).FailedAttempts);
        Assert.Equal(DeviceSyncState.Idle, status.For(DeviceTestDatabase.OwnerB));

        server.Fail = false;
        await sync.SynchronizeForReadinessAsync(CancellationToken.None);
        var confirmed = status.For(Owner);
        Assert.Equal(DeviceSyncOutcome.Confirmed, confirmed.LastOutcome);
        Assert.Equal(0, confirmed.FailedAttempts);
        Assert.Null(confirmed.FailingSince);
        Assert.NotNull(confirmed.LastConfirmedAt);
    }

    [Fact]
    public async Task A_sync_with_no_signed_in_learner_records_nothing()
    {
        using var db = new DeviceTestDatabase();
        var status = new DeviceSyncStatus();
        using var sync = Create(db, new SwitchableAuth { SignedIn = false, Owner = Owner }, new PullServer { Fail = true },
            status, () => true);

        await sync.TriggerSyncAsync();

        Assert.Equal(DeviceSyncState.Idle, status.For(Owner));
    }

    [Fact]
    public async Task A_sync_stopped_by_an_account_switch_records_no_outcome_for_the_first_learner()
    {
        using var db = new DeviceTestDatabase();
        var auth = new SwitchableAuth { SignedIn = true, Owner = Owner };
        var server = new PullServer();
        var status = new DeviceSyncStatus();
        using var sync = Create(db, auth, server, status, () => true);
        await sync.TriggerSyncAsync();
        Assert.Equal(DeviceSyncOutcome.Confirmed, status.For(Owner).LastOutcome);

        // The switch lands before the next request is signed: the sync stops for the first learner.
        server.DuringPull = () =>
        {
            db.Scope.Owner = DeviceTestDatabase.OwnerB;
            auth.Owner = DeviceTestDatabase.OwnerB;
        };
        server.FailAfterSwitch = true;
        await sync.TriggerSyncAsync();

        Assert.Equal(DeviceSyncState.Idle, status.For(DeviceTestDatabase.OwnerB));
        Assert.False(status.For(Owner).Syncing);
        Assert.Equal(0, status.For(Owner).FailedAttempts);
    }

    private static ActiveProfileDeviceSync Create(DeviceTestDatabase db, SwitchableAuth auth, PullServer server,
        DeviceSyncStatus? status = null, Func<bool?>? online = null) =>
        new(db.Databases, new Clients(server), () => auth, new NativeSliceFixture.ScratchPreferences(), db.Scope,
            NullLoggerFactory.Instance, TimeSpan.FromMinutes(5), status, online);

    private sealed class Clients(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) =>
            new(handler, disposeHandler: false) { BaseAddress = new Uri("http://sync.invalid/") };
    }

    /// <summary>Answers every pull with one empty page at position 1; nothing is queued to push.</summary>
    private sealed class PullServer : HttpMessageHandler
    {
        public int Pulls;
        public bool Fail { get; set; }
        public bool FailAfterSwitch { get; set; }
        public Action? DuringPull { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.EndsWith("/pull", request.RequestUri!.AbsolutePath);
            Interlocked.Increment(ref Pulls);
            var switched = DuringPull is not null;
            DuringPull?.Invoke();
            DuringPull = null;
            if (Fail || (switched && FailAfterSwitch))
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError));
            var json = JsonSerializer.Serialize(new SyncPullResponse([], 1, null, false),
                new JsonSerializerOptions(JsonSerializerDefaults.Web));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            });
        }
    }

    /// <summary>A session the test signs in, out, or over to another account; its token names the owner.</summary>
    private sealed class SwitchableAuth : IAuthService
    {
        public bool SignedIn { get; set; }
        public string? Owner { get; set; }
        public bool IsSignedIn => SignedIn;
        public string? UserName => null;

        public Task<string?> GetAccessTokenAsync(string[] scopes) => Task.FromResult<string?>(
            SignedIn && Owner is not null
                ? new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
                    claims: [new Claim(AuthClaimTypes.UserProfileId, Owner)], expires: DateTime.UtcNow.AddHours(1)))
                : null);

        public Task<AuthResult?> SignInAsync() => Task.FromResult<AuthResult?>(null);
        public Task<AuthResult?> SignInAsync(string email, string password) => Task.FromResult<AuthResult?>(null);
        public Task<AuthResult?> RegisterAsync(string email, string password, string displayName) =>
            Task.FromResult<AuthResult?>(null);
        public Task SignOutAsync() => Task.CompletedTask;
        public Task<bool> DeleteAccountAsync() => Task.FromResult(false);
        public Task<bool> ChangePasswordAsync(string currentPassword, string newPassword) => Task.FromResult(false);
        public Task<bool> HasStoredSessionAsync() => Task.FromResult(false);
    }
}
