using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using SentenceStudio.Contracts.Sync;

namespace SentenceStudio.DeviceData.Sync;

/// <summary>
/// The changes this device made and has not had answered by the server. A change is queued in
/// the same transaction as the local write it describes, so the two never part.
/// </summary>
public static class DeviceOutbox
{
    /// <summary>
    /// Queues an editable row's fields (<see cref="SyncChangeKinds.RowUpsert"/>): the server
    /// makes the row when absent, otherwise sets only these fields.
    /// </summary>
    public static Task<string> EnqueueRowAsync(SqliteConnection connection, SqliteTransaction transaction,
        string ownerId, string table, string id, IReadOnlyList<(string Column, object? Value)> fields,
        DateTime at, CancellationToken cancellationToken)
    {
        var data = WriteJson(writer =>
        {
            writer.WriteStartObject();
            writer.WriteString("table", table);
            writer.WriteString("id", id);
            writer.WritePropertyName("fields");
            WriteFields(writer, fields);
            writer.WriteEndObject();
        });
        return EnqueueAsync(connection, transaction, ownerId, SyncChangeKinds.RowUpsert, table, id, data, at,
            cancellationToken);
    }

    /// <summary>
    /// Queues an editable row's removal (<see cref="SyncChangeKinds.RowDelete"/>), timed
    /// <paramref name="at"/>: the server keeps the row instead when it was changed later.
    /// </summary>
    public static Task<string> EnqueueDeleteAsync(SqliteConnection connection, SqliteTransaction transaction,
        string ownerId, string table, string id, DateTime at, CancellationToken cancellationToken) =>
        EnqueueAsync(connection, transaction, ownerId, SyncChangeKinds.RowDelete, table, id,
            JsonSerializer.Serialize(new SyncRowDelete(table, id), SyncJson.Default.SyncRowDelete), at,
            cancellationToken);

    /// <summary>
    /// Queues time spent on a plan item (<see cref="SyncChangeKinds.PlanProgress"/>): the server
    /// adds the minutes to its own, so time from several devices all counts.
    /// </summary>
    public static Task<string> EnqueuePlanProgressAsync(SqliteConnection connection, SqliteTransaction transaction,
        string ownerId, SyncPlanProgress progress, DateTime at, CancellationToken cancellationToken) =>
        EnqueueAsync(connection, transaction, ownerId, SyncChangeKinds.PlanProgress, "DailyPlanCompletion",
            progress.Id, JsonSerializer.Serialize(progress, SyncJson.Default.SyncPlanProgress), at, cancellationToken);

    /// <summary>Queues an answer (<see cref="SyncChangeKinds.VocabularyAttempt"/>).</summary>
    public static Task<string> EnqueueAttemptAsync(SqliteConnection connection, SqliteTransaction transaction,
        string ownerId, SyncVocabularyAttempt attempt, CancellationToken cancellationToken) =>
        EnqueueAsync(connection, transaction, ownerId, SyncChangeKinds.VocabularyAttempt,
            "VocabularyProgress", attempt.VocabularyWordId,
            JsonSerializer.Serialize(attempt, SyncJson.Default.SyncVocabularyAttempt), attempt.LearnedAt,
            cancellationToken);

    public static async Task<string> EnqueueAsync(SqliteConnection connection, SqliteTransaction transaction,
        string ownerId, string kind, string? table, string? rowId, string data, DateTime at,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerId);
        var changeId = Guid.NewGuid().ToString();
        await connection.ExecuteAsync(transaction,
            """
            INSERT INTO "_sync_outbox" ("ChangeId", "OwnerId", "Kind", "TableName", "RowId", "Data", "At")
            VALUES (@change, @owner, @kind, @table, @row, @data, @at)
            """, cancellationToken,
            ("@change", changeId), ("@owner", ownerId), ("@kind", kind), ("@table", table), ("@row", rowId),
            ("@data", data), ("@at", at)).ConfigureAwait(false);
        return changeId;
    }

    public static Task<long> PendingCountAsync(SqliteConnection connection, string ownerId,
        CancellationToken cancellationToken) =>
        connection.CountAsync("SELECT COUNT(*) FROM \"_sync_outbox\" WHERE \"OwnerId\" = @owner",
            cancellationToken, ("@owner", ownerId));

    private static void WriteFields(Utf8JsonWriter writer, IReadOnlyList<(string Column, object? Value)> fields)
    {
        writer.WriteStartObject();
        foreach (var (column, value) in fields)
        {
            writer.WritePropertyName(column);
            switch (value)
            {
                case null: writer.WriteNullValue(); break;
                case string text: writer.WriteStringValue(text); break;
                case bool flag: writer.WriteBooleanValue(flag); break;
                case int number: writer.WriteNumberValue(number); break;
                case long number: writer.WriteNumberValue(number); break;
                case float number: writer.WriteNumberValue(number); break;
                case double number: writer.WriteNumberValue(number); break;
                case decimal number: writer.WriteNumberValue(number); break;
                // Times go as ISO 8601 UTC, so every client and the server read them alike.
                case DateTime time:
                    writer.WriteStringValue((time.Kind == DateTimeKind.Local ? time.ToUniversalTime() : time)
                        .ToString("yyyy-MM-ddTHH:mm:ss.fffffffZ", CultureInfo.InvariantCulture));
                    break;
                case DateOnly date: writer.WriteStringValue(DeviceValues.Date(date)); break;
                case Enum e: writer.WriteNumberValue(Convert.ToInt64(e, CultureInfo.InvariantCulture)); break;
                default:
                    throw new NotSupportedException(
                        $"Column {column}: a {value.GetType().Name} has no sync form.");
            }
        }
        writer.WriteEndObject();
    }

    private static string WriteJson(Action<Utf8JsonWriter> write)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
            write(writer);
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }
}
