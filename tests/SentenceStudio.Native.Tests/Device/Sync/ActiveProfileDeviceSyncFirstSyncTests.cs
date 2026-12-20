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

    // The sync notice says whether anything is waiting (Captain, 2026-12-20): the count is the
    // signed-in learner's own queued changes, in their own database, and no one else's.

    [Fact]
    public async Task A_failed_sync_records_how_many_of_the_signed_in_learners_changes_wait_and_no_one_elses()
    {
        using var db = new DeviceTestDatabase();
        for (var i = 0; i < 3; i++)
            await QueueAsync(db, Owner, Owner);
        // A row of another learner's in this learner's file is not theirs, nor are that learner's own.
        await QueueAsync(db, Owner, DeviceTestDatabase.OwnerB);
        for (var i = 0; i < 5; i++)
            await QueueAsync(db, DeviceTestDatabase.OwnerB, DeviceTestDatabase.OwnerB);
        var auth = new SwitchableAuth { SignedIn = true, Owner = Owner };
        var status = new DeviceSyncStatus();
        using var sync = Create(db, auth, new PullServer { Fail = true }, status, () => false);

        await sync.TriggerSyncAsync();

        Assert.Equal(DeviceSyncOutcome.Offline, status.For(Owner).LastOutcome);
        Assert.Equal(3, status.For(Owner).WaitingChanges);
        Assert.Null(status.For(DeviceTestDatabase.OwnerB).WaitingChanges);
        Assert.Equal("NativeNotice_SyncOfflineManyWaiting",
            SyncNoticeText.BodyKey(offline: true, status.For(Owner).WaitingChanges));
    }

    [Fact]
    public async Task A_failed_sync_with_nothing_queued_records_that_nothing_waits()
    {
        using var db = new DeviceTestDatabase();
        await QueueAsync(db, DeviceTestDatabase.OwnerB, DeviceTestDatabase.OwnerB);
        var status = new DeviceSyncStatus();
        using var sync = Create(db, new SwitchableAuth { SignedIn = true, Owner = Owner }, new PullServer { Fail = true },
            status, () => true);

        await sync.TriggerSyncAsync();

        Assert.Equal(DeviceSyncOutcome.Failed, status.For(Owner).LastOutcome);
        Assert.Equal(0, status.For(Owner).WaitingChanges);
        Assert.False(SyncNoticeText.Shows(status.For(Owner).WaitingChanges, status.For(Owner).FailedAttempts));
    }

    // What waits is more than the outbox.

    [Fact]
    public async Task A_failed_sync_counts_the_learners_scene_photos_the_next_sync_would_upload()
    {
        using var db = new DeviceTestDatabase();
        var root = Path.Combine(Path.GetTempPath(), "sentencestudio-photo-count", Guid.NewGuid().ToString("N"));
        var photos = new SentenceStudio.DeviceData.Media.DeviceScenePhotos(root,
            NullLogger<SentenceStudio.DeviceData.Media.DeviceScenePhotos>.Instance);
        try
        {
            await QueueAsync(db, Owner, Owner);
            // Goes with the next sync: a GUID row whose file is an image.
            await PhotoAsync(db, Owner, Owner, await PhotoFileAsync(photos), Guid.NewGuid().ToString());
            // Can never go, so never waits: its file is gone, or its ID is no GUID.
            await PhotoAsync(db, Owner, Owner, "native-scene-image:" + Guid.NewGuid().ToString("N") + ".jpg",
                Guid.NewGuid().ToString());
            await PhotoAsync(db, Owner, Owner, await PhotoFileAsync(photos), "not-a-guid");
            // Uploaded already, or another learner's: not this learner's waiting work.
            await PhotoAsync(db, Owner, Owner, "https://example.invalid/scene/c.jpg", Guid.NewGuid().ToString());
            await PhotoAsync(db, Owner, DeviceTestDatabase.OwnerB, await PhotoFileAsync(photos), Guid.NewGuid().ToString());
            var status = new DeviceSyncStatus();
            using var sync = Create(db, new SwitchableAuth { SignedIn = true, Owner = Owner },
                new PullServer { Fail = true }, status, () => true, photos);

            await sync.TriggerSyncAsync();

            Assert.Equal(2, status.For(Owner).WaitingChanges);
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>A JPEG in the signed-in learner's photo folder; returns its row's URL.</summary>
    private static async Task<string> PhotoFileAsync(SentenceStudio.DeviceData.Media.DeviceScenePhotos photos)
    {
        var url = "native-scene-image:" + Guid.NewGuid().ToString("N") + ".jpg";
        var path = photos.FilePath(Owner, url)!;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllBytesAsync(path, [0xff, 0xd8, 0xff, 0xe0, 0, 0x10]);
        return url;
    }

    [Fact]
    public async Task A_failed_sync_while_kept_conversations_wait_to_be_queued_does_not_say_nothing_waits()
    {
        using var db = new DeviceTestDatabase();
        // Schema script 003 lists them; they are queued only after the next pull.
        await db.ExecAsync(Owner,
            """INSERT INTO "_sync_backfill" ("TableName", "Ordinal", "Until") VALUES ('Conversation', 1, 5)""");
        var status = new DeviceSyncStatus();
        using var sync = Create(db, new SwitchableAuth { SignedIn = true, Owner = Owner }, new PullServer { Fail = true },
            status, () => true);

        await sync.TriggerSyncAsync();

        Assert.Equal(DeviceSyncOutcome.Failed, status.For(Owner).LastOutcome);
        Assert.Null(status.For(Owner).WaitingChanges);
        Assert.True(SyncNoticeText.Shows(status.For(Owner).WaitingChanges, 1));
    }

    [Fact]
    public async Task A_pull_that_fails_after_the_server_took_the_upload_is_a_failed_download()
    {
        using var db = new DeviceTestDatabase();
        await QueueAsync(db, Owner, Owner);
        var server = new PullServer { Fail = true, AcceptPush = true };
        var status = new DeviceSyncStatus();
        using var sync = Create(db, new SwitchableAuth { SignedIn = true, Owner = Owner }, server, status, () => true);

        await sync.TriggerSyncAsync();

        var state = status.For(Owner);
        Assert.Equal(1, server.Pushes);
        Assert.Equal(DeviceSyncOutcome.DownloadFailed, state.LastOutcome);
        Assert.Equal(0, state.WaitingChanges);
        // Settings does not say the server isn't answering: it took the upload.
        Assert.Equal(SyncNoticeText.NotArrivingBody, SyncNowText.Failure(false, state.WaitingChanges,
            DateTimeOffset.UnixEpoch, download: state.LastOutcome == DeviceSyncOutcome.DownloadFailed).Key);
    }

    [Fact]
    public async Task A_pull_that_fails_with_nothing_to_upload_is_the_server_not_answering()
    {
        using var db = new DeviceTestDatabase();
        var status = new DeviceSyncStatus();
        using var sync = Create(db, new SwitchableAuth { SignedIn = true, Owner = Owner },
            new PullServer { Fail = true, AcceptPush = true }, status, () => true);

        await sync.TriggerSyncAsync();

        Assert.Equal(DeviceSyncOutcome.Failed, status.For(Owner).LastOutcome);
    }

    private static Task PhotoAsync(DeviceTestDatabase db, string file, string owner, string url, string id) =>
        db.ExecAsync(file,
            """
            INSERT INTO "SceneImage" ("Id", "Url", "Description", "IsSelected", "UserProfileId")
            VALUES (@id, @url, '', 0, @owner)
            """,
            ("@id", id), ("@url", url), ("@owner", owner));

    [Fact]
    public async Task A_pull_that_times_out_after_the_server_took_the_upload_is_a_failed_download()
    {
        using var db = new DeviceTestDatabase();
        await QueueAsync(db, Owner, Owner);
        var status = new DeviceSyncStatus();
        using var sync = Create(db, new SwitchableAuth { SignedIn = true, Owner = Owner },
            new PullServer { AcceptPush = true, PullTimesOut = true }, status, () => true);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sync.SynchronizeForReadinessAsync(default));

        Assert.Equal(DeviceSyncOutcome.DownloadFailed, status.For(Owner).LastOutcome);
    }

    private static Task QueueAsync(DeviceTestDatabase db, string file, string owner) =>
        db.ExecAsync(file,
            """
            INSERT INTO "_sync_outbox" ("ChangeId", "OwnerId", "Kind", "TableName", "RowId", "Data", "At")
            VALUES (@change, @owner, 'Upsert', 'VocabularyWord', @row, '{}', '2026-12-20T18:00:00Z')
            """,
            ("@change", Guid.NewGuid().ToString()), ("@owner", owner), ("@row", Guid.NewGuid().ToString()));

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

        // The run goes on for the learner signed in now, recorded as theirs.
        Assert.Equal(DeviceSyncOutcome.Confirmed, status.For(DeviceTestDatabase.OwnerB).LastOutcome);
        Assert.False(status.For(Owner).Syncing);
        Assert.Equal(0, status.For(Owner).FailedAttempts);
    }

    // Review findings on the MAUI device sync: an expired access token was taken for a sign-out.

    [Fact]
    public async Task A_background_sync_with_an_expired_token_refreshes_it_and_syncs()
    {
        using var db = new DeviceTestDatabase();
        var auth = new SwitchableAuth { SignedIn = true, Expired = true, Owner = Owner };
        var server = new PullServer();
        var status = new DeviceSyncStatus();
        using var sync = Create(db, auth, server, status, () => true);

        await sync.TriggerSyncAsync();

        Assert.Equal(1, auth.Refreshes);
        Assert.Equal(1, server.Pulls);
        Assert.Equal(DeviceSyncOutcome.Confirmed, status.For(Owner).LastOutcome);
    }

    [Fact]
    public async Task Sync_now_with_no_signed_in_learner_fails_and_records_nothing()
    {
        using var db = new DeviceTestDatabase();
        var status = new DeviceSyncStatus();
        var server = new PullServer();
        using var sync = Create(db, new SwitchableAuth { SignedIn = false, Owner = Owner }, server, status, () => true);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => sync.SynchronizeForReadinessAsync(CancellationToken.None));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => sync.SyncNowAsync());

        Assert.Equal(0, server.Pulls);
        Assert.Equal(DeviceSyncState.Idle, status.For(Owner));
    }

    [Fact]
    public async Task Sync_now_offline_with_an_expired_token_is_an_offline_failure()
    {
        using var db = new DeviceTestDatabase();
        var auth = new SwitchableAuth { SignedIn = true, Expired = true, RefreshFails = true, Owner = Owner };
        var server = new PullServer();
        var status = new DeviceSyncStatus();
        using var sync = Create(db, auth, server, status, () => false);

        await Assert.ThrowsAnyAsync<Exception>(() => sync.SynchronizeForReadinessAsync(CancellationToken.None));

        var state = status.For(Owner);
        Assert.Equal(DeviceSyncOutcome.Offline, state.LastOutcome);
        Assert.Equal(1, state.FailedAttempts);
        Assert.False(state.Syncing);
        Assert.Equal(0, server.Pulls);
    }

    [Fact]
    public async Task Sync_now_from_the_learner_switched_to_mid_sync_runs_for_them_and_succeeds()
    {
        using var db = new DeviceTestDatabase();
        var auth = new SwitchableAuth { SignedIn = true, Owner = Owner };
        var server = new PullServer { FailAfterSwitch = true };
        var status = new DeviceSyncStatus();
        using var sync = Create(db, auth, server, status, () => true);
        Task? second = null;

        // The first learner's pull fails as the account switches; the second taps Sync now meanwhile.
        server.DuringPull = () =>
        {
            db.Scope.Owner = DeviceTestDatabase.OwnerB;
            auth.Owner = DeviceTestDatabase.OwnerB;
            second = sync.SynchronizeForReadinessAsync(CancellationToken.None);
        };
        await sync.TriggerSyncAsync();
        await second!;

        Assert.Equal(2, server.Pulls);
        Assert.Equal(DeviceSyncOutcome.Confirmed, status.For(DeviceTestDatabase.OwnerB).LastOutcome);
        Assert.Equal(0, status.For(DeviceTestDatabase.OwnerB).FailedAttempts);
    }

    private static ActiveProfileDeviceSync Create(DeviceTestDatabase db, SwitchableAuth auth, PullServer server,
        DeviceSyncStatus? status = null, Func<bool?>? online = null,
        SentenceStudio.DeviceData.Media.DeviceScenePhotos? photos = null) =>
        new(db.Databases, new Clients(server), () => auth, new NativeSliceFixture.ScratchPreferences(), db.Scope,
            NullLoggerFactory.Instance, TimeSpan.FromMinutes(5), status, online, photos);

    private sealed class Clients(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) =>
            new(handler, disposeHandler: false) { BaseAddress = new Uri("http://sync.invalid/") };
    }

    /// <summary>Answers every pull with one empty page at position 1; nothing is queued to push.</summary>
    private sealed class PullServer : HttpMessageHandler
    {
        public int Pulls;
        public int Pushes;
        public bool Fail { get; set; }
        /// <summary>A push is answered (each change applied) even while pulls fail.</summary>
        public bool AcceptPush { get; set; }
        /// <summary>A pull ends as HttpClient's timeout does: a cancellation nobody asked for.</summary>
        public bool PullTimesOut { get; set; }
        public bool FailAfterSwitch { get; set; }
        public Action? DuringPull { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (AcceptPush && request.RequestUri!.AbsolutePath.EndsWith("/push", StringComparison.Ordinal))
            {
                Interlocked.Increment(ref Pushes);
                var web = new JsonSerializerOptions(JsonSerializerDefaults.Web);
                var pushed = JsonSerializer.Deserialize<SyncPushRequest>(
                    request.Content!.ReadAsStringAsync(cancellationToken).GetAwaiter().GetResult(), web)!;
                var answer = JsonSerializer.Serialize(new SyncPushResponse(pushed.Changes
                    .Select(change => new SyncPushResult(change.ChangeId, SyncPushStatus.Applied)).ToList()), web);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(answer, Encoding.UTF8, "application/json"),
                });
            }
            if (PullTimesOut)
                throw new TaskCanceledException("Synthetic timeout.");
            // A failing server refuses a push as it does a pull (the tests that queue changes).
            if (Fail && !request.RequestUri!.AbsolutePath.EndsWith("/pull", StringComparison.Ordinal))
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError));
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
        /// <summary>The access token has expired; the stored refresh token is still there.</summary>
        public bool Expired { get; set; }
        /// <summary>A refresh fails, as it does offline.</summary>
        public bool RefreshFails { get; set; }
        public int Refreshes;
        public bool IsSignedIn => SignedIn && !Expired;
        public string? UserName => null;

        public Task<string?> GetAccessTokenAsync(string[] scopes)
        {
            if (!SignedIn || Owner is null)
                return Task.FromResult<string?>(null);
            if (Expired)
            {
                Interlocked.Increment(ref Refreshes);
                if (RefreshFails)
                    return Task.FromResult<string?>(null);
                Expired = false;
            }
            return Task.FromResult<string?>(new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
                claims: [new Claim(AuthClaimTypes.UserProfileId, Owner)], expires: DateTime.UtcNow.AddHours(1))));
        }

        public Task<AuthResult?> SignInAsync() => Task.FromResult<AuthResult?>(null);
        public Task<AuthResult?> SignInAsync(string email, string password) => Task.FromResult<AuthResult?>(null);
        public Task<AuthResult?> RegisterAsync(string email, string password, string displayName) =>
            Task.FromResult<AuthResult?>(null);
        public Task SignOutAsync() => Task.CompletedTask;
        public Task<bool> DeleteAccountAsync() => Task.FromResult(false);
        public Task<bool> ChangePasswordAsync(string currentPassword, string newPassword) => Task.FromResult(false);
        public Task<bool> HasStoredSessionAsync() => Task.FromResult(SignedIn);
    }
}
