using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Native.Device.Activities;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Tests.Device.Activities;

/// <summary>Conversation history on a real device database: the learner's own, each change queued for the server.</summary>
public sealed class DeviceConversationStoreTests
{
    private const string Owner = DeviceTestDatabase.OwnerA;

    private static DeviceConversationStore Store(DeviceTestDatabase db) =>
        new(db.Databases, db.Scope, NullLogger<DeviceConversationStore>.Instance);

    [Fact]
    public async Task A_conversation_and_its_chunks_are_saved_read_in_order_queued_and_deleted()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(Owner);
        var store = Store(db);
        var conversation = new Conversation { Language = "Korean" };

        var id = await store.SaveConversationAsync(conversation);
        var later = new ConversationChunk(id!, DateTime.UtcNow.AddMinutes(1), "Me", "두 번째", ConversationRole.User);
        var first = new ConversationChunk(id!, DateTime.UtcNow, "김철수", "안녕하세요", ConversationRole.Assistant)
        {
            Comprehension = 0.5,
        };
        Assert.True(await store.SaveConversationChunkAsync(later));
        Assert.True(await store.SaveConversationChunkAsync(first));

        Assert.Equal(conversation.Id, id);
        var recent = await store.GetMostRecentConversationAsync();
        Assert.Equal(["안녕하세요", "두 번째"], recent!.Chunks!.Select(c => c.Text));
        Assert.Equal(0.5, recent.Chunks![0].Comprehension);
        Assert.Equal(ConversationRole.Assistant, recent.Chunks[0].Role);
        Assert.Single(await store.GetAllConversationsAsync());
        Assert.Equal(2, (await store.GetConversationChunksAsync(id!)).Count);
        Assert.Equal(
            [("row.upsert", "Conversation", id), ("row.upsert", "ConversationChunk", later.Id),
                ("row.upsert", "ConversationChunk", first.Id)],
            (await db.OutboxAsync(Owner)).Select(q => (q.Kind, q.Table, q.Row)));

        Assert.True(await store.DeleteConversationAsync(id!));
        Assert.Null(await store.GetConversationAsync(id!));
        Assert.Empty(await store.GetConversationChunksAsync(id!));
        // The server's delete removes the messages with the conversation.
        var removed = (await db.OutboxAsync(Owner))[^1];
        Assert.Equal(("row.delete", "Conversation", id), (removed.Kind, removed.Table, removed.Row));
    }

    [Fact]
    public async Task A_message_is_deleted_alone_and_the_delete_is_queued_another_learners_is_refused()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(Owner);
        await db.ExecAsync(Owner,
            """
            INSERT INTO "Conversation" ("Id", "CreatedAt", "Language", "UserProfileId") VALUES ('theirs', @now, 'Korean', @other);
            INSERT INTO "ConversationChunk" ("Id", "SentTime", "ConversationId", "Role", "Comprehension", "UserProfileId")
            VALUES ('their-chunk', @now, 'theirs', 0, 0, @other);
            """, ("@now", DateTime.UtcNow), ("@other", DeviceTestDatabase.OwnerB));
        var store = Store(db);
        var id = await store.SaveConversationAsync(new Conversation { Language = "Korean" });
        var kept = new ConversationChunk(id!, DateTime.UtcNow, "AI", "안녕하세요", ConversationRole.Assistant);
        var unanswered = new ConversationChunk(id!, DateTime.UtcNow.AddSeconds(1), "Me", "커피", ConversationRole.User);
        Assert.True(await store.SaveConversationChunkAsync(kept));
        Assert.True(await store.SaveConversationChunkAsync(unanswered));

        Assert.True(await store.DeleteConversationChunkAsync(unanswered.Id));

        Assert.Equal(["안녕하세요"], (await store.GetConversationChunksAsync(id!)).Select(c => c.Text));
        var removed = (await db.OutboxAsync(Owner))[^1];
        Assert.Equal(("row.delete", "ConversationChunk", unanswered.Id), (removed.Kind, removed.Table, removed.Row));
        Assert.False(await store.DeleteConversationChunkAsync("their-chunk"));
        Assert.False(await store.DeleteConversationChunkAsync(unanswered.Id));
        Assert.Single(await db.QueryAsync(Owner, "SELECT 1 FROM \"ConversationChunk\" WHERE \"Id\" = 'their-chunk'", r => 1));
    }

    [Fact]
    public async Task Another_learners_conversation_is_neither_read_nor_written_nor_joined()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(Owner);
        await db.ExecAsync(Owner,
            "INSERT INTO \"Conversation\" (\"Id\", \"CreatedAt\", \"Language\", \"UserProfileId\") VALUES ('theirs', @now, 'Korean', @other)",
            ("@now", DateTime.UtcNow), ("@other", DeviceTestDatabase.OwnerB));
        var store = Store(db);

        Assert.Null(await store.GetConversationAsync("theirs"));
        Assert.Null(await store.SaveConversationAsync(new Conversation { Id = "theirs" }));
        Assert.False(await store.SaveConversationChunkAsync(new ConversationChunk { ConversationId = "theirs", Text = "x" }));
        Assert.False(await store.DeleteConversationAsync("theirs"));
        Assert.Empty(await store.GetAllConversationsAsync());
        Assert.Empty(await db.OutboxAsync(Owner));

        using var signedOut = new DeviceTestDatabase(signedIn: null);
        Assert.Null(await Store(signedOut).SaveConversationAsync(new Conversation()));
    }
}
