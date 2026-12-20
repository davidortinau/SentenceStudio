using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using SentenceStudio.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Services;

namespace SentenceStudio.Native.Adapters;

/// <summary>
/// Confirms readiness only while the device scope, profile preference, and
/// authenticated JWT agree, after a non-swallowing device sync round and a separate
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
            // actually awaits the sync round, and propagates its failures.
            await sync.SynchronizeForReadinessAsync(cancellationToken);

            // Auth or the active device scope may have changed while the sync ran.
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
            // Sync and HTTP exception messages may contain request details;
            // never log a token, URL, response body, or exception message.
            logger.LogWarning("Native sync readiness remains unconfirmed ({FailureType}).",
                ex.GetType().Name);
            // A download that failed because the connection dropped is offline, as on MAUI.
            if (!SentenceStudio.DeviceData.Sync.DeviceSyncFailure.IsDownload(ex))
                return NativeSyncOutcome.Unconfirmed;
            return connectivity.IsInternetAvailable ? NativeSyncOutcome.DownloadFailed : NativeSyncOutcome.Offline;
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
            preferences.Get(ActiveProfile.PreferenceKey, string.Empty),
            userId, StringComparison.Ordinal);
}
