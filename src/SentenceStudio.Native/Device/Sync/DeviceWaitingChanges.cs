using Microsoft.Extensions.Logging;
using SentenceStudio.DeviceData;
using SentenceStudio.DeviceData.Sync;

namespace SentenceStudio.Native.Device.Sync;

/// <summary>
/// How many of one owner's changes are still on the device, queued for the server: the rows of
/// their outbox (the owner's own database, and only their rows in it). The sync notice and
/// Settings' Sync now line say it after a sync that failed.
/// </summary>
public static class DeviceWaitingChanges
{
    /// <summary>
    /// The owner's queued changes; null when they could not be counted (the caller then says the
    /// failure without a count), never a guessed zero. No owner, no count.
    /// </summary>
    public static async Task<int?> CountAsync(DeviceDatabases databases, string owner, ILogger logger,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(owner))
            return null;
        try
        {
            var database = await databases.ForOwnerAsync(owner, cancellationToken).ConfigureAwait(false);
            await using var connection = await database.OpenAsync(cancellationToken).ConfigureAwait(false);
            var count = await DeviceOutbox.PendingCountAsync(connection, owner, cancellationToken).ConfigureAwait(false);
            return (int)Math.Min(count, int.MaxValue);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning("The changes waiting to sync could not be counted ({FailureType}).", ex.GetType().Name);
            return null;
        }
    }
}
