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
    /// <param name="form">See <see cref="SyncRowUpsert.Form"/>.</param>
    public static Task<string> EnqueueRowAsync(SqliteConnection connection, SqliteTransaction transaction,
        string ownerId, string table, string id, IReadOnlyList<(string Column, object? Value)> fields,
        DateTime at, CancellationToken cancellationToken, bool? form = null)
    {
        var data = WriteJson(writer =>
        {
            writer.WriteStartObject();
            writer.WriteString("table", table);
            writer.WriteString("id", id);
            writer.WritePropertyName("fields");
            WriteFields(writer, fields);
            if (form is { } inForm)
                writer.WriteBoolean("form", inForm);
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

    /// <summary>
    /// Queues a new word (<see cref="SyncChangeKinds.VocabularyCreate"/>) with its links to
    /// <paramref name="resourceIds"/>. The device makes its link rows under
    /// <c>SyncIds.ResourceLink</c> IDs, so they are the server's rows too.
    /// </summary>
    public static Task<string> EnqueueVocabularyCreateAsync(SqliteConnection connection, SqliteTransaction transaction,
        string ownerId, string wordId, IReadOnlyList<(string Column, object? Value)> fields,
        IReadOnlyList<string>? resourceIds, DateTime at, CancellationToken cancellationToken) =>
        EnqueueAsync(connection, transaction, ownerId, SyncChangeKinds.VocabularyCreate, "VocabularyWord", wordId,
            JsonSerializer.Serialize(new SyncVocabularyCreate(wordId, Fields(fields), resourceIds),
                SyncJson.Default.SyncVocabularyCreate), at, cancellationToken);

    /// <summary>
    /// Queues a word's edited fields (<see cref="SyncChangeKinds.VocabularyUpdate"/>), each with the
    /// value the device held before the edit, so the server merges them field by field.
    /// </summary>
    public static Task<string> EnqueueVocabularyUpdateAsync(SqliteConnection connection, SqliteTransaction transaction,
        string ownerId, string wordId, IReadOnlyList<(string Column, object? Value, object? Before)> fields,
        DateTime at, CancellationToken cancellationToken) =>
        EnqueueAsync(connection, transaction, ownerId, SyncChangeKinds.VocabularyUpdate, "VocabularyWord", wordId,
            JsonSerializer.Serialize(FieldsUpdate(wordId, fields), SyncJson.Default.SyncFieldsUpdate), at,
            cancellationToken);

    /// <summary>Queues a deleted word (<see cref="SyncChangeKinds.VocabularyDelete"/>): hidden on the server, its history kept.</summary>
    public static Task<string> EnqueueVocabularyDeleteAsync(SqliteConnection connection, SqliteTransaction transaction,
        string ownerId, string wordId, DateTime at, CancellationToken cancellationToken) =>
        EnqueueAsync(connection, transaction, ownerId, SyncChangeKinds.VocabularyDelete, "VocabularyWord", wordId,
            JsonSerializer.Serialize(new SyncVocabularyDelete(wordId), SyncJson.Default.SyncVocabularyDelete), at,
            cancellationToken);

    /// <summary>
    /// Queues a duplicate merge (<see cref="SyncChangeKinds.VocabularyMerge"/>), run on the server;
    /// with <paramref name="decision"/> the server also records it as a duplicate decision.
    /// </summary>
    public static Task<string> EnqueueVocabularyMergeAsync(SqliteConnection connection, SqliteTransaction transaction,
        string ownerId, string keeperId, IReadOnlyList<string> mergedIds, DateTime at, CancellationToken cancellationToken,
        SyncDuplicateRecord? decision = null) =>
        EnqueueAsync(connection, transaction, ownerId, SyncChangeKinds.VocabularyMerge, "VocabularyWord", keeperId,
            JsonSerializer.Serialize(new SyncVocabularyMerge(keeperId, mergedIds, decision),
                SyncJson.Default.SyncVocabularyMerge),
            at, cancellationToken);

    /// <summary>
    /// Queues copies kept apart (<see cref="SyncChangeKinds.VocabularyKeepApart"/>), under the
    /// decision's ID so a pull does not replace the device's decision before it is sent.
    /// </summary>
    public static Task<string> EnqueueVocabularyKeepApartAsync(SqliteConnection connection, SqliteTransaction transaction,
        string ownerId, string decisionId, SyncVocabularyKeepApart keepApart, DateTime at,
        CancellationToken cancellationToken) =>
        EnqueueAsync(connection, transaction, ownerId, SyncChangeKinds.VocabularyKeepApart, "VocabularyDuplicateDecision",
            decisionId, JsonSerializer.Serialize(keepApart, SyncJson.Default.SyncVocabularyKeepApart), at,
            cancellationToken);

    /// <summary>Queues a duplicate decision undone (<see cref="SyncChangeKinds.VocabularyUndoDecision"/>).</summary>
    public static Task<string> EnqueueVocabularyUndoDecisionAsync(SqliteConnection connection,
        SqliteTransaction transaction, string ownerId, SyncVocabularyUndoDecision undo, DateTime at,
        CancellationToken cancellationToken) =>
        EnqueueAsync(connection, transaction, ownerId, SyncChangeKinds.VocabularyUndoDecision,
            "VocabularyDuplicateDecision", undo.DecisionId,
            JsonSerializer.Serialize(undo, SyncJson.Default.SyncVocabularyUndoDecision), at, cancellationToken);

    /// <summary>
    /// Queues the learner's mark on one word (<see cref="SyncChangeKinds.VocabularyMark"/>,
    /// <see cref="SyncVocabularyMarks"/>). Queued under the word's progress, like an answer, so a
    /// pull does not replace the device's marked progress before the mark is sent.
    /// </summary>
    public static Task<string> EnqueueVocabularyMarkAsync(SqliteConnection connection, SqliteTransaction transaction,
        string ownerId, string wordId, string mark, DateTime at, CancellationToken cancellationToken) =>
        EnqueueAsync(connection, transaction, ownerId, SyncChangeKinds.VocabularyMark, "VocabularyProgress", wordId,
            JsonSerializer.Serialize(new SyncVocabularyMark([wordId], mark), SyncJson.Default.SyncVocabularyMark), at,
            cancellationToken);

    /// <summary>Queues a new resource with its new words and linked words (<see cref="SyncChangeKinds.ResourceCreate"/>).</summary>
    public static Task<string> EnqueueResourceCreateAsync(SqliteConnection connection, SqliteTransaction transaction,
        string ownerId, string resourceId, IReadOnlyList<(string Column, object? Value)> fields,
        IReadOnlyList<(string Id, IReadOnlyList<(string Column, object? Value)> Fields)>? words,
        IReadOnlyList<string>? linkWordIds, DateTime at, CancellationToken cancellationToken) =>
        EnqueueAsync(connection, transaction, ownerId, SyncChangeKinds.ResourceCreate, "LearningResource", resourceId,
            JsonSerializer.Serialize(new SyncResourceCreate(resourceId, Fields(fields),
                words?.Select(word => new SyncVocabularyCreate(word.Id, Fields(word.Fields))).ToList(), linkWordIds),
                SyncJson.Default.SyncResourceCreate), at, cancellationToken);

    /// <summary>Queues a deleted resource (<see cref="SyncChangeKinds.ResourceDelete"/>): its words stay.</summary>
    public static Task<string> EnqueueResourceDeleteAsync(SqliteConnection connection, SqliteTransaction transaction,
        string ownerId, string resourceId, DateTime at, CancellationToken cancellationToken) =>
        EnqueueAsync(connection, transaction, ownerId, SyncChangeKinds.ResourceDelete, "LearningResource", resourceId,
            JsonSerializer.Serialize(new SyncResourceDelete(resourceId), SyncJson.Default.SyncResourceDelete), at,
            cancellationToken);

    /// <summary>
    /// Queues words linked to (<see cref="SyncChangeKinds.ResourceLink"/>) or unlinked from
    /// (<see cref="SyncChangeKinds.ResourceUnlink"/>) a resource.
    /// </summary>
    public static Task<string> EnqueueResourceLinksAsync(SqliteConnection connection, SqliteTransaction transaction,
        string ownerId, string resourceId, IReadOnlyList<string> wordIds, bool link, DateTime at,
        CancellationToken cancellationToken) =>
        EnqueueAsync(connection, transaction, ownerId, link ? SyncChangeKinds.ResourceLink : SyncChangeKinds.ResourceUnlink,
            "LearningResource", resourceId,
            JsonSerializer.Serialize(new SyncResourceLinks(resourceId, wordIds), SyncJson.Default.SyncResourceLinks), at,
            cancellationToken);

    /// <summary>Queues a phrase's parts (<see cref="SyncChangeKinds.PhraseSetParts"/>).</summary>
    public static Task<string> EnqueuePhrasePartsAsync(SqliteConnection connection, SqliteTransaction transaction,
        string ownerId, string phraseWordId, IReadOnlyList<string> partWordIds, DateTime at,
        CancellationToken cancellationToken) =>
        EnqueueAsync(connection, transaction, ownerId, SyncChangeKinds.PhraseSetParts, "VocabularyWord", phraseWordId,
            JsonSerializer.Serialize(new SyncPhraseParts(phraseWordId, partWordIds), SyncJson.Default.SyncPhraseParts),
            at, cancellationToken);

    /// <summary>Queues a history row (<see cref="SyncChangeKinds.HistoryAdd"/>), kept once by its ID.</summary>
    public static Task<string> EnqueueHistoryAsync(SqliteConnection connection, SqliteTransaction transaction,
        string ownerId, string table, string id, IReadOnlyList<(string Column, object? Value)> fields, DateTime at,
        CancellationToken cancellationToken) =>
        EnqueueAsync(connection, transaction, ownerId, SyncChangeKinds.HistoryAdd, table, id,
            JsonSerializer.Serialize(new SyncHistoryAdd(table, id, Fields(fields)), SyncJson.Default.SyncHistoryAdd), at,
            cancellationToken);

    /// <summary>
    /// Queues a correction of a history row already sent (<see cref="SyncChangeKinds.HistoryCorrect"/>):
    /// the server marks it correct and recalculates what it moved.
    /// </summary>
    public static Task<string> EnqueueHistoryCorrectAsync(SqliteConnection connection, SqliteTransaction transaction,
        string ownerId, string table, string id, DateTime at, CancellationToken cancellationToken) =>
        EnqueueAsync(connection, transaction, ownerId, SyncChangeKinds.HistoryCorrect, table, id,
            JsonSerializer.Serialize(new SyncHistoryCorrect(table, id), SyncJson.Default.SyncHistoryCorrect), at,
            cancellationToken);

    /// <summary>
    /// Queues the learner's own profile fields (<see cref="SyncChangeKinds.ProfileUpdate"/>), each
    /// with the value the device held before the edit.
    /// </summary>
    public static Task<string> EnqueueProfileUpdateAsync(SqliteConnection connection, SqliteTransaction transaction,
        string ownerId, IReadOnlyList<(string Column, object? Value, object? Before)> fields, DateTime at,
        CancellationToken cancellationToken) =>
        EnqueueAsync(connection, transaction, ownerId, SyncChangeKinds.ProfileUpdate, "UserProfile", ownerId,
            JsonSerializer.Serialize(FieldsUpdate(ownerId, fields), SyncJson.Default.SyncFieldsUpdate), at,
            cancellationToken);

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

    private static SyncFieldsUpdate FieldsUpdate(string id,
        IReadOnlyList<(string Column, object? Value, object? Before)> fields) =>
        new(id, Fields([.. fields.Select(field => (field.Column, field.Value))]),
            Fields([.. fields.Select(field => (field.Column, field.Before))]));

    /// <summary>Columns and values as the JSON object the sync messages carry.</summary>
    private static JsonElement Fields(IReadOnlyList<(string Column, object? Value)> fields)
    {
        using var document = JsonDocument.Parse(WriteJson(writer => WriteFields(writer, fields)));
        return document.RootElement.Clone();
    }

    private static string WriteJson(Action<Utf8JsonWriter> write)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
            write(writer);
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }
}
