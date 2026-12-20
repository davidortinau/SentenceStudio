using Microsoft.Extensions.Logging;
using SentenceStudio.DeviceData;
using SentenceStudio.DeviceData.Sync;

namespace SentenceStudio.Native.Device.Sync;

/// <summary>
/// How many of one owner's changes are still on the device, queued for the server, in the owner's
/// own database and only their rows in it: the outbox, and the Scene photos taken here and not
/// uploaded yet (<c>native-scene-image:</c> rows, which go up apart from the outbox, DeviceScenePhotos). Conversations kept from
/// before they synced (<c>_sync_backfill</c>, schema script 003) are queued only after the next
/// pull and are listed by table, not by row: while any are listed the count is unknown. The sync
/// notice and Settings' Sync now line say it after a sync that failed.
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
            if (await DeviceSyncBackfill.PendingAsync(database, cancellationToken).ConfigureAwait(false))
                return null;
            await using var connection = await database.OpenAsync(cancellationToken).ConfigureAwait(false);
            var count = await DeviceOutbox.PendingCountAsync(connection, owner, cancellationToken).ConfigureAwait(false)
                + await connection.CountAsync(
                    """
                    SELECT COUNT(*) FROM "SceneImage"
                    WHERE "UserProfileId" = @owner AND "Url" LIKE 'native-scene-image:%'
                    """, cancellationToken, ("@owner", owner)).ConfigureAwait(false);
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
