using Microsoft.Extensions.Logging;
using SentenceStudio.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Services;

namespace SentenceStudio.Native.Adapters;

/// <summary>
/// Runs the source app's fire-and-forget repository sync triggers inside a
/// revocable readiness lease for the published, signed-in device owner.
/// <see cref="OwnerBoundNativeSyncBearerHandler"/> still checks the lease,
/// profile pointer, and JWT owner on every CoreSync send, so a sign-out or
/// owner switch during the run stops further requests. Without a published
/// owner, a matching profile pointer, and a signed-in session, the trigger is
/// skipped and nothing is sent.
/// </summary>
public sealed class OwnerBoundNativeSyncTrigger(
    ISyncService inner,
    IAuthService auth,
    IPreferencesService preferences,
    DeviceUserScopeProvider scope,
    ILogger<OwnerBoundNativeSyncTrigger> logger,
    NativeServerReachability? reachability = null,
    NativeSyncDownloads? downloads = null,
    Func<DeviceStudySettings?>? studySettings = null) : ISyncService
{
    internal ISyncService Inner => inner;

    public bool IsInitialSyncInProgress => inner.IsInitialSyncInProgress;

    public event Action? InitialSyncCompleted
    {
        add => inner.InitialSyncCompleted += value;
        remove => inner.InitialSyncCompleted -= value;
    }

    public Task InitializeDatabaseAsync() => inner.InitializeDatabaseAsync();

    public void BeginInitialSync() => inner.BeginInitialSync();

    public Task TriggerSyncAsync()
    {
        // Some source callers (ProgressService session starts) await this trigger. While
        // the server has just failed to answer, retry in the background instead of
        // holding that caller for another full timeout; the owner lease and bearer checks
        // still apply inside the background run.
        if (reachability?.IsRecentlyUnreachable == true)
        {
            logger.LogInformation("Sync trigger continues in the background: the server recently did not answer.");
            _ = Task.Run(TriggerLoggedAsync);
            return Task.CompletedTask;
        }
        return TriggerLoggedAsync();
    }

    private async Task TriggerLoggedAsync()
    {
        // Callers fire this without awaiting it (as the source repositories do),
        // so log here instead of leaving a faulted task unobserved.
        try
        {
            await TriggerUnderOwnerLeaseAsync();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Background sync trigger failed before syncing.");
        }
    }

    private async Task TriggerUnderOwnerLeaseAsync()
    {
        // A trigger raised inside an in-flight readiness operation already
        // runs under that operation's lease.
        if (scope.TryGetLeasedReadinessOwner(out _))
        {
            await inner.TriggerSyncAsync();
            return;
        }

        var stamp = scope.CaptureStamp();
        var owner = stamp.PublishedOwner;
        if (string.IsNullOrWhiteSpace(owner)
            || !auth.IsSignedIn
            || !string.Equals(
                preferences.Get(UserProfileRepository.ActiveProfileIdKey, string.Empty),
                owner, StringComparison.Ordinal))
        {
            logger.LogDebug("Background sync skipped: no verified device owner.");
            return;
        }

        // Refused when the scope changed after the stamp, or when this flow
        // retains a revoked lease; a child flow never adopts a new owner.
        using var lease = scope.TryBeginReadiness(owner, stamp);
        if (lease is null)
        {
            logger.LogDebug("Background sync skipped: the device owner changed.");
            return;
        }

        var before = downloads?.Generation;
        await inner.TriggerSyncAsync();
        // A download may have brought the learner's quiz and voice rows: the quiz and speech
        // read the device's copy of them.
        if (downloads is not null && downloads.Generation != before && scope.IsCurrent(stamp))
            await (studySettings?.Invoke()).ApplyLoggedAsync(owner, logger);
    }
}
