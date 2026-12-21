using Microsoft.Extensions.Logging;
using SentenceStudio.DeviceData;
using SentenceStudio.DeviceData.Media;
using SentenceStudio.DeviceData.Sync;

namespace SentenceStudio.Native.Device.Sync;

/// <summary>
/// How many of one owner's changes are still on the device, queued for the server, in the owner's
/// own database and only their rows in it: the outbox, and the Scene photos taken here that the
/// next sync would upload (<c>native-scene-image:</c> rows, which go up apart from the outbox;
/// DeviceScenePhotos.CountUploadableAsync). Conversations kept from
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
    /// <param name="photos">The device's photo uploads; without them no photo is sent, so none waits.</param>
    public static async Task<int?> CountAsync(DeviceDatabases databases, string owner, ILogger logger,
        CancellationToken cancellationToken, DeviceScenePhotos? photos = null)
    {
        if (string.IsNullOrWhiteSpace(owner))
            return null;
        try
        {
            var database = await databases.ForOwnerAsync(owner, cancellationToken).ConfigureAwait(false);
            if (await DeviceSyncBackfill.PendingAsync(database, cancellationToken).ConfigureAwait(false))
                return null;
            long count;
            await using (var connection = await database.OpenAsync(cancellationToken).ConfigureAwait(false))
                count = await DeviceOutbox.PendingCountAsync(connection, owner, cancellationToken).ConfigureAwait(false);
            if (photos is not null)
                count += await photos.CountUploadableAsync(database, owner, cancellationToken).ConfigureAwait(false);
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
