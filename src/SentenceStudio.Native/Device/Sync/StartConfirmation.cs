using Microsoft.Extensions.Logging;
using SentenceStudio.Native.Adapters;
using SentenceStudio.Services;
using SentenceStudio.Services.Starting;

namespace SentenceStudio.Native.Device.Sync;

/// <summary>The account is here in full once a sync went through.</summary>
public sealed class DeviceStartConfirmation(IRemoteSyncCompletion sync, ILogger<DeviceStartConfirmation> logger) : IStartConfirmation
{
    public async Task<bool> ConfirmAsync(string owner, CancellationToken cancellationToken = default)
    {
        try
        {
            await sync.SynchronizeForReadinessAsync(cancellationToken);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logger.LogInformation("The start waits for a sync ({FailureType}).", ex.GetType().Name);
            return false;
        }
    }
}

/// <summary>
/// The native heads' form, through the owner-bound readiness. A connection that was lost without a word (airplane mode on
/// and off) would keep somebody on the start for as long as a request may take, so it gives up sooner and offers Retry.
/// </summary>
public sealed class NativeStartConfirmation(INativeSyncReadiness sync, NativeServerReachability? reachability = null) : IStartConfirmation
{
    internal TimeSpan Limit { get; init; } = TimeSpan.FromSeconds(20);

    public async Task<bool> ConfirmAsync(string owner, CancellationToken cancellationToken = default)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(Limit);
        try
        {
            return await sync.SynchronizeAsync(owner, limit.Token) == NativeSyncOutcome.Confirmed;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }

    public void TryAgain() => reachability?.Forget();
}
