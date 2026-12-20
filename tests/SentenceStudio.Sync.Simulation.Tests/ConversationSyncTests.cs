using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Api.Sync.V2;
using SentenceStudio.Contracts.Sync;
using SentenceStudio.Native.Device.Activities;
using SentenceStudio.Services.Plans;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Sync.Simulation.Tests;

/// <summary>
/// Conversation history across a learner's devices and the web (docs/sync-contract.md): a
/// conversation started on one device reaches the server and the other device, the web's reaches
/// the devices, a delete removes the messages everywhere, and nothing crosses to another learner.
/// </summary>
public sealed class ConversationSyncTests(SyncSimulationTests.Server server) : IClassFixture<SyncSimulationTests.Server>
{
    [SimulationFact]
    public async Task Conversations_from_devices_and_the_web_reach_every_device_of_their_learner_only()
    {
        var owner = Guid.NewGuid().ToString();
        var stranger = Guid.NewGuid().ToString();
        var folder = Path.Combine(Path.GetTempPath(), "ss-sync-simulation", $"conversations-{Guid.NewGuid():N}");
        await server.SeedLearnerAsync(owner, 3);
        await server.SeedLearnerAsync(stranger, 3);
        using var phone = server.Device("phone", owner, folder);
        using var tablet = server.Device("tablet", owner, folder);
        using var other = server.Device("other", stranger, folder);
        try
        {
            foreach (var device in new[] { phone, tablet, other })
                await device.SyncAsync();

            // The phone talks offline; the message is graded after the reply.
            phone.Online = false;
            var phoneStore = Store(phone, owner);
            var started = await phoneStore.SaveConversationAsync(new Conversation { Language = "Korean" });
            Assert.NotNull(started);
            var mine = new ConversationChunk
            {
                ConversationId = started!, Author = "Me", Role = ConversationRole.User, Text = "안녕하세요",
                SentTime = DateTime.UtcNow,
            };
            Assert.True(await phoneStore.SaveConversationChunkAsync(mine));
            mine.Comprehension = 80;
            Assert.True(await phoneStore.SaveConversationChunkAsync(mine));
            Assert.True(await phoneStore.SaveConversationChunkAsync(new ConversationChunk
            {
                ConversationId = started!, Author = "AI", Role = ConversationRole.Assistant, Text = "반가워요",
                SentTime = DateTime.UtcNow,
            }));

            // The web starts one of its own meanwhile.
            var fromWeb = Guid.NewGuid().ToString();
            await using (var db = server.Harness.NewContext())
            {
                db.Conversations.Add(new Conversation
                {
                    Id = fromWeb, UserProfileId = owner, Language = "Korean", CreatedAt = DateTime.UtcNow,
                });
                db.ConversationChunks.Add(new ConversationChunk
                {
                    Id = Guid.NewGuid().ToString(), ConversationId = fromWeb, UserProfileId = owner, Author = "AI",
                    Role = ConversationRole.Assistant, Text = "어서 오세요", SentTime = DateTime.UtcNow,
                });
                await db.SaveChangesAsync();
            }

            phone.Online = true;
            foreach (var device in new[] { phone, tablet, other })
                await device.SyncAsync();

            await using (var db = server.Harness.NewContext())
            {
                var stored = await db.ConversationChunks.AsNoTracking().SingleAsync(c => c.Id == mine.Id);
                Assert.Equal(owner, stored.UserProfileId);
                Assert.Equal(80, stored.Comprehension);
                Assert.Equal(2, await db.ConversationChunks.CountAsync(c => c.ConversationId == started));
            }
            var tabletStore = Store(tablet, owner);
            var onTablet = await tabletStore.GetAllConversationsAsync();
            Assert.Equal(new[] { started, fromWeb }.Order(), onTablet.Select(c => c.Id).Order());
            Assert.Equal(2, onTablet.Single(c => c.Id == started).Chunks.Count);
            Assert.Single((await Store(phone, owner).GetAllConversationsAsync()).Where(c => c.Id == fromWeb));
            Assert.Empty(await Store(other, stranger).GetAllConversationsAsync());

            // The tablet deletes the phone's conversation while the phone, offline, adds to it.
            phone.Online = false;
            Assert.True(await phoneStore.SaveConversationChunkAsync(new ConversationChunk
            {
                ConversationId = started!, Author = "Me", Role = ConversationRole.User, Text = "또 만나요",
                SentTime = DateTime.UtcNow,
            }));
            Assert.True(await tabletStore.DeleteConversationAsync(started!));
            await tablet.SyncAsync();
            phone.Online = true;
            for (var round = 0; round < 3; round++)
                foreach (var device in new[] { phone, tablet })
                    await device.SyncAsync();

            await using (var db = server.Harness.NewContext())
            {
                Assert.False(await db.Conversations.AnyAsync(c => c.Id == started));
                Assert.False(await db.ConversationChunks.AnyAsync(c => c.ConversationId == started));
            }
            foreach (var device in new[] { phone, tablet })
            {
                Assert.Equal([fromWeb], (await Store(device, owner).GetAllConversationsAsync()).Select(c => c.Id));
                Assert.Empty(await device.QueryAsync("SELECT \"Id\" FROM \"ConversationChunk\" WHERE \"ConversationId\" = @id",
                    r => r.GetString(0), ("@id", started!)));
                Assert.Equal(0, await device.PendingAsync());
            }
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(folder))
                Directory.Delete(folder, recursive: true);
        }
    }

    [SimulationFact]
    public async Task A_message_in_another_learners_conversation_is_refused()
    {
        var owner = Guid.NewGuid().ToString();
        var stranger = Guid.NewGuid().ToString();
        await server.SeedLearnerAsync(owner, 3);
        await server.SeedLearnerAsync(stranger, 3);
        var theirs = Guid.NewGuid().ToString();
        await using (var db = server.Harness.NewContext())
        {
            db.Conversations.Add(new Conversation
            {
                Id = theirs, UserProfileId = stranger, Language = "Korean", CreatedAt = DateTime.UtcNow,
            });
            await db.SaveChangesAsync();
        }

        var message = Guid.NewGuid().ToString();
        var push = new SyncPushRequest(Guid.NewGuid().ToString(),
        [
            Upsert("ConversationChunk", message, new Dictionary<string, object?>
            {
                ["SentTime"] = "2026-12-20T10:00:00.0000000Z", ["ConversationId"] = theirs, ["Role"] = 0,
                ["Text"] = "hi", ["Comprehension"] = 0.0,
            }),
            Upsert("Conversation", theirs, new Dictionary<string, object?>
            {
                ["CreatedAt"] = "2026-12-20T10:00:00.0000000Z", ["Language"] = "Japanese",
            }),
            new SyncPushedChange(Guid.NewGuid().ToString(), SyncChangeKinds.RowDelete,
                JsonSerializer.SerializeToElement(new SyncRowDelete("Conversation", theirs), Web), DateTime.UtcNow),
        ]);
        await using (var db = server.Harness.NewContext())
        {
            var answer = await DeviceSyncEndpoints.PushAsync(db, owner, push, NullLogger.Instance, default);
            Assert.All(answer.Results, result => Assert.Equal(SyncPushStatus.Refused, result.Status));
        }
        await using (var db = server.Harness.NewContext())
        {
            Assert.False(await db.ConversationChunks.AnyAsync(c => c.Id == message));
            var kept = await db.Conversations.AsNoTracking().SingleAsync(c => c.Id == theirs);
            Assert.Equal(stranger, kept.UserProfileId);
            Assert.Equal("Korean", kept.Language);
        }
    }

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private static SyncPushedChange Upsert(string table, string id, Dictionary<string, object?> fields) =>
        new(Guid.NewGuid().ToString(), SyncChangeKinds.RowUpsert,
            JsonSerializer.SerializeToElement(new SyncRowUpsert(table, id, JsonSerializer.SerializeToElement(fields)), Web),
            DateTime.UtcNow);

    private static DeviceConversationStore Store(SimulatedDevice device, string owner) =>
        new(device.Databases, new Learner(owner), NullLogger<DeviceConversationStore>.Instance);

    private sealed class Learner(string id) : IUserScopeProvider
    {
        public string UserProfileId => id;

        public bool TryGetUserProfileId(out string userProfileId)
        {
            userProfileId = id;
            return true;
        }
    }
}
