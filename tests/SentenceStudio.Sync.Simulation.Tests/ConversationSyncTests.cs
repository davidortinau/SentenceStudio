using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Api.Sync.V2;
using SentenceStudio.Contracts.Sync;
using SentenceStudio.DeviceData;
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

    /// <summary>
    /// The history the clients keep: a conversation saved as it happens on the phone is listed and
    /// continued on the tablet, a message the tablet took back (no reply came) leaves every copy,
    /// and the phone's delete reaches the tablet and the server.
    /// </summary>
    [SimulationFact]
    public async Task A_saved_conversation_is_continued_on_another_device_and_its_delete_reaches_every_copy()
    {
        var owner = Guid.NewGuid().ToString();
        var folder = Path.Combine(Path.GetTempPath(), "ss-sync-simulation", $"conversation-history-{Guid.NewGuid():N}");
        await server.SeedLearnerAsync(owner, 3);
        using var phone = server.Device("phone", owner, folder);
        using var tablet = server.Device("tablet", owner, folder);
        try
        {
            var phoneStore = Store(phone, owner);
            var started = new SentenceStudio.Services.ConversationTranscript("Korean", null);
            started.Hold(Chunk("어서 오세요", ConversationRole.Assistant));
            Assert.True(await started.SaveAsync(phoneStore, Chunk("커피 주세요", ConversationRole.User),
                Chunk("네, 잠시만요", ConversationRole.Assistant)));
            await phone.SyncAsync();
            await tablet.SyncAsync();

            var tabletStore = Store(tablet, owner);
            var listed = SentenceStudio.Services.ConversationHistory.Summaries(await tabletStore.GetAllConversationsAsync(), "Korean");
            Assert.Equal([started.ConversationId], listed.Select(item => item.Id));
            Assert.Equal(3, listed[0].MessageCount);
            var continued = SentenceStudio.Services.ConversationTranscript.Resume(
                (await tabletStore.GetConversationAsync(started.ConversationId))!);
            Assert.True(await continued.SaveAsync(tabletStore, Chunk("감사합니다", ConversationRole.User),
                Chunk("또 오세요", ConversationRole.Assistant)));
            var unanswered = Chunk("하나 더", ConversationRole.User);
            Assert.True(await continued.SaveAsync(tabletStore, unanswered));
            await tablet.SyncAsync();
            Assert.True(await continued.ForgetAsync(tabletStore, unanswered));
            await tablet.SyncAsync();
            await phone.SyncAsync();

            var expected = new[] { "어서 오세요", "커피 주세요", "네, 잠시만요", "감사합니다", "또 오세요" };
            Assert.Equal(expected, (await phoneStore.GetConversationChunksAsync(started.ConversationId)).Select(c => c.Text));
            await using (var db = server.Harness.NewContext())
            {
                Assert.Equal(expected, await db.ConversationChunks.Where(c => c.ConversationId == started.ConversationId)
                    .OrderBy(c => c.SentTime).Select(c => c.Text).ToListAsync());
                Assert.Equal(1, await db.Conversations.CountAsync(c => c.UserProfileId == owner));
            }

            Assert.True(await phoneStore.DeleteConversationAsync(started.ConversationId));
            await phone.SyncAsync();
            await tablet.SyncAsync();

            Assert.Empty(await tabletStore.GetAllConversationsAsync());
            Assert.Empty(await tablet.QueryAsync("SELECT \"Id\" FROM \"ConversationChunk\"", r => r.GetString(0)));
            await using (var db = server.Harness.NewContext())
            {
                Assert.False(await db.Conversations.AnyAsync(c => c.UserProfileId == owner));
                Assert.False(await db.ConversationChunks.AnyAsync(c => c.UserProfileId == owner));
            }
            foreach (var device in new[] { phone, tablet })
                Assert.Equal(0, await device.PendingAsync());
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(folder))
                Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>
    /// A device that kept conversations before they synced (the build before conversations synced
    /// queued nothing for them) upgrades, and the learner continues an older one before the first
    /// sync: the server refuses the message without removing it (its conversation is not there
    /// yet), the upgrade queues the older conversations and their messages, and everything reaches
    /// the server and the learner's other device with nothing deleted on the phone.
    /// </summary>
    [SimulationFact]
    public async Task Conversations_kept_before_sync_reach_the_server_when_one_is_continued_after_the_upgrade()
    {
        var owner = Guid.NewGuid().ToString();
        var folder = Path.Combine(Path.GetTempPath(), "ss-sync-simulation", $"conversation-upgrade-{Guid.NewGuid():N}");
        await server.SeedLearnerAsync(owner, 3);
        using var phone = server.Device("phone", owner, folder);
        using var tablet = server.Device("tablet", owner, folder);
        try
        {
            // One the server holds already (the web's), on the phone by a pull.
            var fromWeb = Guid.NewGuid().ToString();
            await using (var db = server.Harness.NewContext())
            {
                db.Conversations.Add(new Conversation
                {
                    Id = fromWeb, UserProfileId = owner, Language = "Korean", CreatedAt = DateTime.UtcNow.AddDays(-2),
                });
                db.ConversationChunks.Add(new ConversationChunk
                {
                    Id = Guid.NewGuid().ToString(), ConversationId = fromWeb, UserProfileId = owner, Author = "AI",
                    Role = ConversationRole.Assistant, Text = "어서 오세요", SentTime = DateTime.UtcNow.AddDays(-2),
                    Comprehension = 0,
                });
                await db.SaveChangesAsync();
            }
            await phone.SyncAsync();

            // Two kept on the phone alone, as the build before this one left them: nothing queued.
            var older = new[] { Guid.NewGuid().ToString(), Guid.NewGuid().ToString() };
            var database = await phone.Databases.ForOwnerAsync(owner, default);
            var day = DateTime.UtcNow.AddDays(-1);
            await database.WriteAsync((connection, transaction) => connection.ExecuteAsync(transaction,
                """
                INSERT INTO "Conversation" ("Id", "CreatedAt", "Language", "UserProfileId")
                VALUES (@a, @day, 'Korean', @owner), (@b, @day, 'Korean', @owner);
                INSERT INTO "ConversationChunk" ("Id", "SentTime", "Author", "ConversationId", "Role", "Text",
                    "Comprehension", "UserProfileId")
                VALUES (@a1, @day, 'Me', @a, 0, '커피 주세요', 70, @owner),
                       (@a2, @later, 'AI', @a, 1, '네, 잠시만요', 0, @owner),
                       (@b1, @day, 'Me', @b, 0, '안녕하세요', 0, @owner);
                """, default, ("@a", older[0]), ("@b", older[1]), ("@day", day), ("@later", day.AddSeconds(5)),
                ("@owner", owner), ("@a1", Guid.NewGuid().ToString()), ("@a2", Guid.NewGuid().ToString()),
                ("@b1", Guid.NewGuid().ToString())), default);
            await using (var file = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={database.Path}"))
            {
                await file.OpenAsync();
                await using var command = file.CreateCommand();
                command.CommandText = "DROP TABLE \"_sync_backfill\"; DROP TABLE \"DailyReviewWord\"; DROP TABLE \"DailyReviewAnswer\"; "
                    + "ALTER TABLE \"LearningResource\" DROP COLUMN \"SourceKind\"; "
                    + "DELETE FROM \"_sync_catchup\" WHERE \"TableName\" LIKE 'DailyReview%' OR \"TableName\" = 'LearningResource'; PRAGMA user_version = 2;";
                await command.ExecuteNonQueryAsync();
            }
            Assert.Equal(0, await phone.PendingAsync());

            // The upgrade; the learner continues the older conversation before any sync.
            phone.Restart();
            var phoneStore = Store(phone, owner);
            var resumed = SentenceStudio.Services.ConversationTranscript.Resume(
                (await phoneStore.GetConversationAsync(older[0]))!);
            Assert.True(await resumed.SaveAsync(phoneStore, Chunk("또 왔어요", ConversationRole.User),
                Chunk("반가워요", ConversationRole.Assistant)));

            await phone.SyncAsync();
            await tablet.SyncAsync();

            var expected = new[] { "커피 주세요", "네, 잠시만요", "또 왔어요", "반가워요" };
            Assert.Equal(expected, (await phoneStore.GetConversationChunksAsync(older[0])).Select(c => c.Text));
            Assert.Equal(["안녕하세요"], (await phoneStore.GetConversationChunksAsync(older[1])).Select(c => c.Text));
            Assert.Single(await phoneStore.GetConversationChunksAsync(fromWeb));
            Assert.Equal(0, await phone.PendingAsync());
            await using (var db = server.Harness.NewContext())
            {
                Assert.Equal(new[] { fromWeb, older[0], older[1] }.Order(),
                    (await db.Conversations.Where(c => c.UserProfileId == owner).Select(c => c.Id).ToListAsync()).Order());
                Assert.Equal(expected, await db.ConversationChunks.Where(c => c.ConversationId == older[0])
                    .OrderBy(c => c.SentTime).Select(c => c.Text).ToListAsync());
                Assert.Equal(70, (await db.ConversationChunks.SingleAsync(c => c.Text == "커피 주세요"
                    && c.ConversationId == older[0])).Comprehension);
                Assert.Equal(1, await db.ConversationChunks.CountAsync(c => c.ConversationId == older[1]));
                Assert.Equal(1, await db.ConversationChunks.CountAsync(c => c.ConversationId == fromWeb));
            }
            var tabletStore = Store(tablet, owner);
            Assert.Equal(expected, (await tabletStore.GetConversationChunksAsync(older[0])).Select(c => c.Text));
            Assert.Equal(3, (await tabletStore.GetAllConversationsAsync()).Count);

            // Once: a later sync queues nothing again.
            await phone.SyncAsync();
            Assert.Equal(0, await phone.PendingAsync());
            Assert.Empty(await phone.QueryAsync("SELECT \"TableName\" FROM \"_sync_backfill\"", r => r.GetString(0)));
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(folder))
                Directory.Delete(folder, recursive: true);
        }
    }

    private static long _spoken = DateTime.UtcNow.AddMinutes(-10).Ticks;

    // A second apart, so ordering by sent time is the order spoken; in the past, as the server
    // orders a delete against the message's sent time.
    private static ConversationChunk Chunk(string text, ConversationRole role) => new()
    {
        Text = text, Role = role, Author = role == ConversationRole.User ? "Me" : "AI",
        SentTime = new DateTime(Interlocked.Add(ref _spoken, TimeSpan.TicksPerSecond), DateTimeKind.Utc),
    };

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
