using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using SentenceStudio.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.DeviceData;
using SentenceStudio.DeviceData.Media;
using SentenceStudio.DeviceData.Sync;
using SentenceStudio.Native.Adapters;
using SentenceStudio.Services;

namespace SentenceStudio.Native.Device.Sync;

/// <summary>
/// The device data layer's sync (docs/nativeaot-phase0.md): <see cref="DeviceSyncClient"/> for the
/// owner holding the readiness lease, in place of CoreSync. <see cref="OwnerBoundNativeSyncTrigger"/>
/// wraps it for background triggers and <see cref="OwnerBoundNativeSyncReadiness"/> calls it
/// through <see cref="IRemoteSyncCompletion"/>, so both keep their owner checks. Each request's
/// bearer is checked again against the lease owner here, before it is sent. Scene photos taken
/// here go up with each sync, and stored ones come down through <see cref="LoadAsync"/>, under the
/// same checks.
/// </summary>
public sealed class DeviceSyncService(
    DeviceDatabases databases,
    IHttpClientFactory clients,
    IAuthService auth,
    IPreferencesService preferences,
    DeviceUserScopeProvider scope,
    NativeSyncDownloads downloads,
    ILoggerFactory loggers,
    DeviceScenePhotos? scenePhotos = null) : ISyncService, IRemoteSyncCompletion, IDeviceScenePhotoLoader
{
    public const string HttpClientName = "DeviceSync";
    private const string DeviceIdKey = "device_sync_id_v1";
    private readonly ConcurrentDictionary<string, DeviceSyncClient> _clients = new(StringComparer.Ordinal);
    private readonly ILogger _logger = loggers.CreateLogger<DeviceSyncService>();

    public bool IsInitialSyncInProgress => false;

    // The device layer has no deferred first sync: readiness awaits the sync itself.
    public event Action? InitialSyncCompleted { add { } remove { } }

    public void BeginInitialSync() { }

    public Task InitializeDatabaseAsync() => Task.CompletedTask;

    public Task TriggerSyncAsync() => SyncLeasedOwnerAsync(CancellationToken.None);

    public Task SynchronizeForReadinessAsync(CancellationToken cancellationToken) =>
        SyncLeasedOwnerAsync(cancellationToken);

    private async Task SyncLeasedOwnerAsync(CancellationToken cancellationToken)
    {
        if (!scope.TryGetLeasedReadinessOwner(out var owner) || string.IsNullOrWhiteSpace(owner))
            throw new UnauthorizedAccessException("Device sync requires a verified owner.");
        var client = await ClientForAsync(owner, cancellationToken).ConfigureAwait(false);
        var result = await client.SyncAsync(owner, cancellationToken).ConfigureAwait(false);
        if (result.Pulled > 0)
            downloads.Applied();
    }

    private async Task<DeviceSyncClient> ClientForAsync(string owner, CancellationToken cancellationToken)
    {
        if (_clients.TryGetValue(owner, out var existing))
            return existing;
        var database = await databases.ForOwnerAsync(owner, cancellationToken).ConfigureAwait(false);
        return _clients.GetOrAdd(owner, _ => new DeviceSyncClient(
            database,
            clients.CreateClient(HttpClientName),
            token => TokenForAsync(owner, token),
            DeviceId(),
            loggers.CreateLogger<DeviceSyncClient>(),
            scenePhotos));
    }

    public async Task<byte[]?> LoadAsync(string owner, string id, string url, CancellationToken cancellationToken)
    {
        if (scenePhotos is null || !Guid.TryParse(owner, out _))
            return null;
        var client = await ClientForAsync(owner, cancellationToken).ConfigureAwait(false);
        return await client.LoadScenePhotoAsync(owner, id, url, cancellationToken).ConfigureAwait(false);
    }

    private async Task<string?> TokenForAsync(string owner, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!HasOwner(owner))
            throw new UnauthorizedAccessException("Device sync owner changed before sending.");
        var token = await auth.GetAccessTokenAsync([]).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(token)
            || !string.Equals(NativeAuthPresenter.ParseOwnerClaim(token), owner, StringComparison.Ordinal)
            || !HasOwner(owner))
            throw new UnauthorizedAccessException("Device sync owner changed before sending.");
        return token;
    }

    private bool HasOwner(string owner) =>
        auth.IsSignedIn
        && scope.TryGetLeasedReadinessOwner(out var current)
        && string.Equals(current, owner, StringComparison.Ordinal)
        && string.Equals(preferences.Get(ActiveProfile.PreferenceKey, string.Empty),
            owner, StringComparison.Ordinal);

    /// <summary>One ID per install; the server records it with each change this device sends.</summary>
    private string DeviceId()
    {
        var id = preferences.Get(DeviceIdKey, string.Empty);
        if (Guid.TryParse(id, out _))
            return id;
        id = Guid.NewGuid().ToString();
        preferences.Set(DeviceIdKey, id);
        _logger.LogInformation("Device sync: this install has a new device ID.");
        return id;
    }
}
