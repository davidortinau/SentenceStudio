using Microsoft.Data.Sqlite;

namespace SentenceStudio.DeviceData.Sync;

/// <summary>
/// Queues, once, the rows a device kept before their table synced (schema script 003,
/// <c>_sync_backfill</c>): the owner's conversations the device held at the upgrade, then every
/// message of those conversations, as <c>row.upsert</c>, so a message sent in an older
/// conversation finds it on the server. A message sent there before this ran was refused without
/// being removed (its conversation had not arrived) and goes again here, after it. It runs after a
/// pull, so rows the server already holds go back as the server has them, and in batches of
/// <see cref="Batch"/> rows, each its own write, so other writes wait for one batch at most. A row
/// of another owner, or of none, is left alone.
/// </summary>
public static class DeviceSyncBackfill
{
    public const int Batch = 500;

    private enum Kind { Text, Time, Integer, Real }

    // Every column a device sends for the row (the stores' own saves send the same), and which rows
    // go: @until is the marker's "Until", a rowid of the table itself or of the parent.
    private static readonly Dictionary<string, (string Rows, (string Column, Kind Kind)[] Columns)> Tables =
        new(StringComparer.Ordinal)
        {
            ["Conversation"] = ("t.rowid <= @until",
                [("CreatedAt", Kind.Time), ("Language", Kind.Text), ("ScenarioId", Kind.Text)]),
            ["ConversationChunk"] = (
                "t.\"ConversationId\" IN (SELECT c.\"Id\" FROM \"Conversation\" c WHERE c.rowid <= @until)",
                [
                    ("SentTime", Kind.Time), ("Author", Kind.Text), ("ConversationId", Kind.Text), ("Role", Kind.Integer),
                    ("GrammarCorrectionsJson", Kind.Text), ("Text", Kind.Text), ("Comprehension", Kind.Real),
                    ("ComprehensionNotes", Kind.Text),
                ]),
        };

    /// <summary>Queues what is left to queue; returns how many rows it queued.</summary>
    public static async Task<int> QueueAsync(DeviceDatabase database, string ownerId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerId);
        var queued = 0;
        while (true)
        {
            var (done, count) = await database.WriteAsync(
                (connection, transaction) => QueueBatchAsync(connection, transaction, ownerId, cancellationToken),
                cancellationToken).ConfigureAwait(false);
            queued += count;
            if (done)
                return queued;
        }
    }

    private static async Task<(bool Done, int Queued)> QueueBatchAsync(SqliteConnection connection,
        SqliteTransaction transaction, string ownerId, CancellationToken cancellationToken)
    {
        // A database a test made from another schema may not have the list.
        if (!await connection.ExistsAsync(transaction,
                "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = '_sync_backfill'", cancellationToken)
                .ConfigureAwait(false))
            return (true, 0);
        var next = await connection.FirstOrDefaultAsync(transaction,
            """SELECT "TableName", "After", "Until" FROM "_sync_backfill" ORDER BY "Ordinal" LIMIT 1""",
            row => (Table: row.Str("TableName"), After: row.Long("After"), Until: row.Long("Until")),
            cancellationToken).ConfigureAwait(false);
        if (next.Table is null)
            return (true, 0);
        if (!Tables.TryGetValue(next.Table, out var table))
        {
            await connection.ExecuteAsync(transaction, "DELETE FROM \"_sync_backfill\" WHERE \"TableName\" = @table",
                cancellationToken, ("@table", next.Table)).ConfigureAwait(false);
            return (false, 0);
        }

        var columns = table.Columns;
        var rows = await connection.QueryAsync(transaction,
            $"""
            SELECT t.rowid AS "RowNumber", t."Id", t."UserProfileId", {string.Join(", ", columns.Select(c => $"t.\"{c.Column}\""))}
            FROM "{next.Table}" t WHERE t.rowid > @after AND {table.Rows} ORDER BY t.rowid LIMIT @batch
            """,
            row => (RowNumber: row.Long("RowNumber"), Id: row.Str("Id"), Owner: row.StrOrNull("UserProfileId"),
                Fields: columns.Select(c => (c.Column, Read(row, c.Column, c.Kind))).ToList()),
            cancellationToken, ("@after", next.After), ("@until", next.Until), ("@batch", Batch)).ConfigureAwait(false);

        var queued = 0;
        var now = DateTime.UtcNow;
        foreach (var row in rows)
        {
            if (!string.Equals(row.Owner, ownerId, StringComparison.Ordinal))
                continue;
            await DeviceOutbox.EnqueueRowAsync(connection, transaction, ownerId, next.Table, row.Id, row.Fields, now,
                cancellationToken).ConfigureAwait(false);
            queued++;
        }

        if (rows.Count < Batch)
            await connection.ExecuteAsync(transaction, "DELETE FROM \"_sync_backfill\" WHERE \"TableName\" = @table",
                cancellationToken, ("@table", next.Table)).ConfigureAwait(false);
        else
            await connection.ExecuteAsync(transaction,
                "UPDATE \"_sync_backfill\" SET \"After\" = @after WHERE \"TableName\" = @table",
                cancellationToken, ("@after", rows[^1].RowNumber), ("@table", next.Table)).ConfigureAwait(false);
        return (false, queued);
    }

    private static object? Read(SqliteDataReader row, string column, Kind kind) => kind switch
    {
        Kind.Time => row.TimeOrNull(column),
        Kind.Integer => row.IntOrNull(column),
        Kind.Real => row.DoubleOrNull(column),
        _ => row.StrOrNull(column),
    };

    /// <summary>Whether anything is still to be queued (one read, so a sync can skip the step).</summary>
    public static async Task<bool> PendingAsync(DeviceDatabase database, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken).ConfigureAwait(false);
        return await connection.ExistsAsync(
                "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = '_sync_backfill'", cancellationToken)
                .ConfigureAwait(false)
            && await connection.ExistsAsync("SELECT 1 FROM \"_sync_backfill\"", cancellationToken).ConfigureAwait(false);
    }
}
