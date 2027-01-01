using Microsoft.EntityFrameworkCore;
using SentenceStudio.Data;
using SentenceStudio.Native;
using SentenceStudio.Native.Device.Library;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Sync.Simulation.Tests;

/// <summary>
/// The links the server makes between words and the texts that hold them (docs/sync-contract.md, "Words in
/// texts"), as a learner's devices meet them: no device makes one, and none of them undoes one it was not shown.
/// </summary>
public sealed class WordPlaceSyncTests(SyncSimulationTests.Server server) : IClassFixture<SyncSimulationTests.Server>
{
    [SimulationFact]
    public async Task A_text_from_one_device_gives_every_device_the_links_to_its_words()
    {
        await using var run = await Run.StartAsync(server);
        var word = await run.AddWordAsync(run.Phone, "익숙하다", "to be familiar");
        var text = await run.AddTextAsync(run.Phone, "이 노래가 이제 익숙해졌어요.");
        Assert.DoesNotContain(text, await run.OnAsync(run.Phone, word));

        await run.SettleAsync();

        foreach (var device in run.Devices)
            Assert.Contains(text, await run.OnAsync(device, word));
    }

    [SimulationFact]
    public async Task A_word_form_open_while_a_link_arrives_keeps_the_link()
    {
        await using var run = await Run.StartAsync(server);
        var word = await run.AddWordAsync(run.Phone, "바다", "sea");
        await run.SettleAsync();
        var open = (await run.Phone.Library().GetOwnedVocabularyAsync(run.Owner, word, default))!.Draft;
        var text = await run.AddTextAsync(run.Tablet, "어제 바다에 갔어요.");
        await run.SettleAsync();

        Assert.Equal(NativeVocabularySaveStatus.Saved,
            await run.Phone.Library().SaveOwnedVocabularyAsync(run.Owner, open with { NativeTerm = "the sea" }, default));
        await run.SettleAsync();

        foreach (var device in run.Devices)
            Assert.Contains(text, await run.OnAsync(device, word));
    }

    [SimulationFact]
    public async Task A_link_taken_away_on_one_device_does_not_come_back_with_the_next_edit_of_the_text()
    {
        await using var run = await Run.StartAsync(server);
        var (sea, city) = (await run.AddWordAsync(run.Phone, "바다", "sea"), await run.AddWordAsync(run.Phone, "도시", "city"));
        var text = await run.AddTextAsync(run.Phone, "바다에 갔어요.");
        await run.SettleAsync();

        Assert.Equal(NativeResourceMutationResult.Success, await run.Tablet.Library().RemoveVocabularyAsync(run.Owner, text, sea, default));
        await run.SettleAsync();
        var original = (await run.Phone.Library().GetAsync(run.Owner, text, default))!.OriginalContent!;
        await run.Phone.Library().SaveContentAsync(run.Owner, text, original, new ResourceContentUpdate("Text", null, null, original.MediaType,
            "Korean", null, "바다와 도시에 갔어요.", null, null), default);
        await run.SettleAsync();

        foreach (var device in run.Devices)
        {
            Assert.DoesNotContain(text, await run.OnAsync(device, sea));
            Assert.Contains(text, await run.OnAsync(device, city));
        }
    }

    /// <summary>One learner on two devices.</summary>
    private sealed class Run(SyncSimulationTests.Server server) : IAsyncDisposable
    {
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "ss-sync-simulation", $"places-{Guid.NewGuid():N}");

        public string Owner { get; } = Guid.NewGuid().ToString();
        public SimulatedDevice Phone => Devices[0];
        public SimulatedDevice Tablet => Devices[1];
        public List<SimulatedDevice> Devices { get; } = [];

        public static async Task<Run> StartAsync(SyncSimulationTests.Server server)
        {
            var run = new Run(server);
            await server.SeedLearnerAsync(run.Owner, 3);
            run.Devices.Add(server.Device("phone", run.Owner, run._folder));
            run.Devices.Add(server.Device("tablet", run.Owner, run._folder));
            await run.SettleAsync();
            return run;
        }

        public async Task<string> AddWordAsync(SimulatedDevice device, string term, string meaning) =>
            (await device.Library().CreateOwnedVocabularyAsync(Owner, new NativeVocabularyEditDraft(string.Empty, default, term, meaning,
                null, "Korean", null, null, null, LexicalUnitType.Word, []), default)).WordId!;

        public async Task<string> AddTextAsync(SimulatedDevice device, string transcript) =>
            (await device.Library().CreateAsync(Owner, new NativeResourceDraft("Text", null, null, Language: "Korean", Transcript: transcript), default)).ResourceId!;

        /// <summary>The resources the device has the word in, which are the server's.</summary>
        public async Task<List<string>> OnAsync(SimulatedDevice device, string word)
        {
            var here = await device.QueryAsync("SELECT \"ResourceId\" FROM \"ResourceVocabularyMapping\" WHERE \"VocabularyWordId\" = @w ORDER BY 1",
                r => r.GetString(0), ("@w", word));
            if (await device.PendingAsync() == 0)
            {
                await using var db = server.Harness.NewContext();
                Assert.Equal((await db.ResourceVocabularyMappings.AsNoTracking().Where(link => link.VocabularyWordId == word)
                    .Select(link => link.ResourceId).ToListAsync()).Order(StringComparer.Ordinal), here.Order(StringComparer.Ordinal));
            }
            return here.ToList();
        }

        public async Task SettleAsync()
        {
            for (var round = 0; ; round++)
            {
                var moved = 0;
                foreach (var device in Devices)
                    if (await device.SyncAsync() is { } result)
                        moved += result.Pushed + result.Refused + result.Pulled;
                if (moved == 0)
                    return;
                Assert.True(round < 10, "Sync did not settle in 10 rounds.");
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
