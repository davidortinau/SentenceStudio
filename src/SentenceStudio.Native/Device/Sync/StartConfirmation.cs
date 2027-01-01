using Microsoft.Extensions.Logging;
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

/// <summary>The native heads' form, through the owner-bound readiness.</summary>
public sealed class NativeStartConfirmation(INativeSyncReadiness sync) : IStartConfirmation
{
    public async Task<bool> ConfirmAsync(string owner, CancellationToken cancellationToken = default) =>
        await sync.SynchronizeAsync(owner, cancellationToken) == NativeSyncOutcome.Confirmed;
}
