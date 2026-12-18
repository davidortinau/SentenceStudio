using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using CoreSync;
using CoreSync.Http.Client;
using CoreSync.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using SentenceStudio.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Services;

namespace SentenceStudio.Native.Adapters;

/// <summary>
/// Confirms readiness only while the device scope, profile preference, and
/// authenticated JWT agree, after a non-swallowing CoreSync run and a separate
/// server response that echoes the same profile owner.
/// A local profile, connectivity check, or legacy TriggerSyncAsync return is
/// never sufficient.
/// </summary>
public sealed class OwnerBoundNativeSyncReadiness(
    IAuthService auth,
    IPreferencesService preferences,
    DeviceUserScopeProvider scope,
    IConnectivityService connectivity,
    IRemoteSyncCompletion sync,
    IHttpClientFactory clients,
    ILogger<OwnerBoundNativeSyncReadiness> logger,
    NativeSyncDownloads downloads,
    NativeServerReachability? reachability = null,
    DeviceStudySettings? studySettings = null) : INativeSyncReadiness
{
    private readonly object _appliedGate = new();
    private string? _appliedOwner;
    private long _appliedGeneration;

    /// <inheritdoc />
    public long SyncGeneration => downloads.Generation;

    public async Task<NativeSyncOutcome> SynchronizeAsync(
        string userId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(userId))
            throw new UnauthorizedAccessException("Sync requires an authenticated owner.");
        cancellationToken.ThrowIfCancellationRequested();

        var inheritedLease = scope.TryGetLeasedReadinessOwner(out var leasedOwner);
        var stamp = scope.CaptureStamp();
        if (inheritedLease
            ? !string.Equals(leasedOwner, userId, StringComparison.Ordinal)
            : !string.Equals(stamp.PublishedOwner, userId, StringComparison.Ordinal))
            return NativeSyncOutcome.Unconfirmed;

        using var ownedLease = inheritedLease
            ? null
            : scope.TryBeginReadiness(userId, stamp);
        if (!inheritedLease && ownedLease is null)
            return NativeSyncOutcome.Unconfirmed;

        try
        {
            if (await GetAuthenticatedTokenAsync(userId, cancellationToken) is null)
                return NativeSyncOutcome.Unconfirmed;
            if (!connectivity.IsInternetAvailable)
                return NativeSyncOutcome.Offline;
            // The server just failed to answer another step (for example the sign-in
            // restore right before this Dashboard load): report the same honest
            // unconfirmed state now instead of waiting out another timeout. Local writes
            // stay pending; background triggers keep retrying and clear this on a response.
            if (reachability?.IsRecentlyUnreachable == true)
            {
                logger.LogInformation(
                    "Native sync readiness remains unconfirmed: the server did not answer within the last {WindowSeconds} seconds.",
                    reachability.Window.TotalSeconds);
                return NativeSyncOutcome.Unconfirmed;
            }

            // The shared operation waits on the same semaphore as TriggerSyncAsync,
            // actually awaits CoreSync, and propagates provider failures.
            await sync.SynchronizeForReadinessAsync(cancellationToken);

            // Auth or the active device scope may have changed while CoreSync ran.
            // Send the presently verified JWT explicitly: AuthClient has no
            // handler that could silently replace this bearer after validation.
            var token = await GetAuthenticatedTokenAsync(userId, cancellationToken);
            if (token is null)
                return NativeSyncOutcome.Unconfirmed;
            // Before the server check: rows this sync brought down are on the device whether or
            // not that check confirms it.
            await ApplyStudySettingsAsync(userId, cancellationToken);

            using var request = new HttpRequestMessage(
                HttpMethod.Get, $"/api/v1/profile/{Uri.EscapeDataString(userId)}");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await clients.CreateClient("AuthClient").SendAsync(
                request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (response.StatusCode != HttpStatusCode.OK)
                return NativeSyncOutcome.Unconfirmed;

            await using var body = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var profile = await JsonDocument.ParseAsync(
                body, cancellationToken: cancellationToken);
            if (profile.RootElement.ValueKind != JsonValueKind.Object
                || !profile.RootElement.TryGetProperty("id", out var id)
                || id.ValueKind != JsonValueKind.String
                || !string.Equals(id.GetString(), userId, StringComparison.Ordinal))
                return NativeSyncOutcome.Unconfirmed;

            // Even a matching server response cannot authorize a different
            // device session after a sign-out/owner switch during the HTTP request.
            var authenticatedAfterProbe =
                await GetAuthenticatedTokenAsync(userId, cancellationToken) is not null;
            cancellationToken.ThrowIfCancellationRequested();
            if (!authenticatedAfterProbe)
                return NativeSyncOutcome.Unconfirmed;
            return NativeSyncOutcome.Confirmed;
        }
        catch (Exception ex) when (ex is not OperationCanceledException
            || !cancellationToken.IsCancellationRequested)
        {
            cancellationToken.ThrowIfCancellationRequested();
            // CoreSync/HTTP exception messages may contain request details;
            // never log a token, URL, response body, or exception message.
            logger.LogWarning("Native sync readiness remains unconfirmed ({FailureType}).",
                ex.GetType().Name);
            return NativeSyncOutcome.Unconfirmed;
        }
    }

    /// <summary>
    /// The rows a sync brought down may be the learner's quiz and voice settings, or the
    /// language being studied: the device's preferences follow them. Once per download, and
    /// once for an owner this has not applied yet; a sync that brought nothing changes nothing.
    /// </summary>
    private async Task ApplyStudySettingsAsync(string owner, CancellationToken cancellationToken)
    {
        if (studySettings is null)
            return;
        var generation = downloads.Generation;
        lock (_appliedGate)
        {
            if (_appliedOwner == owner && _appliedGeneration == generation)
                return;
        }
        if (!await studySettings.ApplyLoggedAsync(owner, logger, cancellationToken))
            return;
        lock (_appliedGate)
        {
            _appliedOwner = owner;
            _appliedGeneration = generation;
        }
    }

    private async Task<string?> GetAuthenticatedTokenAsync(
        string userId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!HasActiveOwner(userId))
            return null;

        // This can refresh an expiring JWT; do not trust an optimistic local
        // profile pointer or an expired cached principal as authentication.
        var token = await auth.GetAccessTokenAsync([]);
        cancellationToken.ThrowIfCancellationRequested();
        if (!auth.IsSignedIn || string.IsNullOrWhiteSpace(token)
            || !HasActiveOwner(userId))
            return null;

        return string.Equals(
                NativeAuthPresenter.ParseOwnerClaim(token), userId, StringComparison.Ordinal)
            ? token
            : null;
    }

    private bool HasActiveOwner(string userId) =>
        scope.TryGetLeasedReadinessOwner(out var activeOwner)
        && string.Equals(activeOwner, userId, StringComparison.Ordinal)
        && string.Equals(
            preferences.Get(UserProfileRepository.ActiveProfileIdKey, string.Empty),
            userId, StringComparison.Ordinal);
}

/// <summary>
/// The existing CoreSync bearer handler permits unauthenticated requests on
/// token failure. This final handler refuses native sync unless the request
/// still belongs to the current owner's revocable readiness lease.
/// </summary>
public sealed class OwnerBoundNativeSyncBearerHandler(
    IAuthService auth,
    IPreferencesService preferences,
    DeviceUserScopeProvider scope) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!scope.TryGetLeasedReadinessOwner(out var owner) || !HasOwner(owner))
            throw new UnauthorizedAccessException("Native sync requires a verified owner.");

        var token = await auth.GetAccessTokenAsync([]);
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(token)
            || !string.Equals(
                NativeAuthPresenter.ParseOwnerClaim(token), owner, StringComparison.Ordinal)
            || !HasOwner(owner))
            throw new UnauthorizedAccessException("Native sync owner changed before sending.");

        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Remove(SharedSyncRegistration.NativeOwnerHeader);
        request.Headers.Add(SharedSyncRegistration.NativeOwnerHeader, owner);
        return await base.SendAsync(request, cancellationToken);
    }

    private bool HasOwner(string owner) =>
        auth.IsSignedIn
        && scope.TryGetLeasedReadinessOwner(out var currentOwner)
        && string.Equals(currentOwner, owner, StringComparison.Ordinal)
        && string.Equals(
            preferences.Get(UserProfileRepository.ActiveProfileIdKey, string.Empty),
            owner, StringComparison.Ordinal);
}

/// <summary>
/// Explicit opt-in for heads with a real Shared SyncService and its configured
/// AuthClient. Only these native heads coalesce proved local mapping undos;
/// legacy CoreSync registrations keep their original export behavior.
/// Heads without CoreSync keep the safe default readiness port.
/// </summary>
public static class OwnerBoundNativeSyncReadinessRegistration
{
    public static IServiceCollection AddOwnerBoundNativeSyncReadiness(this IServiceCollection services)
    {
        var localRegistration = services.LastOrDefault(
            descriptor => descriptor.ServiceType == typeof(ISyncProvider));
        var ownerStores = services.Any(
            descriptor => descriptor.ServiceType == typeof(NativeOwnerStores));
        if (localRegistration?.ImplementationFactory is { } createLocal)
        {
            services[services.IndexOf(localRegistration)] =
                ServiceDescriptor.Singleton<ISyncProvider>(provider =>
            {
                // Owner-routed heads keep one CoreSync store per owner database,
                // so the API's store-to-owner binding never sees a second account.
                if (ownerStores)
                    return NativeOwnerStoreRegistration.CreateRouter(
                        provider, sqlite => DecorateLocal(provider, sqlite));
                var local = (ISyncProvider)createLocal(provider);
                return local is SqliteSyncProvider sqlite
                    ? DecorateLocal(provider, sqlite)
                    : local;
            });
        }

        // Repository mutations fire TriggerSyncAsync as in the source app. Run
        // those under a lease for the published verified owner; the bearer
        // handler would otherwise refuse every activity-time sync.
        var syncRegistration = services.LastOrDefault(
            descriptor => descriptor.ServiceType == typeof(ISyncService));
        if (syncRegistration is { Lifetime: ServiceLifetime.Singleton, IsKeyedService: false })
        {
            services[services.IndexOf(syncRegistration)] =
                ServiceDescriptor.Singleton<ISyncService>(provider =>
                {
                    var inner = (ISyncService)(syncRegistration.ImplementationInstance
                        ?? syncRegistration.ImplementationFactory?.Invoke(provider)
                        ?? ActivatorUtilities.CreateInstance(
                            provider, syncRegistration.ImplementationType!));
                    return inner is SyncService
                        ? new OwnerBoundNativeSyncTrigger(
                            inner,
                            provider.GetRequiredService<IAuthService>(),
                            provider.GetRequiredService<IPreferencesService>(),
                            provider.GetRequiredService<DeviceUserScopeProvider>(),
                            provider.GetRequiredService<ILogger<OwnerBoundNativeSyncTrigger>>(),
                            provider.GetService<NativeServerReachability>(),
                            provider.GetRequiredService<NativeSyncDownloads>(),
                            // Resolved when needed: the settings read the profile repository,
                            // which itself resolves this sync service.
                            () => provider.GetService<DeviceStudySettings>())
                        : inner;
                });
        }

        services.TryAddTransient<AuthenticatedHttpMessageHandler>();
        services.TryAddTransient<OwnerBoundNativeSyncBearerHandler>();
        services.TryAddSingleton(NativeSyncTimeouts.Default);
        services.TryAddSingleton<NativeSyncDownloads>();
        services.TryAddSingleton<NativeServerReachability>();
        services.TryAddTransient<NativeSyncResponseTimeoutHandler>();
        services.TryAddTransient<NativeServerReachabilityHandler>();
        // Innermost: only the wait for the server's answer is bounded, after the owner checks.
        services.AddHttpClient("HttpClientToServer")
            .AddHttpMessageHandler<OwnerBoundNativeSyncBearerHandler>()
            .AddHttpMessageHandler<NativeSyncResponseTimeoutHandler>();
        // A sign-in or profile response proves the server answers again.
        services.AddHttpClient("AuthClient")
            .AddHttpMessageHandler<NativeServerReachabilityHandler>();
        services.TryAddSingleton<IRemoteSyncCompletion>(serviceProvider =>
            serviceProvider.GetRequiredService<ISyncService>() switch
            {
                OwnerBoundNativeSyncTrigger { Inner: SyncService realSync } => realSync,
                SyncService realSync => realSync,
                _ => throw new NotSupportedException(
                    "Owner-bound sync readiness requires the real Shared CoreSync SyncService."),
            });
        services.Replace(ServiceDescriptor.Singleton<
            INativeSyncReadiness, OwnerBoundNativeSyncReadiness>());
        return services;
    }

    private static ISyncProvider DecorateLocal(IServiceProvider provider, SqliteSyncProvider sqlite)
    {
        var scope = provider.GetRequiredService<DeviceUserScopeProvider>();
        var preferences = provider.GetRequiredService<IPreferencesService>();
        return new NativeLocalOnlyMappingExportProvider(
            sqlite, provider.GetRequiredService<ISyncProviderHttpClient>(),
            () => scope.TryGetLeasedReadinessOwner(out var owner)
                && string.Equals(preferences.Get(
                    UserProfileRepository.ActiveProfileIdKey, string.Empty),
                    owner, StringComparison.Ordinal)
                    ? owner : null,
            provider.GetRequiredService<ILogger<NativeLocalOnlyMappingExportProvider>>(),
            downloads: provider.GetRequiredService<NativeSyncDownloads>());
    }
}
