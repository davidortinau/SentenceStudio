using Microsoft.EntityFrameworkCore;
using SentenceStudio.Contracts.Sync;
using SentenceStudio.DeviceData;
using SentenceStudio.DeviceData.Sync;
using SentenceStudio.Native;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Sync.Simulation.Tests;

/// <summary>
/// My Words across a learner's devices (docs/sync-contract.md, "My Words"): devices that make the
/// list offline make one list, and no order of changes, an older app's included, leaves a word in no resource.
/// </summary>
public sealed class MyWordsSyncTests(SyncSimulationTests.Server server) : IClassFixture<SyncSimulationTests.Server>
{
    [SimulationFact]
    public async Task Two_devices_adding_a_word_offline_with_no_resource_make_one_list_that_holds_both()
    {
        await using var run = await Run.StartAsync(server);
        var (phone, tablet) = (run.Devices[0], run.Devices[1]);
        phone.Online = tablet.Online = false;
        var words = new[] { await run.AddAsync(phone, "하나"), await run.AddAsync(tablet, "둘") };

        phone.Online = tablet.Online = true;
        await run.SettleAsync();

        await run.AssertInMyWordsEverywhereAsync(words);
    }

    [SimulationFact]
    public async Task An_older_apps_unlink_and_delete_put_the_words_in_My_Words_on_every_device()
    {
        await using var run = await Run.StartAsync(server);
        var (older, tablet) = (run.Devices[0], run.Devices[1]);

        // What an app from before the rule writes and queues.
        await older.WriteAsync(async (connection, transaction) =>
        {
            await connection.ExecuteAsync(transaction,
                "DELETE FROM \"ResourceVocabularyMapping\" WHERE \"ResourceId\" = @r; DELETE FROM \"LearningResource\" WHERE \"Id\" = @r",
                default, ("@r", run.Resource));
            await DeviceOutbox.EnqueueResourceLinksAsync(connection, transaction, run.Owner, run.Resource, [run.Words[0]], false,
                DateTime.UtcNow, default);
            await DeviceOutbox.EnqueueResourceDeleteAsync(connection, transaction, run.Owner, run.Resource, DateTime.UtcNow, default);
        });
        await run.SettleAsync();
        await run.AssertInMyWordsEverywhereAsync(run.Words.ToArray());

        // It then deletes the list itself: refused, and it takes the list and its links back.
        await older.WriteAsync(async (connection, transaction) =>
        {
            await connection.ExecuteAsync(transaction,
                "DELETE FROM \"ResourceVocabularyMapping\" WHERE \"ResourceId\" = @r; DELETE FROM \"LearningResource\" WHERE \"Id\" = @r",
                default, ("@r", run.List));
            await DeviceOutbox.EnqueueResourceDeleteAsync(connection, transaction, run.Owner, run.List, DateTime.UtcNow, default);
        });
        await run.SettleAsync();
        await run.AssertInMyWordsEverywhereAsync(run.Words.ToArray());
        Assert.NotNull(tablet);
    }

    [SimulationFact]
    public async Task An_older_apps_import_cut_across_pushes_leaves_its_words_only_in_their_resource()
    {
        await using var run = await Run.StartAsync(server);
        var older = run.Devices[0];
        // More words than one push holds, each queued before the links.
        var words = Enumerable.Range(0, 250).Select(_ => Guid.NewGuid().ToString()).ToList();
        await older.WriteAsync(async (connection, transaction) =>
        {
            var now = DateTime.UtcNow;
            foreach (var id in words)
            {
                var word = new VocabularyWord { Id = id, UserProfileId = run.Owner, TargetLanguageTerm = id, NativeLanguageTerm = "x",
                    Language = "Korean", LexicalUnitType = LexicalUnitType.Word, CreatedAt = now, UpdatedAt = now };
                await SentenceStudio.Native.Device.Library.DeviceLibraryRows.InsertWordAsync(connection, transaction, word, default);
                await DeviceOutbox.EnqueueVocabularyCreateAsync(connection, transaction, run.Owner, id,
                    SentenceStudio.Native.Device.Library.DeviceLibraryRows.WordFields(word), [], now, default);
            }
            foreach (var id in words)
                await SentenceStudio.Native.Device.Library.DeviceLibraryRows.LinkAsync(connection, transaction, run.Resource, id, default);
            await DeviceOutbox.EnqueueResourceLinksAsync(connection, transaction, run.Owner, run.Resource, words, true, now.AddSeconds(2), default);
        });

        await run.SettleAsync();

        await using var db = server.Harness.NewContext();
        var links = await db.ResourceVocabularyMappings.AsNoTracking()
            .Where(link => words.Contains(link.VocabularyWordId) && !link.Resource.IsSmartResource).Select(link => link.ResourceId).ToListAsync();
        Assert.Equal(words.Count, links.Count);
        Assert.All(links, resource => Assert.Equal(run.Resource, resource));
        foreach (var device in run.Devices)
            Assert.Empty(await device.QueryAsync("SELECT \"Id\" FROM \"ResourceVocabularyMapping\" WHERE \"ResourceId\" = @list",
                r => r.GetString(0), ("@list", run.List)));
    }

    [SimulationFact]
    public async Task Two_devices_that_each_take_one_of_a_words_last_links_leave_it_in_My_Words()
    {
        await using var run = await Run.StartAsync(server);
        var (phone, tablet) = (run.Devices[0], run.Devices[1]);
        var word = run.Words[0];
        var other = (await phone.Library().CreateAsync(run.Owner, new NativeResourceDraft("Other", null, null, Language: "Korean"), default)).ResourceId!;
        await phone.Library().AttachVocabularyAsync(run.Owner, other, word, "Korean", default);
        await run.SettleAsync();

        phone.Online = tablet.Online = false;
        Assert.Equal(NativeResourceMutationResult.Success, await phone.Library().RemoveVocabularyAsync(run.Owner, run.Resource, word, default));
        Assert.Equal(NativeResourceMutationResult.Success, await tablet.Library().RemoveVocabularyAsync(run.Owner, other, word, default));
        phone.Online = tablet.Online = true;
        await run.SettleAsync();

        await run.AssertInMyWordsEverywhereAsync(word);
    }

    [SimulationFact]
    public async Task A_word_added_offline_to_a_list_another_device_deletes_is_kept()
    {
        await using var run = await Run.StartAsync(server);
        var (phone, tablet) = (run.Devices[0], run.Devices[1]);
        var first = await run.AddAsync(phone, "하나");
        await run.SettleAsync();

        phone.Online = false;
        var (second, inOne) = (await run.AddAsync(phone, "둘"), await run.AddAsync(phone, "셋", run.Resource));
        await tablet.Library().DeleteOwnedVocabularyAsync(run.Owner, first, default);
        Assert.Equal(NativeResourceMutationResult.Success, await tablet.Library().DeleteAsync(run.Owner, run.List, default));
        Assert.Equal(NativeResourceMutationResult.Success, await tablet.Library().DeleteAsync(run.Owner, run.Resource, default));
        await tablet.SyncAsync();
        phone.Online = true;
        await run.SettleAsync();

        await run.AssertInMyWordsEverywhereAsync(second, inOne);
    }

    /// <summary>One learner on two devices, three words and the resource they are in.</summary>
    private sealed class Run(SyncSimulationTests.Server server, string owner) : IAsyncDisposable
    {
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "ss-sync-simulation", $"mywords-{Guid.NewGuid():N}");

        public string Owner => owner;
        public string List => SyncIds.MyWords(owner, "Korean");
        public string Resource { get; private set; } = string.Empty;
        public List<string> Words { get; } = [];
        public List<SimulatedDevice> Devices { get; } = [];

        public static async Task<Run> StartAsync(SyncSimulationTests.Server server)
        {
            var run = new Run(server, Guid.NewGuid().ToString());
            var seeded = await server.SeedLearnerAsync(run.Owner, 9);
            await using (var db = server.Harness.NewContext())
            {
                run.Resource = await db.ResourceVocabularyMappings.AsNoTracking()
                    .Where(link => link.VocabularyWordId == seeded[0]).Select(link => link.ResourceId).SingleAsync();
                run.Words.AddRange(await db.ResourceVocabularyMappings.AsNoTracking()
                    .Where(link => link.ResourceId == run.Resource).Select(link => link.VocabularyWordId).ToListAsync());
            }
            run.Devices.Add(server.Device("phone", run.Owner, run._folder));
            run.Devices.Add(server.Device("tablet", run.Owner, run._folder));
            foreach (var device in run.Devices)
                await device.SyncAsync();
            return run;
        }

        public async Task<string> AddAsync(SimulatedDevice device, string term, params string[] resources)
        {
            var made = await device.Library().CreateOwnedVocabularyAsync(owner, new NativeVocabularyEditDraft(string.Empty,
                default, term, "meaning", null, "Korean", null, null, null, LexicalUnitType.Word, resources), default);
            Assert.Equal(NativeVocabularySaveStatus.Saved, made.Status);
            return made.WordId!;
        }

        public async Task SettleAsync()
        {
            for (var round = 0; ; round++)
            {
                var moved = 0;
                foreach (var device in Devices)
                {
                    var result = await device.SyncAsync();
                    moved += result is null ? 0 : result.Pushed + result.Refused + result.Pulled;
                }
                if (moved == 0)
                    return;
                Assert.True(round < 10, "Sync did not settle in 10 rounds.");
            }
        }

        /// <summary>The words are in My Words, in no other resource, and every device holds the server's links and one list.</summary>
        public async Task AssertInMyWordsEverywhereAsync(params string[] words)
        {
            await using var db = server.Harness.NewContext();
            Assert.Equal([List], await db.LearningResources.AsNoTracking()
                .Where(resource => resource.UserProfileId == owner && resource.Tags == MyWords.Tag).Select(resource => resource.Id).ToListAsync());
            foreach (var word in words)
            {
                Assert.Equal([List], await db.ResourceVocabularyMappings.AsNoTracking()
                    .Where(link => link.VocabularyWordId == word && !link.Resource.IsSmartResource)
                    .Select(link => link.ResourceId).ToListAsync());
                foreach (var device in Devices)
                    Assert.Equal([List], await device.QueryAsync(
                        """
                        SELECT m."ResourceId" FROM "ResourceVocabularyMapping" m
                        LEFT JOIN "LearningResource" r ON r."Id" = m."ResourceId"
                        WHERE m."VocabularyWordId" = @w AND coalesce(r."IsSmartResource", 0) = 0
                        """, r => r.GetString(0), ("@w", word)));
            }
            foreach (var device in Devices)
            {
                Assert.Equal(1, (await device.QueryAsync("SELECT \"Id\" FROM \"LearningResource\" WHERE \"Id\" = @id",
                    r => r.GetString(0), ("@id", List))).Count);
                Assert.Equal(0, await device.PendingAsync());
            }
        }

        public ValueTask DisposeAsync()
        {
            foreach (var device in Devices)
                device.Dispose();
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(_folder))
                Directory.Delete(_folder, recursive: true);
            return ValueTask.CompletedTask;
        }
    }
}
