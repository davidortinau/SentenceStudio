using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Abstractions;
using SentenceStudio.DeviceData;
using SentenceStudio.DeviceData.Media;
using SentenceStudio.DeviceData.Sync;
using SentenceStudio.Native.Device.Stores;
using SentenceStudio.Native.Device.Sync;
using SentenceStudio.Services;
using SentenceStudio.Services.Plans;

namespace SentenceStudio.Native.Device.SharedUi;

/// <summary>
/// The device sync (docs/sync-contract.md) on a host that runs the shared Razor UI: the signed-in
/// learner's device database against the API. The owner is
/// <see cref="ActiveProfileUserScope"/>'s; every request's bearer must carry that same owner, checked
/// again before each send, so a sign-out or account switch mid-sync stops it. A local write marks the
/// owner pending and a sync follows a few seconds later. Each run for a signed-in learner is
/// recorded in <see cref="DeviceSyncStatus"/> when the host registers it, which is what the shared
/// pages' Sync now and sync notice read. Stored scene photos come down through
/// <see cref="LoadAsync"/>, with the same token check.
/// </summary>
public sealed class ActiveProfileDeviceSync : ISyncService, IRemoteSyncCompletion, IDevicePendingWrites, IDeviceScenePhotoLoader, IDisposable
{
    public const string HttpClientName = "DeviceSync";
    internal const string DeviceIdKey = "device_sync_id_v1";
    internal static readonly TimeSpan WriteDelay = TimeSpan.FromSeconds(3);

    private readonly DeviceDatabases _databases;
    private readonly IHttpClientFactory _clients;
    private readonly Func<IAuthService> _auth;
    private readonly IPreferencesService _preferences;
    private readonly IUserScopeProvider _scope;
    private readonly ILoggerFactory _loggers;
    private readonly ILogger _logger;
    private readonly TimeSpan _writeDelay;
    private readonly DeviceSyncStatus? _status;
    private readonly Func<bool?> _online;
    private readonly DeviceScenePhotos? _scenePhotos;
    private readonly Dictionary<string, DeviceSyncClient> _syncClients = new(StringComparer.Ordinal);
    private readonly object _gate = new();
    private Task<bool>? _running;
    private bool _again;
    private CancellationTokenSource? _pendingDelay;
    private int _initialSyncInProgress;

    // The sign-in service takes the sync service (it starts the first sync), so it is resolved on use.
    public ActiveProfileDeviceSync(DeviceDatabases databases, IHttpClientFactory clients, IServiceProvider services,
        IPreferencesService preferences, IUserScopeProvider scope, ILoggerFactory loggers)
        : this(databases, clients, () => services.GetRequiredService<IAuthService>(), preferences, scope, loggers, WriteDelay,
            services.GetService<DeviceSyncStatus>(), () => services.GetService<IConnectivityService>()?.IsInternetAvailable,
            services.GetService<DeviceScenePhotos>())
    {
    }

    internal ActiveProfileDeviceSync(DeviceDatabases databases, IHttpClientFactory clients, Func<IAuthService> auth,
        IPreferencesService preferences, IUserScopeProvider scope, ILoggerFactory loggers, TimeSpan writeDelay,
        DeviceSyncStatus? status = null, Func<bool?>? online = null, DeviceScenePhotos? scenePhotos = null)
    {
        _status = status;
        _online = online ?? (() => null);
        _scenePhotos = scenePhotos;
        _databases = databases;
        _clients = clients;
        _auth = auth;
        _preferences = preferences;
        _scope = scope;
        _loggers = loggers;
        _logger = loggers.CreateLogger<ActiveProfileDeviceSync>();
        _writeDelay = writeDelay;
        _databases.OutboxQueued += MarkPending;
    }

    public bool IsInitialSyncInProgress => Volatile.Read(ref _initialSyncInProgress) == 1;

    public event Action? InitialSyncCompleted;

    public void BeginInitialSync()
    {
        Volatile.Write(ref _initialSyncInProgress, 1);
        _logger.LogInformation("Device sync: first sync after sign-in started.");
    }

    /// <summary>
    /// Called before the UI shows. A learner still signed in from before whose device database has
    /// never pulled (the first launch on the device layer) waits for the first sync, as after a sign
    /// in: the routing would otherwise find no profile and send them to onboarding.
    /// </summary>
    public async Task InitializeDatabaseAsync()
    {
        if (!_scope.TryGetUserProfileId(out var owner) || string.IsNullOrWhiteSpace(owner))
            return;
        var database = await _databases.ForOwnerAsync(owner, CancellationToken.None).ConfigureAwait(false);
        await using var connection = await database.OpenAsync(CancellationToken.None).ConfigureAwait(false);
        var pulled = await connection.ExistsAsync(
            "SELECT 1 FROM \"_sync_state\" WHERE \"OwnerId\" = @owner AND \"Position\" > 0", CancellationToken.None,
            ("@owner", owner)).ConfigureAwait(false);
        if (!pulled)
            BeginInitialSync();
    }

    /// <summary>
    /// One sync at a time: a call while one runs waits for that one, then runs again only if a write
    /// has been queued since. Failures are logged and leave the queued changes for the next sync.
    /// </summary>
    public async Task TriggerSyncAsync()
    {
        try
        {
            await RunAsync().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Device sync failed; the queued changes stay on the device for the next sync.");
        }
    }

    /// <summary>
    /// Syncs and lets a failure through: the Sync now command reports it. With no signed-in learner
    /// it throws <see cref="UnauthorizedAccessException"/>, as nothing was synced.
    /// </summary>
    public Task SyncNowAsync() => SyncOrThrowAsync(CancellationToken.None);

    /// <summary>
    /// The shared pages' Sync now (<c>DeviceSyncNow</c>): one sync, or the one running, with its
    /// failure let through, and <see cref="UnauthorizedAccessException"/> when no learner is signed
    /// in. The caller's token stops its wait, not the sync.
    /// </summary>
    public Task SynchronizeForReadinessAsync(CancellationToken cancellationToken) =>
        SyncOrThrowAsync(cancellationToken);

    private async Task SyncOrThrowAsync(CancellationToken cancellationToken)
    {
        if (!await RunAsync().WaitAsync(cancellationToken).ConfigureAwait(false))
            throw new UnauthorizedAccessException("Device sync did not run: no signed-in learner.");
    }

    public void MarkPending(string owner)
    {
        CancellationTokenSource delay;
        lock (_gate)
        {
            _pendingDelay?.Cancel();
            _pendingDelay?.Dispose();
            _pendingDelay = delay = new CancellationTokenSource();
        }
        _ = SyncAfterDelayAsync(delay.Token);
    }

    private async Task SyncAfterDelayAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(_writeDelay, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        await TriggerSyncAsync().ConfigureAwait(false);
    }

    /// <summary>True when the last pass synced for a signed-in learner; false when none was signed in.</summary>
    private Task<bool> RunAsync()
    {
        lock (_gate)
        {
            if (_running is { IsCompleted: false } running)
            {
                // Whatever the caller wrote may have missed the push in progress.
                _again = true;
                return running;
            }
            return _running = SyncUntilCaughtUpAsync();
        }
    }

    private async Task<bool> SyncUntilCaughtUpAsync()
    {
        await Task.Yield();
        while (true)
        {
            var pass = await SyncOwnerAsync().ConfigureAwait(false);
            lock (_gate)
            {
                // A pass stopped by an account switch runs again for whoever is signed in now: a
                // Sync now that joined it is theirs, and must not get the old owner's failure.
                if (pass != SyncPass.OwnerChanged && !_again)
                    return pass == SyncPass.Synced;
                _again = false;
            }
        }
    }

    private enum SyncPass { NoOwner, Synced, OwnerChanged }

    private async Task<SyncPass> SyncOwnerAsync()
    {
        if (!_scope.TryGetUserProfileId(out var owner) || string.IsNullOrWhiteSpace(owner)
            || !await HasSessionAsync().ConfigureAwait(false))
        {
            _logger.LogInformation("Device sync skipped: no signed-in learner.");
            return SyncPass.NoOwner;
        }
        _status?.Started(owner);
        var stopped = false;
        try
        {
            var client = await ClientForAsync(owner).ConfigureAwait(false);
            var result = await client.SyncAsync(owner, CancellationToken.None).ConfigureAwait(false);
            _logger.LogInformation("Device sync: pushed {Pushed}, refused {Refused}, pulled {Pulled}.",
                result.Pushed, result.Refused, result.Pulled);
            _status?.Finished(owner, DeviceSyncOutcome.Confirmed);
            return SyncPass.Synced;
        }
        catch (Exception ex)
        {
            // A sync stopped by a sign-out or account switch has no outcome for this owner. A token
            // that could not be refreshed (offline) with the session still stored is a failure.
            if (!IsCurrentOwner(owner) || !await HasSessionAsync().ConfigureAwait(false))
            {
                stopped = true;
                _status?.Abandoned(owner);
                _logger.LogInformation("Device sync stopped: the learner signed out or switched account.");
                return SyncPass.OwnerChanged;
            }
            // What is still on the device for the notice to say: a failed sync leaves the outbox as it was.
            var waiting = _status is null ? null
                : await DeviceWaitingChanges.CountAsync(_databases, owner, _logger, CancellationToken.None, _scenePhotos)
                    .ConfigureAwait(false);
            _status?.Finished(owner,
                _online() == false ? DeviceSyncOutcome.Offline
                : DeviceSyncFailure.IsDownload(ex) ? DeviceSyncOutcome.DownloadFailed
                : DeviceSyncOutcome.Failed, waiting);
            throw;
        }
        finally
        {
            // A failed first sync ends the wait too, or the learner would wait forever.
            if (!stopped)
                EndInitialSyncFor(owner);
        }
    }

    /// <summary>
    /// Ends the first-sync wait only for a sync that ran for the learner signed in now: one that
    /// was skipped before sign-in (or the silent restore), or that ran for an account since
    /// switched away, would let the router read an empty database and send them to onboarding.
    /// </summary>
    private void EndInitialSyncFor(string owner)
    {
        if (!IsCurrentOwner(owner))
            return;
        if (Interlocked.CompareExchange(ref _initialSyncInProgress, 0, 1) == 1)
            InitialSyncCompleted?.Invoke();
    }

    /// <summary>
    /// A session, even with its access token expired: the token is refreshed on the first request.
    /// <c>IsSignedIn</c> alone is false once the access token expires.
    /// </summary>
    private async Task<bool> HasSessionAsync() =>
        _auth().IsSignedIn || await _auth().HasStoredSessionAsync().ConfigureAwait(false);

    private bool IsCurrentOwner(string owner) =>
        _scope.TryGetUserProfileId(out var current) && string.Equals(current, owner, StringComparison.Ordinal);

    private async Task<DeviceSyncClient> ClientForAsync(string owner)
    {
        lock (_gate)
        {
            if (_syncClients.TryGetValue(owner, out var existing))
                return existing;
        }
        var database = await _databases.ForOwnerAsync(owner, CancellationToken.None).ConfigureAwait(false);
        var client = new DeviceSyncClient(database, _clients.CreateClient(HttpClientName),
            token => TokenForAsync(owner, token), DeviceId(), _loggers.CreateLogger<DeviceSyncClient>(), _scenePhotos);
        lock (_gate)
        {
            _syncClients.TryAdd(owner, client);
            return _syncClients[owner];
        }
    }

    public async Task<byte[]?> LoadAsync(string owner, string id, string url, CancellationToken cancellationToken)
    {
        if (_scenePhotos is null || !_scope.TryGetUserProfileId(out var current)
            || !string.Equals(current, owner, StringComparison.Ordinal))
            return null;
        var client = await ClientForAsync(owner).ConfigureAwait(false);
        return await client.LoadScenePhotoAsync(owner, id, url, cancellationToken).ConfigureAwait(false);
    }

    private async Task<string?> TokenForAsync(string owner, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var token = await _auth().GetAccessTokenAsync([]).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(token)
            || !string.Equals(JwtOwnerClaim.Parse(token), owner, StringComparison.Ordinal)
            || !_scope.TryGetUserProfileId(out var current)
            || !string.Equals(current, owner, StringComparison.Ordinal))
            throw new UnauthorizedAccessException("Device sync owner changed before sending.");
        return token;
    }

    /// <summary>One ID per install; the server records it with each change this device sends.</summary>
    private string DeviceId()
    {
        var id = _preferences.Get(DeviceIdKey, string.Empty);
        if (Guid.TryParse(id, out _))
            return id;
        id = Guid.NewGuid().ToString();
        _preferences.Set(DeviceIdKey, id);
        _logger.LogInformation("Device sync: this install has a new device ID.");
        return id;
    }

    public void Dispose()
    {
        _databases.OutboxQueued -= MarkPending;
        lock (_gate)
        {
            _pendingDelay?.Cancel();
            _pendingDelay?.Dispose();
            _pendingDelay = null;
        }
    }
}
