using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.DeviceData;
using SentenceStudio.DeviceData.Sync;
using SentenceStudio.Native.Device.Activities;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Tests.Device.Activities;

/// <summary>
/// Conversations a device kept before they synced (schema script 003, <see cref="DeviceSyncBackfill"/>):
/// after the upgrade every one of the learner's conversations, then every message, is queued once,
/// in batches, and nothing of another learner's.
/// </summary>
public sealed class DeviceConversationBackfillTests
{
    private const string Owner = DeviceTestDatabase.OwnerA;

    [Fact]
    public async Task An_upgraded_device_queues_its_older_conversations_before_their_messages_once()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(Owner);
        var sent = new DateTime(2026, 11, 2, 9, 30, 15, DateTimeKind.Utc).AddTicks(1234567);
        // Rows written as the device kept them before this build: no queued change.
        await db.ExecAsync(Owner,
            """
            INSERT INTO "Conversation" ("Id", "CreatedAt", "Language", "ScenarioId", "UserProfileId")
            VALUES ('old-1', @sent, 'Korean', NULL, @owner), ('old-2', @sent, 'Korean', 'cafe', @owner),
                   ('stray', @sent, 'Korean', NULL, @other);
            WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < 1200)
            INSERT INTO "ConversationChunk" ("Id", "SentTime", "Author", "ConversationId", "Role",
                "GrammarCorrectionsJson", "Text", "Comprehension", "ComprehensionNotes", "UserProfileId")
            SELECT 'chunk-' || i, @sent, 'Me', CASE WHEN i % 2 = 0 THEN 'old-1' ELSE 'old-2' END, i % 2,
                NULL, '안녕 ' || i, 0.5, NULL, @owner FROM n;
            INSERT INTO "ConversationChunk" ("Id", "SentTime", "ConversationId", "Role", "Comprehension", "UserProfileId")
            VALUES ('stray-chunk', @sent, 'stray', 0, 0, @other);
            """, ("@sent", sent), ("@owner", Owner), ("@other", DeviceTestDatabase.OwnerB));
        var path = (await db.Databases.ForOwnerAsync(Owner, default)).Path;
        await AsBeforeTheUpgradeAsync(path);

        using var upgraded = new DeviceDatabase(path, NullLogger<DeviceDatabase>.Instance);
        await upgraded.MigrateAsync(default);
        Assert.True(await DeviceSyncBackfill.PendingAsync(upgraded, default));
        // Made after the upgrade: a new conversation is queued by its own save, not again here; a
        // message in an older one goes again after its conversation.
        await upgraded.WriteAsync((connection, transaction) => connection.ExecuteAsync(transaction,
            """
            INSERT INTO "Conversation" ("Id", "CreatedAt", "Language", "UserProfileId") VALUES ('new', @now, 'Korean', @owner);
            INSERT INTO "ConversationChunk" ("Id", "SentTime", "ConversationId", "Role", "Comprehension", "UserProfileId")
            VALUES ('new-chunk', @now, 'new', 0, 0, @owner), ('late', @now, 'old-1', 0, 0, @owner);
            """, default, ("@now", DateTime.UtcNow), ("@owner", Owner)), default);

        Assert.Equal(2 + 1200 + 1, await DeviceSyncBackfill.QueueAsync(upgraded, Owner, default));
        Assert.False(await DeviceSyncBackfill.PendingAsync(upgraded, default));
        Assert.Equal(0, await DeviceSyncBackfill.QueueAsync(upgraded, Owner, default));

        await using var connection = await upgraded.OpenAsync(default);
        var queued = await connection.QueryAsync(
            "SELECT \"OwnerId\", \"Kind\", \"TableName\", \"RowId\", \"Data\" FROM \"_sync_outbox\" ORDER BY \"Seq\"",
            r => (Owner: r.Str("OwnerId"), Kind: r.Str("Kind"), Table: r.Str("TableName"), Row: r.Str("RowId"),
                Data: r.Str("Data")), default);
        Assert.Equal(1203, queued.Count);
        Assert.Equal("late", queued[^1].Row);
        Assert.All(queued, q => Assert.Equal((Owner, "row.upsert"), (q.Owner, q.Kind)));
        Assert.Equal(["old-1", "old-2"], queued.Take(2).Select(q => q.Row));
        Assert.All(queued.Skip(2), q => Assert.Equal("ConversationChunk", q.Table));
        Assert.Equal(1201, queued.Skip(2).Select(q => q.Row).Distinct().Count());
        Assert.DoesNotContain(queued, q => q.Row is "stray" or "stray-chunk" or "new" or "new-chunk");

        using var conversation = JsonDocument.Parse(queued[1].Data);
        var fields = conversation.RootElement.GetProperty("fields");
        Assert.Equal("2026-11-02T09:30:15.1234567Z", fields.GetProperty("CreatedAt").GetString());
        Assert.Equal("cafe", fields.GetProperty("ScenarioId").GetString());
        using var chunk = JsonDocument.Parse(queued[2].Data);
        var chunkFields = chunk.RootElement.GetProperty("fields");
        Assert.Equal("old-2", chunkFields.GetProperty("ConversationId").GetString());
        Assert.Equal(1, chunkFields.GetProperty("Role").GetInt32());
        Assert.Equal(0.5, chunkFields.GetProperty("Comprehension").GetDouble());
        Assert.Equal("안녕 1", chunkFields.GetProperty("Text").GetString());
    }

    [Fact]
    public async Task A_new_device_database_has_nothing_to_queue_and_its_saves_queue_as_before()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(Owner);
        var database = await db.Databases.ForOwnerAsync(Owner, default);
        Assert.False(await DeviceSyncBackfill.PendingAsync(database, default));

        var store = new DeviceConversationStore(db.Databases, db.Scope, NullLogger<DeviceConversationStore>.Instance);
        var id = await store.SaveConversationAsync(new Conversation { Language = "Korean" });
        Assert.True(await store.SaveConversationChunkAsync(
            new ConversationChunk(id!, DateTime.UtcNow, "Me", "안녕", ConversationRole.User)));

        Assert.Equal(0, await DeviceSyncBackfill.QueueAsync(database, Owner, default));
        Assert.Equal(2, (await db.OutboxAsync(Owner)).Count);
    }

    /// <summary>The file as the build before schema script 003 left it.</summary>
    private static async Task AsBeforeTheUpgradeAsync(string path)
    {
        await using (var connection = new SqliteConnection($"Data Source={path}"))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "DROP TABLE \"_sync_backfill\"; DROP TABLE \"DailyReviewWord\"; DROP TABLE \"DailyReviewAnswer\"; "
                + "ALTER TABLE \"LearningResource\" DROP COLUMN \"SourceKind\"; "
                + "DELETE FROM \"_sync_catchup\" WHERE \"TableName\" LIKE 'DailyReview%' OR \"TableName\" = 'LearningResource'; DELETE FROM \"_sync_outbox\"; PRAGMA user_version = 2;";
            await command.ExecuteNonQueryAsync();
        }
        SqliteConnection.ClearAllPools();
    }
}
