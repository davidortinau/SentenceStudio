using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Native.Device.Activities;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Tests.Device.Activities;

/// <summary>Conversation history on a real device database: the learner's own, kept on this device.</summary>
public sealed class DeviceConversationStoreTests
{
    private const string Owner = DeviceTestDatabase.OwnerA;

    private static DeviceConversationStore Store(DeviceTestDatabase db) =>
        new(db.Databases, db.Scope, NullLogger<DeviceConversationStore>.Instance);

    [Fact]
    public async Task A_conversation_and_its_chunks_are_saved_read_in_order_and_deleted_without_queueing()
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
        Assert.Empty(await db.OutboxAsync(Owner));

        Assert.True(await store.DeleteConversationAsync(id!));
        Assert.Null(await store.GetConversationAsync(id!));
        Assert.Empty(await store.GetConversationChunksAsync(id!));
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

        using var signedOut = new DeviceTestDatabase(signedIn: null);
        Assert.Null(await Store(signedOut).SaveConversationAsync(new Conversation()));
    }
}
