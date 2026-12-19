using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Abstractions;
using SentenceStudio.DeviceData;
using SentenceStudio.Native;
using SentenceStudio.Native.Device.ActivityTables;
using SentenceStudio.Native.Device.History;
using SentenceStudio.Services;
using SentenceStudio.Services.Plans;
using SentenceStudio.Shared.Models;
using Xunit.Abstractions;

namespace SentenceStudio.Sync.Simulation.Tests;

/// <summary>
/// The activity tables of phase 2 batch D in the simulation (docs/nativeaot-phase2-plan.md): the
/// diary's per-day entry edited on several devices (the later edit wins) and Minimal Pairs made,
/// answered, deleted and made again. <see cref="SyncSimulationTests"/> takes these steps in its main
/// run; <see cref="ActivityTableSimulationTests"/> also runs them on their own, over two devices.
/// </summary>
internal sealed class ActivityTableSteps(string owner, IReadOnlyList<string> words)
{
    internal static readonly DateTime Day = new(2026, 12, 19, 9, 30, 0, DateTimeKind.Utc);
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<SimulatedDevice, Held> DeviceStores = new();

    private sealed record Held(DeviceDatabases Databases, Stores Stores);

    // What the learner did: the latest diary text per language, each pair made, its answers and
    // whether it is deleted now.
    private readonly Dictionary<string, (string Content, DateTime At)> _diary = [];
    private readonly Dictionary<string, (string A, string B, bool Deleted)> _pairs = [];
    private readonly List<string> _answers = [];

    private static Stores StoresOf(SimulatedDevice device)
    {
        if (DeviceStores.TryGetValue(device, out var held) && ReferenceEquals(held.Databases, device.Databases))
            return held.Stores;
        var stores = new Stores(device);
        DeviceStores.AddOrUpdate(device, new Held(device.Databases, stores));
        return stores;
    }

    /// <summary>One diary or Minimal Pairs action on <paramref name="device"/>; returns what the log says.</summary>
    public async Task<string> StepAsync(SimulatedDevice device, Random random, int step)
    {
        var store = StoresOf(device);
        switch (random.Next(66))
        {
            case < 21:
            {
                var language = random.Next(2) == 0 ? "Korean" : "Japanese";
                var content = $"{device.Name} step {step} " + string.Join(' ', Enumerable.Range(0, random.Next(1, 8)).Select(_ => "word"));
                var saved = await store.Diary.UpsertAsync(owner, new DiaryEntry
                {
                    EntryDate = Day, Language = language, PromptText = "p", Content = content, WordGoal = 50,
                }, default);
                _diary[language] = (content, saved.UpdatedAt);
                return $"diary {language}: {content}";
            }
            case < 36:
            {
                var a = words[random.Next(words.Count)];
                var b = words[random.Next(words.Count)];
                var made = await store.Pairs.CreatePairAsync(owner, a, b, null, default);
                // A pair the device did not hold is made: new, or made again after a delete.
                if (made is not null)
                    _pairs[made.Id] = (made.VocabularyWordAId, made.VocabularyWordBId, false);
                return made is null ? $"pair {a[..4]}/{b[..4]} refused" : $"pair {made.Id[..8]} made";
            }
            case < 56:
            {
                var live = _pairs.Where(p => !p.Value.Deleted).Select(p => p.Key).ToList();
                if (live.Count == 0)
                    return "no pair to answer";
                var id = live[random.Next(live.Count)];
                var session = await store.Pairs.StartSessionAsync(owner, "Focus", 5, default);
                var attempt = await store.Pairs.RecordAttemptAsync(owner, session.Id, id,
                    _pairs[id].A, _pairs[id].A, true, default);
                await store.Pairs.EndSessionAsync(owner, session.Id, default);
                // The device may not have the pair row (deleted on this device after sync); then nothing is recorded.
                if (attempt is not null)
                    _answers.Add(attempt.Id);
                return attempt is null ? $"answer on {id[..8]} refused" : $"answer {attempt.Id[..8]} on {id[..8]}";
            }
            default:
            {
                var live = _pairs.Where(p => !p.Value.Deleted).Select(p => p.Key).ToList();
                if (live.Count == 0)
                    return "no pair to delete";
                var id = live[random.Next(live.Count)];
                var deleted = await store.Pairs.DeletePairAsync(owner, id, default);
                if (deleted)
                    _pairs[id] = _pairs[id] with { Deleted = true };
                return deleted ? $"pair {id[..8]} deleted" : $"pair {id[..8]} not on this device";
            }
        }
    }

    /// <summary>
    /// After every device settled: one diary row per day and language under the shared ID with the
    /// latest edit; every pair made is on the server once, hidden when it was last deleted; every
    /// answer is kept, deleted pairs or not.
    /// </summary>
    public async Task CheckAsync(SyncSimulationTests.Server server)
    {
        await using var db = server.Harness.NewContext();
        var rows = await db.Database.SqlQueryRaw<DiaryRow>(
            "SELECT \"Id\", \"Language\", \"Content\" FROM \"DiaryEntry\" WHERE \"UserProfileId\" = {0}", owner).ToListAsync();
        Assert.Equal(_diary.Keys.Order(), rows.Select(r => r.Language).Order());
        foreach (var row in rows)
        {
            Assert.Equal(SyncIds.DiaryEntry(owner, Day.Date, row.Language), row.Id);
            Assert.Equal(_diary[row.Language].Content, row.Content);
        }

        var serverPairs = await db.Database.SqlQueryRaw<IdRow>(
            "SELECT \"Id\" FROM \"MinimalPair\" WHERE \"UserId\" = {0}", owner).ToListAsync();
        Assert.Equal(_pairs.Keys.Order(), serverPairs.Select(p => p.Id).Order());
        var hidden = await db.Database.SqlQueryRaw<IdRow>(
            "SELECT \"RowId\" AS \"Id\" FROM \"SyncHiddenRow\" WHERE \"TableName\" = 'MinimalPair' AND \"OwnerId\" = {0}", owner).ToListAsync();
        Assert.Equal(_pairs.Where(p => p.Value.Deleted).Select(p => p.Key).Order(), hidden.Select(h => h.Id).Order());
        var attempts = await db.Database.SqlQueryRaw<IdRow>(
            "SELECT \"Id\" FROM \"MinimalPairAttempt\" WHERE \"UserId\" = {0}", owner).ToListAsync();
        Assert.Equal(_answers.Order(), attempts.Select(a => a.Id).Order());
    }

    private sealed record DiaryRow(string Id, string Language, string Content);

    private sealed record IdRow(string Id);

    /// <summary>The batch's stores on a device's databases, for the device's signed-in learner.</summary>
    private sealed class Stores
    {
        public Stores(SimulatedDevice device)
        {
            var scope = new SignedIn(device.Owner);
            var preferences = new Preferences();
            // The binding to the preference store is internal to the Native project, which this project
            // is not a friend of; the diary store only needs it to mark the owner's writes pending.
            var pending = new NativePendingWrites();
            typeof(NativePendingWrites).GetMethod("UsePersistentStore",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .Invoke(pending, [preferences]);
            Pairs = new DeviceMinimalPairStore(device.Databases, scope,
                new DeviceHistoryWriter(device.Databases, scope, NullLogger<DeviceHistoryWriter>.Instance),
                NullLogger<DeviceMinimalPairStore>.Instance);
            Diary = new DeviceDiaryStore(device.Databases, scope, pending, NullLogger<DeviceDiaryStore>.Instance);
        }

        public DeviceMinimalPairStore Pairs { get; }
        public DeviceDiaryStore Diary { get; }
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

    private sealed class Preferences : IPreferencesService
    {
        private readonly Dictionary<string, object?> _values = [];

        public T Get<T>(string key, T defaultValue) =>
            _values.TryGetValue(key, out var value) && value is T typed ? typed : defaultValue;

        public void Set<T>(string key, T value) => _values[key] = value;

        public void Remove(string key) => _values.Remove(key);

        public void Clear() => _values.Clear();
    }
}

/// <summary>The batch D steps on their own, over two devices of one learner.</summary>
public sealed class ActivityTableSimulationTests(SyncSimulationTests.Server server, ITestOutputHelper output)
    : IClassFixture<SyncSimulationTests.Server>
{
    private const int Steps = 120;

    public static TheoryData<int> Seeds()
    {
        var data = new TheoryData<int>();
        if (int.TryParse(Environment.GetEnvironmentVariable("SYNC_SIMULATION_SEED"), out var one))
        {
            data.Add(one);
            return data;
        }
        for (var seed = 1; seed <= 10; seed++)
            data.Add(seed);
        return data;
    }

    [SimulationTheory]
    [MemberData(nameof(Seeds))]
    public async Task Diary_edits_and_minimal_pairs_converge_and_keep_their_history(int seed)
    {
        var random = new Random(seed);
        var owner = Guid.NewGuid().ToString();
        var folder = Path.Combine(Path.GetTempPath(), "ss-sync-simulation-activity", $"{seed}-{Guid.NewGuid():N}");
        var log = new List<string>();
        var words = await server.SeedLearnerAsync(owner, 30);
        var steps = new ActivityTableSteps(owner, words);
        var devices = new[]
        {
            server.Device("activity-device1", owner, folder),
            server.Device("activity-device2", owner, folder),
        };
        try
        {
            foreach (var device in devices)
                await device.SyncAsync();
            for (var step = 0; step < Steps; step++)
            {
                var device = devices[random.Next(2)];
                string what;
                switch (random.Next(100))
                {
                    case < 10:
                        device.Online = !device.Online;
                        what = device.Online ? "comes online" : "goes offline";
                        break;
                    case < 30:
                        what = $"sync {(await device.SyncAsync() is { } r ? $"pushed {r.Pushed} pulled {r.Pulled}" : "(offline)")}";
                        break;
                    case < 34:
                        device.Restart();
                        what = "restarts";
                        break;
                    default:
                        what = await steps.StepAsync(device, random, step);
                        break;
                }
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
                if (round == 10)
                    throw new InvalidOperationException("Sync did not settle in 10 rounds.");
            }

            await steps.CheckAsync(server);
            foreach (var device in devices)
                Assert.Equal(0, await device.PendingAsync());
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
