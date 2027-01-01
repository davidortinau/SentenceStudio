using System.Diagnostics;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using SentenceStudio.Contracts.Sync;
using SentenceStudio.DeviceData.Media;

namespace SentenceStudio.DeviceData.Sync;

public sealed record DeviceSyncResult(int Pushed, int Refused, int Pulled, long Position, TimeSpan Elapsed);

/// <summary>
/// One device's side of the sync protocol (docs/sync-contract.md): send this device's queued
/// changes, then bring the device up to the server's position. The server decides: what a pull
/// brings replaces the device's copy, except a row whose own change is still queued here. With
/// <paramref name="scenePhotos"/>, the photos taken here are uploaded first, and stored photos
/// can be loaded (<see cref="LoadScenePhotoAsync"/>).
/// </summary>
public sealed class DeviceSyncClient(
    DeviceDatabase database,
    HttpClient http,
    Func<CancellationToken, Task<string?>> accessToken,
    string deviceId,
    ILogger<DeviceSyncClient> logger,
    DeviceScenePhotos? scenePhotos = null)
{
    public const string PullPath = "api/sync/v2/pull";
    public const string PushPath = "api/sync/v2/push";
    private const int PushBatch = 200;
    private readonly SemaphoreSlim _gate = new(1, 1);

    // The server takes only the canonical lowercase form; an install that saved its ID in another
    // form Guid reads (uppercase, braced, no hyphens) would otherwise be refused on every push.
    private readonly string _deviceId = Guid.TryParse(deviceId, out var parsed) ? parsed.ToString("D") : deviceId;
    private readonly Dictionary<string, HashSet<string>> _columns = new(StringComparer.Ordinal);

    /// <summary>
    /// Push, then pull, then (once) queue and push the rows kept before their table synced. One
    /// sync at a time; a second caller waits for the first.
    /// </summary>
    public async Task<DeviceSyncResult> SyncAsync(string ownerId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerId);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var clock = Stopwatch.StartNew();
            // Before the push, so a removal queued while a photo was on its way goes in this round.
            if (scenePhotos is not null)
                await scenePhotos.UploadPendingAsync(database, http, accessToken, ownerId, cancellationToken)
                    .ConfigureAwait(false);
            var (pushed, refused) = await PushCoreAsync(ownerId, cancellationToken).ConfigureAwait(false);
            int pulled;
            long position;
            try
            {
                (pulled, position) = await PullCoreAsync(ownerId, cancellationToken).ConfigureAwait(false);
            }
            // The server answered this upload: its failure now is the download's (DeviceSyncFailure).
            catch (Exception ex) when (pushed + refused > 0 && DeviceSyncFailure.MarkDownload(ex, cancellationToken))
            {
                throw;
            }
            // Rows kept before their table synced go once, after the pull brought the server's
            // copies of those it holds (DeviceSyncBackfill).
            if (await DeviceSyncBackfill.PendingAsync(database, cancellationToken).ConfigureAwait(false)
                && await DeviceSyncBackfill.QueueAsync(database, ownerId, cancellationToken).ConfigureAwait(false) > 0)
            {
                var (more, moreRefused) = await PushCoreAsync(ownerId, cancellationToken).ConfigureAwait(false);
                pushed += more;
                refused += moreRefused;
            }
            var result = new DeviceSyncResult(pushed, refused, pulled, position, clock.Elapsed);
            logger.LogInformation(
                "Device sync: pushed {Pushed} ({Refused} refused), pulled {Pulled} rows, position {Position}, {Elapsed} ms",
                pushed, refused, pulled, position, (long)clock.Elapsed.TotalMilliseconds);
            return result;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// A stored scene photo of the owner: this device's copy, else downloaded and kept. Null when
    /// it cannot be had now, or this client keeps no photos.
    /// </summary>
    public Task<byte[]?> LoadScenePhotoAsync(string ownerId, string id, string url, CancellationToken cancellationToken) =>
        scenePhotos is null
            ? Task.FromResult<byte[]?>(null)
            : scenePhotos.LoadAsync(http, accessToken, ownerId, id, url, cancellationToken);

    private async Task<(int Pushed, int Refused)> PushCoreAsync(string ownerId, CancellationToken cancellationToken)
    {
        int pushed = 0, refused = 0;
        while (true)
        {
            List<(long Seq, SyncPushedChange Change, string? Table, string? Row)> batch;
            await using (var connection = await database.OpenAsync(cancellationToken).ConfigureAwait(false))
            {
                batch = await connection.QueryAsync(
                    """
                    SELECT "Seq", "ChangeId", "Kind", "Data", "At", "TableName", "RowId" FROM "_sync_outbox"
                    WHERE "OwnerId" = @owner ORDER BY "Seq" LIMIT @limit
                    """,
                    row => (row.Long("Seq"), new SyncPushedChange(row.Str("ChangeId"), row.Str("Kind"),
                        JsonDocument.Parse(row.Str("Data")).RootElement.Clone(), row.Time("At")),
                        row.StrOrNull("TableName"), row.StrOrNull("RowId")),
                    cancellationToken, ("@owner", ownerId), ("@limit", PushBatch)).ConfigureAwait(false);
            }
            if (batch.Count == 0)
                return (pushed, refused);

            var request = new SyncPushRequest(_deviceId, batch.Select(item => item.Change).ToList());
            var response = await SendAsync(PushPath,
                JsonContent.Create(request, SyncJson.Default.SyncPushRequest),
                SyncJson.Default.SyncPushResponse, cancellationToken).ConfigureAwait(false);
            var answered = response.Results.ToDictionary(result => result.ChangeId, StringComparer.Ordinal);

            await database.WriteAsync(async (connection, transaction) =>
            {
                foreach (var (seq, change, refusedTable, refusedRow) in batch)
                {
                    if (!answered.TryGetValue(change.ChangeId, out var result))
                        throw new InvalidOperationException($"The server did not answer change {change.ChangeId}.");
                    await connection.ExecuteAsync(transaction, "DELETE FROM \"_sync_outbox\" WHERE \"Seq\" = @seq",
                        cancellationToken, ("@seq", seq)).ConfigureAwait(false);
                    if (result.Status == SyncPushStatus.Refused)
                    {
                        refused++;
                        // A refusal is final (not the owner's, or malformed) and changes nothing on
                        // the server, so no pull will send the row: the server's copy comes with the
                        // answer and replaces the device's (a null row removes it).
                        logger.LogWarning("Device sync: the server refused a {Kind} change to {Table} {Row}: {Reason}",
                            change.Kind, refusedTable, refusedRow, result.Reason);
                        if (result.Current is { } current)
                        {
                            // The server's copy is another row (its plan for the same day): this
                            // device's own row gives way to it.
                            if (refusedTable is not null && refusedRow is not null
                                && current.Table == refusedTable && current.Id != refusedRow
                                && (await ColumnsAsync(connection, transaction, refusedTable, cancellationToken)
                                    .ConfigureAwait(false)).Count > 0)
                                await connection.ExecuteAsync(transaction,
                                    $"DELETE FROM {Quote(refusedTable)} WHERE \"Id\" = @id", cancellationToken,
                                    ("@id", refusedRow)).ConfigureAwait(false);
                            await ApplyAsync(connection, transaction, current, cancellationToken).ConfigureAwait(false);
                        }
                        // A change of several rows (a word with its links, a merge): each comes back.
                        foreach (var row in result.Rows ?? [])
                            await ApplyAsync(connection, transaction, row, cancellationToken).ConfigureAwait(false);
                        if (change.Kind == SyncChangeKinds.VocabularyMark && refusedRow is not null
                            && !(result.Rows ?? []).Any(row => row.Table == "VocabularyProgress"))
                            await DropUnconfirmedProgressAsync(connection, transaction, ownerId, refusedRow,
                                cancellationToken).ConfigureAwait(false);
                    }
                    else
                    {
                        pushed++;
                    }
                }
                // A word removed by an answer above while its own answers were still queued: its progress goes now.
                foreach (var word in batch.Where(item => item.Table == "VocabularyProgress" && item.Row is not null)
                             .Select(item => item.Row!).Distinct(StringComparer.Ordinal))
                    if (!await connection.ExistsAsync(transaction, "SELECT 1 FROM \"VocabularyWord\" WHERE \"Id\" = @word",
                            cancellationToken, ("@word", word)).ConfigureAwait(false))
                        await DropProvisionalProgressOfRemovedWordAsync(connection, transaction, word, cancellationToken)
                            .ConfigureAwait(false);
            }, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<(int Pulled, long Position)> PullCoreAsync(string ownerId, CancellationToken cancellationToken)
    {
        var pulled = await CatchUpAsync(ownerId, cancellationToken).ConfigureAwait(false);
        while (true)
        {
            var (position, cursor) = await ReadStateAsync(ownerId, cancellationToken).ConfigureAwait(false);
            var pageClock = Stopwatch.StartNew();
            var page = await SendAsync(PullPath,
                JsonContent.Create(new SyncPullRequest(position, cursor), SyncJson.Default.SyncPullRequest),
                SyncJson.Default.SyncPullResponse, cancellationToken).ConfigureAwait(false);
            var fetched = pageClock.ElapsedMilliseconds;
            var fullCopy = position <= 0 || cursor is not null;
            var removedPhotos = new List<(string Local, string? Incoming)>();

            await database.WriteAsync(async (connection, transaction) =>
            {
                removedPhotos.Clear();
                foreach (var row in page.Rows)
                {
                    if (scenePhotos is not null && row.Table == "SceneImage")
                        await RememberRemovedPhotoAsync(connection, transaction, row, removedPhotos, cancellationToken)
                            .ConfigureAwait(false);
                    if (await ApplyAsync(connection, transaction, row, cancellationToken).ConfigureAwait(false))
                        pulled++;
                }
                // A finished full copy holds every table, those still waiting for a catch-up too.
                if (fullCopy && !page.More)
                    await connection.ExecuteAsync(transaction, "DELETE FROM \"_sync_catchup\"", cancellationToken)
                        .ConfigureAwait(false);
                await connection.ExecuteAsync(transaction,
                    """
                    INSERT INTO "_sync_state" ("OwnerId", "Position", "Cursor", "PulledAt")
                    VALUES (@owner, @position, @cursor, @at)
                    ON CONFLICT ("OwnerId") DO UPDATE SET
                        "Position" = excluded."Position", "Cursor" = excluded."Cursor", "PulledAt" = excluded."PulledAt"
                    """, cancellationToken,
                    ("@owner", ownerId), ("@position", page.Position), ("@cursor", page.Cursor),
                    ("@at", DateTime.UtcNow)).ConfigureAwait(false);
            }, cancellationToken).ConfigureAwait(false);
            foreach (var (local, incoming) in removedPhotos)
            {
                // The server's row for a photo uploaded from here names the same file: it stays.
                if (scenePhotos!.FilePath(ownerId, local) != scenePhotos.FilePath(ownerId, incoming))
                    scenePhotos.DeleteFile(ownerId, local);
            }
            // Fetch and apply apart, so a slow first sync shows which side the time is on.
            if (page.Rows.Count > 0)
                logger.LogInformation("Device sync: pull page of {Rows} rows, fetched in {Fetch} ms, applied in {Apply} ms",
                    page.Rows.Count, fetched, pageClock.ElapsedMilliseconds - fetched);

            if (!page.More)
                return (pulled, page.Position);
        }
    }

    /// <summary>
    /// Copies in full the tables a schema script added since this device last pulled
    /// (<c>_sync_catchup</c>): earlier pulls moved past their rows without keeping them. The
    /// device's own position is left as it is; changes after it come with the ordinary pull. Rows
    /// this device still has a queued change for are left alone, as in every pull.
    /// </summary>
    private async Task<int> CatchUpAsync(string ownerId, CancellationToken cancellationToken)
    {
        List<(string Table, string? Cursor)> pending;
        bool pulledBefore;
        await using (var connection = await database.OpenAsync(cancellationToken).ConfigureAwait(false))
        {
            pending = await connection.QueryAsync(
                "SELECT \"TableName\", \"Cursor\" FROM \"_sync_catchup\" ORDER BY \"TableName\"",
                row => (row.Str("TableName"), row.StrOrNull("Cursor")), cancellationToken).ConfigureAwait(false);
            pulledBefore = await connection.ExistsAsync(
                "SELECT 1 FROM \"_sync_state\" WHERE \"OwnerId\" = @owner AND \"Cursor\" IS NULL AND \"Position\" > 0",
                cancellationToken, ("@owner", ownerId)).ConfigureAwait(false);
        }
        // A device that has not finished its first full copy gets these tables with it.
        if (pending.Count == 0 || !pulledBefore)
            return 0;

        var tables = pending.Select(item => item.Table).ToList();
        // One copy serves every pending table; a table added after it started starts it again.
        var cursor = pending.All(item => item.Cursor is not null && item.Cursor == pending[0].Cursor)
            ? pending[0].Cursor
            : null;
        var pulled = 0;
        while (true)
        {
            var page = await SendAsync(PullPath,
                JsonContent.Create(new SyncPullRequest(0, cursor, Tables: tables), SyncJson.Default.SyncPullRequest),
                SyncJson.Default.SyncPullResponse, cancellationToken).ConfigureAwait(false);
            await database.WriteAsync(async (connection, transaction) =>
            {
                foreach (var row in page.Rows)
                {
                    if (tables.Contains(row.Table, StringComparer.Ordinal)
                        && await ApplyAsync(connection, transaction, row, cancellationToken).ConfigureAwait(false))
                        pulled++;
                }
                foreach (var table in tables)
                {
                    await connection.ExecuteAsync(transaction,
                        page.More
                            ? "UPDATE \"_sync_catchup\" SET \"Cursor\" = @cursor WHERE \"TableName\" = @table"
                            : "DELETE FROM \"_sync_catchup\" WHERE \"TableName\" = @table",
                        cancellationToken, ("@cursor", page.Cursor), ("@table", table)).ConfigureAwait(false);
                }
            }, cancellationToken).ConfigureAwait(false);
            if (!page.More)
            {
                logger.LogInformation("Device sync: copied {Count} tables added since the last pull, {Rows} rows",
                    tables.Count, pulled);
                return pulled;
            }
            cursor = page.Cursor;
        }
    }

    /// <summary>
    /// A pulled scene image that removes the device's row, or gives it another photo: the file the
    /// device's row named goes once the page is written (unless a change to the row is still queued,
    /// when the pull leaves it).
    /// </summary>
    private static async Task RememberRemovedPhotoAsync(SqliteConnection connection, SqliteTransaction transaction,
        SyncPulledRow pulled, List<(string Local, string? Incoming)> removed, CancellationToken cancellationToken)
    {
        if (await HasQueuedChangeAsync(connection, transaction, pulled, cancellationToken).ConfigureAwait(false))
            return;
        var local = await connection.FirstOrDefaultAsync(transaction,
            "SELECT \"Url\" FROM \"SceneImage\" WHERE \"Id\" = @id", reader => reader.StrOrNull("Url"),
            cancellationToken, ("@id", pulled.Id)).ConfigureAwait(false);
        var incoming = pulled.Row is { ValueKind: JsonValueKind.Object } row
            && row.TryGetProperty("Url", out var url) && url.ValueKind == JsonValueKind.String
                ? url.GetString()
                : null;
        if (local is not null && local != incoming)
            removed.Add((local, incoming));
    }

    private async Task<(long Position, string? Cursor)> ReadStateAsync(string ownerId, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken).ConfigureAwait(false);
        var state = await connection.FirstOrDefaultAsync(
            "SELECT \"Position\", \"Cursor\" FROM \"_sync_state\" WHERE \"OwnerId\" = @owner",
            row => (row.Long("Position"), row.StrOrNull("Cursor")), cancellationToken, ("@owner", ownerId))
            .ConfigureAwait(false);
        return state;
    }

    /// <summary>Applies one pulled row; false when it was left alone or the table is not kept here.</summary>
    private async Task<bool> ApplyAsync(SqliteConnection connection, SqliteTransaction transaction,
        SyncPulledRow pulled, CancellationToken cancellationToken)
    {
        var columns = await ColumnsAsync(connection, transaction, pulled.Table, cancellationToken).ConfigureAwait(false);
        if (columns.Count == 0)
            return false;
        var table = Quote(pulled.Table);

        if (await HasQueuedChangeAsync(connection, transaction, pulled, cancellationToken).ConfigureAwait(false))
            return false;

        if (pulled.Row is not { ValueKind: JsonValueKind.Object } row)
        {
            await connection.ExecuteAsync(transaction, $"DELETE FROM {table} WHERE \"Id\" = @id",
                cancellationToken, ("@id", pulled.Id)).ConfigureAwait(false);
            await ForgetProvisionalAsync(connection, transaction, pulled.Table, pulled.Id, cancellationToken)
                .ConfigureAwait(false);
            if (pulled.Table == "VocabularyWord")
            {
                await DropProvisionalProgressOfRemovedWordAsync(connection, transaction, pulled.Id, cancellationToken)
                    .ConfigureAwait(false);
                // Also links only this device made (an undone merge the server refused): no answer names them.
                await connection.ExecuteAsync(transaction,
                    "DELETE FROM \"ResourceVocabularyMapping\" WHERE \"VocabularyWordId\" = @word", cancellationToken,
                    ("@word", pulled.Id)).ConfigureAwait(false);
            }
            return true;
        }

        if (pulled.Table == "VocabularyProgress")
            await ReplaceProvisionalProgressAsync(connection, transaction, pulled.Id, row, cancellationToken)
                .ConfigureAwait(false);

        var names = new List<string>();
        var args = new List<(string, object?)>();
        foreach (var property in row.EnumerateObject())
        {
            if (!columns.Contains(property.Name))
                continue;
            names.Add(property.Name);
            args.Add(($"@p{args.Count}", FromJson(property.Value)));
        }
        if (!names.Contains("Id"))
            return false;
        // REPLACE also removes a local row that holds the same natural key under another ID (a
        // plan this device made for the same day): the server's row wins.
        var sql = $"INSERT OR REPLACE INTO {table} ({string.Join(", ", names.Select(Quote))}) "
            + $"VALUES ({string.Join(", ", args.Select(arg => arg.Item1))})";
        await connection.ExecuteAsync(transaction, sql, cancellationToken, args.ToArray()).ConfigureAwait(false);
        await ForgetProvisionalAsync(connection, transaction, pulled.Table, pulled.Id, cancellationToken)
            .ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// A word's progress row made here offline has its own ID; the server's row for the same
    /// learner and word replaces it, and the device's history rows follow the server's ID.
    /// </summary>
    private static async Task ReplaceProvisionalProgressAsync(SqliteConnection connection,
        SqliteTransaction transaction, string serverId, JsonElement row, CancellationToken cancellationToken)
    {
        if (!row.TryGetProperty("UserId", out var user) || !row.TryGetProperty("VocabularyWordId", out var word))
            return;
        var local = await connection.QueryAsync(transaction,
            """
            SELECT "Id" FROM "VocabularyProgress"
            WHERE "UserId" = @user AND "VocabularyWordId" = @word AND "Id" <> @id
            """, reader => reader.Str("Id"), cancellationToken,
            ("@user", user.GetString()), ("@word", word.GetString()), ("@id", serverId)).ConfigureAwait(false);
        // No answer for this word is queued here (the pull skips the row otherwise), so the server's
        // row includes every answer this device sent, and the server recorded its own stage changes
        // for them: the ones this device calculated are superseded. Phrase-part exposures stay; the
        // server does not record those yet (docs/nativeaot-phase0.md).
        await DropProvisionalStageChangesAsync(connection, transaction, word.GetString()!, cancellationToken)
            .ConfigureAwait(false);

        foreach (var id in local)
        {
            await connection.ExecuteAsync(transaction,
                "UPDATE \"VocabularyLearningContext\" SET \"VocabularyProgressId\" = @server WHERE \"VocabularyProgressId\" = @local",
                cancellationToken, ("@server", serverId), ("@local", id)).ConfigureAwait(false);
            await connection.ExecuteAsync(transaction, "DELETE FROM \"VocabularyProgress\" WHERE \"Id\" = @local",
                cancellationToken, ("@local", id)).ConfigureAwait(false);
            await ForgetProvisionalAsync(connection, transaction, "VocabularyProgress", id, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    /// A word merged away (or hidden) on the server: the progress row this device calculated for
    /// it offline has an ID of its own that no pull will remove. The server holds the answers
    /// (moved to the word kept, for a merge) and sends their rows and the progress they count in.
    /// Kept while an answer to the word is still queued here.
    /// </summary>
    private static async Task DropProvisionalProgressOfRemovedWordAsync(SqliteConnection connection,
        SqliteTransaction transaction, string wordId, CancellationToken cancellationToken)
    {
        if (await connection.ExistsAsync(transaction,
                "SELECT 1 FROM \"_sync_outbox\" WHERE \"TableName\" = 'VocabularyProgress' AND \"RowId\" = @word",
                cancellationToken, ("@word", wordId)).ConfigureAwait(false))
            return;
        var provisional = await connection.QueryAsync(transaction,
            """
            SELECT p."Id" FROM "VocabularyProgress" p
            JOIN "_sync_provisional" s ON s."TableName" = 'VocabularyProgress' AND s."Id" = p."Id"
            WHERE p."VocabularyWordId" = @word
            """, reader => reader.Str("Id"), cancellationToken, ("@word", wordId)).ConfigureAwait(false);
        foreach (var id in provisional)
        {
            await connection.ExecuteAsync(transaction, "DELETE FROM \"VocabularyProgress\" WHERE \"Id\" = @id",
                cancellationToken, ("@id", id)).ConfigureAwait(false);
            await ForgetProvisionalAsync(connection, transaction, "VocabularyProgress", id, cancellationToken)
                .ConfigureAwait(false);
        }
        await DropProvisionalStageChangesAsync(connection, transaction, wordId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// A refused mark (Known while the server reads Practice-led) on a word the server holds no
    /// progress for: the row the mark made here exists nowhere else, and no pull would remove it.
    /// It goes, with the stage change the mark recorded, unless an answer to the word is still queued.
    /// </summary>
    private static async Task DropUnconfirmedProgressAsync(SqliteConnection connection, SqliteTransaction transaction,
        string ownerId, string wordId, CancellationToken cancellationToken)
    {
        if (await connection.ExistsAsync(transaction,
                "SELECT 1 FROM \"_sync_outbox\" WHERE \"TableName\" = 'VocabularyProgress' AND \"RowId\" = @word",
                cancellationToken, ("@word", wordId)).ConfigureAwait(false))
            return;
        var local = await connection.QueryAsync(transaction,
            "SELECT \"Id\" FROM \"VocabularyProgress\" WHERE \"UserId\" = @owner AND \"VocabularyWordId\" = @word",
            reader => reader.Str("Id"), cancellationToken, ("@owner", ownerId), ("@word", wordId)).ConfigureAwait(false);
        foreach (var id in local)
        {
            if (await connection.ExistsAsync(transaction,
                    "SELECT 1 FROM \"VocabularyLearningContext\" WHERE \"VocabularyProgressId\" = @id",
                    cancellationToken, ("@id", id)).ConfigureAwait(false))
                continue;
            await connection.ExecuteAsync(transaction, "DELETE FROM \"VocabularyProgress\" WHERE \"Id\" = @id",
                cancellationToken, ("@id", id)).ConfigureAwait(false);
            await ForgetProvisionalAsync(connection, transaction, "VocabularyProgress", id, cancellationToken)
                .ConfigureAwait(false);
        }
        await DropProvisionalStageChangesAsync(connection, transaction, wordId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The stage changes this device calculated for a word; the server records its own.</summary>
    private static async Task DropProvisionalStageChangesAsync(SqliteConnection connection,
        SqliteTransaction transaction, string wordId, CancellationToken cancellationToken)
    {
        await connection.ExecuteAsync(transaction,
            """
            DELETE FROM "VocabularyStageChange"
            WHERE "VocabularyWordId" = @word
              AND "Id" IN (SELECT "Id" FROM "_sync_provisional" WHERE "TableName" = 'VocabularyStageChange')
            """, cancellationToken, ("@word", wordId)).ConfigureAwait(false);
        await connection.ExecuteAsync(transaction,
            """
            DELETE FROM "_sync_provisional"
            WHERE "TableName" = 'VocabularyStageChange' AND "Id" NOT IN (SELECT "Id" FROM "VocabularyStageChange")
            """, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// True when this device still has an unsent change to the row: the server's copy predates
    /// it, and taking it now would undo the learner's change until the next sync.
    /// </summary>
    private static Task<bool> HasQueuedChangeAsync(SqliteConnection connection, SqliteTransaction transaction,
        SyncPulledRow pulled, CancellationToken cancellationToken)
    {
        if (pulled.Table == "VocabularyProgress")
        {
            // An answer is queued under the word: the progress row it changes may not exist yet.
            var word = pulled.Row is { ValueKind: JsonValueKind.Object } row
                && row.TryGetProperty("VocabularyWordId", out var value) ? value.GetString() : null;
            return connection.ExistsAsync(transaction,
                """
                SELECT 1 FROM "_sync_outbox" WHERE "TableName" = 'VocabularyProgress' AND "RowId" = @word
                """, cancellationToken, ("@word", word));
        }
        return connection.ExistsAsync(transaction,
            "SELECT 1 FROM \"_sync_outbox\" WHERE \"TableName\" = @table AND \"RowId\" = @id",
            cancellationToken, ("@table", pulled.Table), ("@id", pulled.Id));
    }

    private static Task ForgetProvisionalAsync(SqliteConnection connection, SqliteTransaction transaction,
        string table, string id, CancellationToken cancellationToken) =>
        connection.ExecuteAsync(transaction,
            "DELETE FROM \"_sync_provisional\" WHERE \"TableName\" = @table AND \"Id\" = @id",
            cancellationToken, ("@table", table), ("@id", id));

    private async Task<HashSet<string>> ColumnsAsync(SqliteConnection connection, SqliteTransaction transaction,
        string table, CancellationToken cancellationToken)
    {
        if (_columns.TryGetValue(table, out var known))
            return known;
        // Table names come from the server; only names of this database's own tables are used in SQL.
        var exists = await connection.ExistsAsync(transaction,
            "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = @table AND name NOT LIKE '\\_%' ESCAPE '\\'",
            cancellationToken, ("@table", table)).ConfigureAwait(false);
        var columns = exists
            ? (await connection.QueryAsync(transaction, $"PRAGMA table_info({Quote(table)})",
                reader => reader.Str("name"), cancellationToken).ConfigureAwait(false))
                .ToHashSet(StringComparer.Ordinal)
            : [];
        _columns[table] = columns;
        return columns;
    }

    private static object? FromJson(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Null or JsonValueKind.Undefined => null,
        JsonValueKind.True => 1L,
        JsonValueKind.False => 0L,
        JsonValueKind.Number => value.TryGetInt64(out var whole) ? whole : value.GetDouble(),
        JsonValueKind.String => value.GetString() is { } text ? DeviceValues.NormalizeTime(text) ?? text : null,
        _ => value.GetRawText(),
    };

    private static string Quote(string name) => "\"" + name.Replace("\"", "\"\"") + "\"";

    private async Task<T> SendAsync<T>(string path, HttpContent content,
        System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = content };
        var token = await accessToken(cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(token))
            throw new UnauthorizedAccessException("Sync needs a signed-in owner.");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync(type, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"The server sent no answer to {path}.");
    }
}
