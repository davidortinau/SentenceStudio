using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace SentenceStudio.DeviceData.Legacy;

public enum LegacyMigrationState
{
    /// <summary>No old database: a fresh install, nothing to move.</summary>
    NoLegacyInstall,
    /// <summary>This owner's install was moved before (the marker exists).</summary>
    AlreadyMigrated,
    /// <summary>CoreSync still holds changes only this device has; keep using the old path.</summary>
    PendingChangesRemain,
    /// <summary>Backed up, pulled, compared and marked: the device layer may serve the app.</summary>
    Migrated,
}

public sealed record LegacyMigrationResult(
    LegacyMigrationState State,
    string? BackupFolder = null,
    int PendingBefore = 0,
    int PendingAfter = 0,
    int LocalOnlyRows = 0);

/// <summary>
/// Moves an existing MAUI install onto the device data layer without losing a row
/// (docs/maui-device-layer-plan.md, "Moving an existing install"): let CoreSync upload what only
/// this device has (and stop if anything remains), back the old database up and verify the copy,
/// pull into the device database, list the learner's rows the server never had, and only then
/// write the marker. The old database is only ever opened read-only.
/// </summary>
public sealed class LegacyInstallMigration(DeviceDatabases databases, ILogger<LegacyInstallMigration> logger)
{
    public const string MarkerFileName = "legacy-migration.json";
    public const string ReportFileName = "local-only-rows.json";
    public const string BackupFileName = "sstudio.db3";

    /// <param name="legacyPath">The old install's database file (<c>sstudio.db3</c>).</param>
    /// <param name="uploadPendingAsync">One CoreSync sync of the old database, run when it holds unsynced changes.</param>
    /// <param name="pullAsync">The device layer's sync for <paramref name="ownerId"/> (a full pull on a new database).</param>
    public async Task<LegacyMigrationResult> RunAsync(
        string legacyPath,
        string ownerId,
        Func<CancellationToken, Task> uploadPendingAsync,
        Func<string, CancellationToken, Task> pullAsync,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(uploadPendingAsync);
        ArgumentNullException.ThrowIfNull(pullAsync);
        if (!Guid.TryParse(ownerId, out var owner))
        {
            logger.LogWarning("Moving an old install needs a signed-in owner; nothing was moved.");
            throw new UnauthorizedAccessException("Moving an old install needs a signed-in owner.");
        }

        var ownerFolder = Path.Combine(databases.Root, owner.ToString("N"));
        var markerPath = Path.Combine(ownerFolder, MarkerFileName);
        if (File.Exists(markerPath))
            return new(LegacyMigrationState.AlreadyMigrated);
        if (!File.Exists(legacyPath))
            return new(LegacyMigrationState.NoLegacyInstall);

        var pending = await LegacyCoreSyncInstall.PendingChangesAsync(legacyPath, cancellationToken).ConfigureAwait(false);
        var pendingBefore = pending?.Count ?? 0;
        var pendingAfter = pendingBefore;
        if (pendingBefore > 0)
        {
            logger.LogInformation("Old install has {Count} changes CoreSync has not uploaded; syncing them first.", pendingBefore);
            try
            {
                await uploadPendingAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning("CoreSync upload before the move failed ({Error}); the old path stays.", ex.GetType().Name);
            }
            pendingAfter = (await LegacyCoreSyncInstall.PendingChangesAsync(legacyPath, cancellationToken).ConfigureAwait(false))?.Count ?? 0;
            if (pendingAfter > 0)
            {
                logger.LogWarning("{Count} changes are still only on this device; the move waits for the next start.", pendingAfter);
                return new(LegacyMigrationState.PendingChangesRemain, null, pendingBefore, pendingAfter);
            }
        }
        else if (pending is null)
        {
            logger.LogInformation("Old install was never set up for CoreSync; its rows are compared after the pull.");
        }

        // The upload above is the sync the old build runs at every start; the backup is taken after
        // it, just before the first step the old path never takes, so it holds the state moved from.
        var backupFolder = Path.Combine(ownerFolder,
            $"legacy-backup-{DateTime.UtcNow:yyyyMMdd'T'HHmmss'Z'}");
        await LegacyCoreSyncInstall.BackupAsync(
            legacyPath, Path.Combine(backupFolder, BackupFileName), cancellationToken).ConfigureAwait(false);
        logger.LogInformation("Old install backed up and verified before the move.");

        var device = await databases.ForOwnerAsync(owner.ToString("D"), cancellationToken).ConfigureAwait(false);
        await pullAsync(owner.ToString("D"), cancellationToken).ConfigureAwait(false);

        var localOnly = await LegacyCoreSyncInstall.LocalOnlyRowsAsync(
            legacyPath, device.Path, owner.ToString("D"), cancellationToken).ConfigureAwait(false);
        if (localOnly.Count > 0)
            logger.LogWarning(
                "{Count} of the learner's rows are in the old install and not on the server; they are kept in the backup and listed in its report.",
                localOnly.Count);
        await WriteReportAsync(Path.Combine(backupFolder, ReportFileName), localOnly, cancellationToken).ConfigureAwait(false);

        var result = new LegacyMigrationResult(
            LegacyMigrationState.Migrated, backupFolder, pendingBefore, pendingAfter, localOnly.Count);
        await WriteMarkerAsync(markerPath, result, cancellationToken).ConfigureAwait(false);
        return result;
    }

    private static async Task WriteReportAsync(
        string path, IReadOnlyList<LegacyLocalOnlyRow> rows, CancellationToken cancellationToken)
    {
        await using var stream = File.Create(path);
        await using var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });
        writer.WriteStartArray();
        foreach (var row in rows)
        {
            writer.WriteStartObject();
            writer.WriteString("table", row.Table);
            writer.WriteString("id", row.RowId);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
        await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task WriteMarkerAsync(
        string path, LegacyMigrationResult result, CancellationToken cancellationToken)
    {
        // Written last, through a temporary file, so a marker never names an unfinished move.
        var temporary = path + ".tmp";
        await using (var stream = File.Create(temporary))
        await using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteString("movedAt", DateTime.UtcNow);
            writer.WriteString("backupFolder", result.BackupFolder);
            writer.WriteNumber("pendingBefore", result.PendingBefore);
            writer.WriteNumber("localOnlyRows", result.LocalOnlyRows);
            writer.WriteEndObject();
            await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        File.Move(temporary, path, overwrite: false);
    }
}
