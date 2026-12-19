using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.DeviceData;
using SentenceStudio.Native.Device.Activities;
using SentenceStudio.Native.Device.Library;
using SentenceStudio.Services;
using SentenceStudio.Services.Plans;
using SentenceStudio.Shared.Models;
using Xunit.Abstractions;

namespace SentenceStudio.Sync.Simulation.Tests;

/// <summary>
/// The learner actions of the vocabulary-driven activities (docs/nativeaot-phase2-plan.md, batch
/// C) for the simulation: "Remember this word" in Reading (<c>vocabulary.create</c> with its link,
/// or <c>resource.link</c>) and a lookup in Reading or Writing (<c>row.upsert</c> of
/// <c>VocabularyLookup</c>, ordered by the lookup's time, the earlier first-lookup time kept).
/// Answers, activity rows and rounds of these activities are batch 0's steps. The generator in
/// <see cref="SyncSimulationTests"/> picks <see cref="ActivitySteps.StepAsync"/> and calls
/// <see cref="ActivitySteps.CheckAsync"/> at the end; <see cref="ActivityStepsSimulationTests"/>
/// runs them on their own until the batches are merged.
/// </summary>
internal sealed class ActivitySteps(Random random, string owner)
{
    // A pool small enough that devices look up the same text, so the merge rule is exercised.
    private static readonly string[] LookupTexts = ["사과", "물", "학교", "친구", "오늘", "공원"];

    private readonly Dictionary<string, DateTime> _first = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (DateTime At, string Translation)> _last = new(StringComparer.Ordinal);
    private readonly HashSet<string> _remembered = new(StringComparer.Ordinal);
    private int _counter;
    private DateTime _virtualNow = DateTime.UtcNow.AddHours(-1);

    /// <summary>One action by <paramref name="device"/>; returns what the step log says.</summary>
    public async Task<string> StepAsync(SimulatedDevice device)
    {
        var scope = new SignedIn(device.Owner);
        if (random.Next(2) == 0)
        {
            var resource = (await device.QueryAsync("SELECT \"Id\" FROM \"LearningResource\" ORDER BY \"Id\"", r => r.GetString(0)))
                [random.Next(3)];
            var term = $"새단어-{device.Name}-{_counter++}";
            var status = await new DeviceActivityVocabulary(device.Databases, scope,
                new DeviceResourceStore(device.Databases, scope, NullLogger<DeviceResourceStore>.Instance),
                NullLogger<DeviceActivityVocabulary>.Instance).CreateAndAttachOwnedVocabularyAsync(
                resource, new VocabularyWord { TargetLanguageTerm = term, NativeLanguageTerm = "new word" }, "Korean", device.Owner);
            if (status != ResourceVocabularyWriteStatus.Success)
                throw new InvalidOperationException($"Remembering {term} was {status}.");
            _remembered.Add(term);
            return $"remembers {term}";
        }

        var text = LookupTexts[random.Next(LookupTexts.Length)];
        // One clock for every device (not skewed yet), a distinct second per lookup, so the latest is unambiguous.
        _virtualNow = _virtualNow.AddSeconds(1);
        var at = _virtualNow;
        var translation = $"{text} by {device.Name} #{_counter++}";
        var recorded = await new DeviceVocabularyLookupRepository(device.Databases, scope,
            new DeviceResourceStore(device.Databases, scope, NullLogger<DeviceResourceStore>.Instance),
            NullLogger<VocabularyLookupRepository>.Instance, new FixedClock(at)).RecordAsync(device.Owner, new VocabularyLookupEntry(
            text, translation, VocabularyLookupOrigin.OwnedTargetTerm,
            random.Next(2) == 0 ? VocabularyLookupActivity.Reading : VocabularyLookupActivity.Writing));
        if (recorded != VocabularyLookupRecordStatus.Recorded)
            throw new InvalidOperationException($"Looking up {text} was {recorded}.");
        _first[text] = _first.TryGetValue(text, out var first) && first < at ? first : at;
        if (!_last.TryGetValue(text, out var last) || at > last.At)
            _last[text] = (at, translation);
        return $"looks up {text} at {at:HH:mm:ss}";
    }

    /// <summary>The server holds each remembered word once, linked, and one lookup row per text with the merged times.</summary>
    public async Task CheckAsync(ApplicationDbContext db)
    {
        var words = await db.VocabularyWords.AsNoTracking()
            .Where(w => w.UserProfileId == owner && w.TargetLanguageTerm!.StartsWith("새단어-"))
            .Select(w => new { w.Id, w.TargetLanguageTerm }).ToListAsync();
        Assert.Equal(_remembered.Order(), words.Select(w => w.TargetLanguageTerm!).Order());
        var linked = await db.ResourceVocabularyMappings.AsNoTracking()
            .Where(m => words.Select(w => w.Id).Contains(m.VocabularyWordId)).Select(m => m.VocabularyWordId).ToListAsync();
        Assert.Equal(words.Select(w => w.Id).Order(), linked.Order());

        var lookups = await db.VocabularyLookups.AsNoTracking().Where(l => l.UserProfileId == owner).ToListAsync();
        Assert.Equal(_last.Keys.Order(), lookups.Select(l => l.Text).Order());
        foreach (var lookup in lookups)
        {
            Assert.Equal(SyncIds.VocabularyLookup(owner, "Korean", VocabularyLookupDirection.ToNative, lookup.Text), lookup.Id);
            Assert.Equal(_last[lookup.Text].Translation, lookup.Translation);
            Assert.Equal(_last[lookup.Text].At, lookup.LastLookedUpAt, TimeSpan.FromMilliseconds(1));
            // The server keeps the earlier first-lookup time only of edits it accepts, and refuses a lookup
            // older than the stored one whole, so an offline device's earlier first lookup can be lost
            // (a gap for the server's rule, docs/nativeaot-phase2-plan.md): it is never earlier than the
            // first made nor later than the last.
            Assert.InRange(lookup.FirstLookedUpAt, _first[lookup.Text].AddMilliseconds(-1), lookup.LastLookedUpAt);
        }
    }

    private sealed class FixedClock(DateTime at) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(DateTime.SpecifyKind(at, DateTimeKind.Utc));
    }

    private sealed class SignedIn(string owner) : IUserScopeProvider
    {
        public string UserProfileId => owner;

        public bool TryGetUserProfileId(out string userProfileId)
        {
            userProfileId = owner;
            return true;
        }
    }
}

/// <summary>
/// The activity steps alone: one learner on three devices, 120 steps of offline, online, sync,
/// restart, a lost push answer, remembering a word and looking one up, then every device syncs
/// until nothing moves and the devices equal the server's rows.
/// </summary>
public sealed class ActivityStepsSimulationTests(SyncSimulationTests.Server server, ITestOutputHelper output)
    : IClassFixture<SyncSimulationTests.Server>
{
    private const int Steps = 120;

    public static TheoryData<int> Seeds()
    {
        var data = new TheoryData<int>();
        for (var seed = 1; seed <= 5; seed++)
            data.Add(seed);
        return data;
    }

    [SimulationTheory]
    [MemberData(nameof(Seeds))]
    public async Task Remembered_words_and_lookups_end_the_same_on_every_device_and_the_server(int seed)
    {
        var random = new Random(seed);
        var folder = Path.Combine(Path.GetTempPath(), "ss-sync-simulation", $"activities-{seed}-{Guid.NewGuid():N}");
        var owner = Guid.NewGuid().ToString();
        await server.SeedLearnerAsync(owner, 30);
        var steps = new ActivitySteps(random, owner);
        var devices = Enumerable.Range(1, 3).Select(i => server.Device($"device{i}", owner, folder)).ToList();
        var log = new List<string>();
        try
        {
            foreach (var device in devices)
                await device.SyncAsync();
            for (var step = 0; step < Steps; step++)
            {
                var device = devices[random.Next(devices.Count)];
                var roll = random.Next(100);
                string what;
                if (roll < 8)
                {
                    device.Online = !device.Online;
                    what = device.Online ? "comes online" : "goes offline";
                }
                else if (roll < 28)
                {
                    var result = await device.SyncAsync();
                    what = result is null ? "sync (offline, skipped)" : $"sync: pushed {result.Pushed}, refused {result.Refused}, pulled {result.Pulled}";
                }
                else if (roll < 33)
                {
                    device.Restart();
                    what = "restarts";
                }
                else if (roll < 38)
                {
                    await device.SyncAsync(loseTheAnswer: true);
                    what = "sync with the push's answer lost";
                }
                else
                    what = await steps.StepAsync(device);
                log.Add($"{step,3} {device.Name}: {what}");
            }

            foreach (var device in devices)
                device.Online = true;
            for (var round = 0; ; round++)
            {
                var moved = 0;
                foreach (var device in devices)
                {
                    var result = await device.SyncAsync();
                    moved += result!.Pushed + result.Refused + result.Pulled;
                }
                if (moved == 0)
                    break;
                Assert.True(round < 10, "Sync did not settle in 10 rounds.");
            }

            await using var db = server.Harness.NewContext();
            await steps.CheckAsync(db);
            using var reference = server.Device("reference", owner, folder);
            await reference.SyncAsync();
            var expected = await reference.SnapshotAsync();
            foreach (var device in devices)
            {
                Assert.Equal(0, await device.PendingAsync());
                var actual = await device.SnapshotAsync();
                foreach (var table in new[] { "VocabularyLookup", "VocabularyWord", "ResourceVocabularyMapping" })
                    Assert.True(expected[table].SequenceEqual(actual[table]), $"{device.Name} {table} differs from the server.");
            }
        }
        catch (Exception)
        {
            output.WriteLine($"Seed {seed} failed. Steps:");
            foreach (var line in log)
                output.WriteLine(line);
            throw;
        }
        finally
        {
            foreach (var device in devices)
                device.Dispose();
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(folder))
                Directory.Delete(folder, recursive: true);
        }
    }
}
