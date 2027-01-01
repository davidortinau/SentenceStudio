using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.DeviceData;
using SentenceStudio.Services.Plans;
using SentenceStudio.Native;
using SentenceStudio.Native.Device.Library;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;
using Xunit.Abstractions;

namespace SentenceStudio.Sync.Simulation.Tests;

/// <summary>
/// Batch B's simulation steps (docs/nativeaot-phase2-plan.md): word edits, creates, deletes, merges,
/// copies kept apart and duplicate decisions undone on a device's <see cref="DeviceResourceStore"/>, and end check 5, "a deleted word is hidden on the
/// server and every device, and its answers are all still there". <c>SyncSimulationTests.cs</c> calls
/// <see cref="LibrarySteps.StepAsync"/> and <see cref="LibrarySteps.CheckAsync"/>; the library run
/// below also runs them on their own.
/// </summary>
internal static class LibrarySteps
{
    private static readonly ConditionalWeakTable<SimulatedDevice, StoreHolder> Stores = [];

    private sealed class StoreHolder(DeviceDatabases databases, DeviceResourceStore store)
    {
        public DeviceDatabases Databases { get; } = databases;
        public DeviceResourceStore Store { get; } = store;
    }

    /// <summary>The device's library store; a restart gives the device new databases, so a new store.</summary>
    public static DeviceResourceStore Library(this SimulatedDevice device)
    {
        if (Stores.TryGetValue(device, out var holder) && ReferenceEquals(holder.Databases, device.Databases))
            return holder.Store;
        var store = new DeviceResourceStore(device.Databases, new Learner(device.Owner),
            NullLogger<DeviceResourceStore>.Instance);
        Stores.Remove(device);
        Stores.Add(device, new StoreHolder(device.Databases, store));
        return store;
    }

    /// <summary>What the learner's library actions should leave behind, kept by the test.</summary>
    public sealed class Model
    {
        /// <summary>Words a device deleted or merged away (the server may refuse a delete after a later edit).</summary>
        public HashSet<string> Removed { get; } = new(StringComparer.Ordinal);
        public HashSet<string> Deleted { get; } = new(StringComparer.Ordinal);
        public int Answers { get; set; }
        public List<string> Words { get; } = [];
        public int Created { get; set; }
    }

    /// <summary>One library action on <paramref name="device"/>; returns what it did, for the step log.</summary>
    /// <param name="leave">Words other steps of the run depend on; these steps never edit, answer, delete or merge them.</param>
    public static async Task<string> StepAsync(SimulatedDevice device, Model model, Random random,
        IReadOnlySet<string>? leave = null)
    {
        var store = device.Library();
        var owner = device.Owner;
        var known = (await device.QueryAsync(
                "SELECT \"Id\", \"TargetLanguageTerm\" FROM \"VocabularyWord\" ORDER BY \"TargetLanguageTerm\", \"NativeLanguageTerm\", \"Id\"",
                r => (Id: r.GetString(0), Term: r.IsDBNull(1) ? "" : r.GetString(1))))
            .Where(word => leave?.Contains(word.Id) != true && !word.Term.StartsWith("새단어-", StringComparison.Ordinal))
            .Select(word => word.Id).ToList();
        if (known.Count < 3 && random.Next(10) is not (3 or 4))
            return "library action skipped (too few words of its own on the device)";
        switch (known.Count < 3 ? 3 : random.Next(13))
        {
            case 12:
            {
                // A text comes in, or changes: the server links the learner's words in it, and every device takes the links.
                var resources = await device.QueryAsync(
                    "SELECT \"Id\" FROM \"LearningResource\" WHERE \"IsSmartResource\" = 0 ORDER BY \"Id\"", r => r.GetString(0));
                if (resources.Count == 0)
                    return "text skipped (no resource)";
                var id = resources[random.Next(resources.Count)];
                var text = $"단어{random.Next(3)}-{random.Next(4)}도 좋아요. 공유{random.Next(5)}에서 공유{random.Next(5)}까지.";
                var original = (await store.GetAsync(owner, id, default))!.OriginalContent!;
                var saved = await store.SaveContentAsync(owner, id, original, new ResourceContentUpdate(
                    original.Metadata.Title ?? "Resource", original.Metadata.Description, original.Metadata.Tags, original.MediaType,
                    original.Language, original.MediaUrl, text, original.Translation, original.SourceKind), default);
                return $"writes a text in {id[..8]}: {saved}";
            }
            case 11:
            {
                // The learner says where a resource is from, or takes it back.
                var resources = await device.QueryAsync(
                    "SELECT \"Id\" FROM \"LearningResource\" WHERE \"IsSmartResource\" = 0 ORDER BY \"Id\"", r => r.GetString(0));
                if (resources.Count == 0)
                    return "source skipped (no resource)";
                var id = resources[random.Next(resources.Count)];
                var source = random.Next(4) == 0 ? null : WordSources.All[random.Next(WordSources.All.Count)];
                var original = (await store.GetAsync(owner, id, default))!.OriginalContent!;
                var saved = await store.SaveContentAsync(owner, id, original, new ResourceContentUpdate(
                    original.Metadata.Title ?? "Resource", original.Metadata.Description, original.Metadata.Tags, original.MediaType,
                    original.Language, original.MediaUrl, original.Transcript, original.Translation, source), default);
                return $"says {id[..8]} is from {source ?? "nowhere"}: {saved}";
            }
            case 10:
            {
                // A word taken out of one of its resources: out of its last it goes into My Words, which keeps it.
                var id = known[random.Next(known.Count)];
                var held = await device.QueryAsync(
                    """
                    SELECT m."ResourceId" FROM "ResourceVocabularyMapping" m JOIN "LearningResource" r ON r."Id" = m."ResourceId"
                    WHERE m."VocabularyWordId" = @w AND r."IsSmartResource" = 0 ORDER BY m."ResourceId"
                    """, r => r.GetString(0), ("@w", id));
                if (held.Count == 0)
                    return $"unlink {id[..8]} skipped (in no resource here)";
                var from = held[random.Next(held.Count)];
                return $"takes {id[..8]} out of {from[..8]}: {await store.RemoveVocabularyAsync(owner, from, id, default)}";
            }
            case < 3:
            {
                // Any word the device holds, deleted or merged away on another device or not: a later edit
                // makes the server refuse that delete and give the deleting device the word and its links back.
                var id = known[random.Next(known.Count)];
                var detail = await store.GetOwnedVocabularyAsync(owner, id, default);
                if (detail is null)
                    return $"edit {id[..8]} skipped (not the device's)";
                var term = $"edit-{random.Next(100000)}";
                var saved = await store.SaveOwnedVocabularyAsync(owner, detail.Draft with { NativeTerm = term }, default);
                return $"edits {id[..8]} to {term}: {saved}";
            }
            case < 5:
            {
                var resources = await device.QueryAsync("SELECT \"Id\" FROM \"LearningResource\" ORDER BY \"Id\"", r => r.GetString(0));
                if (resources.Count == 0)
                    return "create skipped (no resource)";
                // Most new words use a term from a small shared pool, so devices that create offline make duplicates;
                // some with another meaning, so the duplicate screen has groups for the AI to review.
                var target = random.Next(3) == 0 ? $"새{++model.Created}-{random.Next(100000)}-{device.Name[^1]}" : $"공유{random.Next(5)}";
                var meaning = random.Next(3) == 0 ? "another sense" : "new word";
                var made = await store.CreateOwnedVocabularyAsync(owner,
                    new NativeVocabularyEditDraft(string.Empty, default, target, meaning, null, "Korean", null, null, null,
                        LexicalUnitType.Word, random.Next(3) == 0 ? [] : [resources[random.Next(resources.Count)]]), default);
                if (made.WordId is not null)
                    model.Words.Add(made.WordId);
                return $"creates {target} ({made.WordId?[..8]}): {made.Status}";
            }
            case < 8:
            {
                // Any word the device holds: one another device merged away meanwhile counts for the word kept,
                // and one deleted elsewhere keeps the answer with its hidden word.
                var id = known[random.Next(known.Count)];
                await device.Progress.RecordAttemptAsync(new VocabularyAttempt
                {
                    VocabularyWordId = id, UserId = owner, Activity = "VocabularyQuiz", InputMode = InputMode.Text.ToString(),
                    WasCorrect = true, DifficultyWeight = 1f, ContextType = "Isolated", UserInput = id, ExpectedAnswer = id,
                    ResponseTimeMs = 1500,
                });
                model.Answers++;
                return $"answers {id[..8]}";
            }
            case 8:
            {
                var id = known[random.Next(known.Count)];
                var status = await store.DeleteOwnedVocabularyAsync(owner, id, default);
                if (status is NativeVocabularyDeleteStatus.Deleted or NativeVocabularyDeleteStatus.DeletedSyncUnconfirmed)
                    model.Deleted.Add(id);
                return $"deletes {id[..8]}: {status}";
            }
            default:
            {
                // What the Library's duplicate screen does: scan, then merge a group into its recommended
                // word, keep a group's copies apart, or undo a standing decision (one made on any device).
                var scan = await store.FindOwnedVocabularyDuplicatesAsync(owner, null, 0, 20, default);
                if (scan.Groups.Count == 0 || random.Next(4) == 0)
                {
                    var decisions = await store.GetOwnedVocabularyDuplicateDecisionsAsync(owner, null, default);
                    if (decisions.Count == 0)
                        return "duplicates skipped (no duplicates or decisions here)";
                    var decision = decisions[random.Next(decisions.Count)];
                    var undone = await store.UndoOwnedVocabularyDuplicateDecisionAsync(owner, decision.Id, default);
                    return $"undoes {decision.Kind} {decision.DisplayTerm}: {(undone.Changed ? "undone" : undone.RefusalKey ?? "not undone")}";
                }
                var group = scan.Groups[random.Next(scan.Groups.Count)];
                var choice = random.Next(3);
                if (choice == 2)
                {
                    // A stand-in for the AI's sure call that the group is one word: merged with its
                    // decision, as Resolve with AI applies it, so a later step can undo it.
                    var shared = new SentenceStudio.Native.Device.Stores.DeviceLearningResourceStore(device.Databases,
                        new Learner(owner), NullLogger<SentenceStudio.Native.Device.Stores.DeviceLearningResourceStore>.Instance);
                    var asked = (await shared.GetDuplicateGroupsForAiAsync(default, owner))
                        .Where(seen => seen.GroupId == group.NormalizedTerm).ToList();
                    if (asked.Count == 0)
                        return $"AI merge of {group.DisplayTerm} skipped (nothing to review)";
                    var call = new VocabularyDuplicateAiCall(group.NormalizedTerm, VocabularyDuplicateAiVerdict.SameWord,
                        [new VocabularyDuplicateAiSet(asked[0].Copies.Select(copy => copy.Id).ToArray(),
                            asked[0].Copies[0].Meaning, null)], 0.99, "one word", null);
                    var applied = await shared.ApplyDuplicateResolutionAsync(asked,
                        [new VocabularyDuplicateAiResult(call, AiTier.Fast)], default, owner);
                    return $"AI merges {group.DisplayTerm}: {applied.Applied.Count} applied, {applied.Refused.Count} refused";
                }
                if (choice == 1)
                {
                    var kept = await store.KeepOwnedVocabularyDuplicatesApartAsync(owner,
                        group.Words.Select(w => w.Id).ToArray(), default);
                    return $"keeps {group.DisplayTerm} apart ({group.Words.Count} copies): {(kept.Changed ? "kept" : kept.RefusalKey)}";
                }
                var keeper = group.RecommendedKeeperId;
                var copies = group.Words.Select(w => w.Id).Where(id => id != keeper).ToList();
                var merged = await store.MergeOwnedVocabularyDuplicatesAsync(owner, keeper, copies, default);
                if (merged.Changed)
                    foreach (var copy in copies)
                        model.Removed.Add(copy);
                return $"merges {group.DisplayTerm} ({copies.Count} into {keeper[..8]}): removed {merged.Removed}";
            }
        }
    }

    /// <summary>
    /// End check 5, after every device settled: a word that was deleted is, on the server, hidden but still
    /// there with its answers, and on no device; no word is hidden that nobody deleted; every answer made
    /// is still on the server.
    /// </summary>
    public static async Task CheckAsync(SyncSimulationTests.Server server, string owner, Model model,
        IReadOnlyList<SimulatedDevice> devices, IReadOnlySet<string>? leave = null)
    {
        var others = (leave ?? new HashSet<string>()).ToList();
        await using var db = server.Harness.NewContext();
        var hidden = await db.Database.SqlQuery<string>(
            $"SELECT \"RowId\" AS \"Value\" FROM \"SyncHiddenRow\" WHERE \"OwnerId\" = {owner} AND \"TableName\" = 'VocabularyWord'")
            .ToListAsync();
        Assert.All(hidden, id => Assert.Contains(id, model.Deleted));
        foreach (var id in hidden)
        {
            Assert.True(await db.VocabularyWords.AsNoTracking().IgnoreQueryFilters().AnyAsync(w => w.Id == id),
                $"hidden word {id} was erased from the server");
            foreach (var device in devices.Where(d => d.Owner == owner))
                Assert.Empty(await device.QueryAsync("SELECT \"Id\" FROM \"VocabularyWord\" WHERE \"Id\" = @id",
                    r => r.GetString(0), ("@id", id)));
        }
        // Every word left is in a resource of the learner's own making or in the one My Words list.
        Assert.Empty(await db.VocabularyWords.AsNoTracking().Where(word => word.UserProfileId == owner
                && !db.ResourceVocabularyMappings.Any(link => link.VocabularyWordId == word.Id && !link.Resource.IsSmartResource))
            .Select(word => word.Id).ToListAsync());
        Assert.True(await db.LearningResources.CountAsync(resource => resource.UserProfileId == owner
            && resource.Tags == MyWords.Tag) <= 1);
        // A hidden word's progress is out of every read but still holds its answers.
        var answers = await db.VocabularyLearningContexts.AsNoTracking()
            .Join(db.VocabularyProgresses.AsNoTracking().IgnoreQueryFilters()
                    .Where(p => p.UserId == owner && !others.Contains(p.VocabularyWordId)),
                c => c.VocabularyProgressId, p => p.Id, (c, p) => p.Id).CountAsync();
        Assert.Equal(model.Answers, answers);
    }

    private sealed class Learner(string owner) : IUserScopeProvider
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
/// The library run: learner 1 on three devices and learner 2 on one, with only library actions, answers and
/// the sync steps, against the same in-process server as the main simulation.
/// </summary>
public sealed class LibrarySimulationTests(SyncSimulationTests.Server server, ITestOutputHelper output)
    : IClassFixture<SyncSimulationTests.Server>
{
    public static TheoryData<int> Seeds()
    {
        var data = new TheoryData<int>();
        if (int.TryParse(Environment.GetEnvironmentVariable("SYNC_SIMULATION_SEED"), out var one))
        {
            data.Add(one);
            return data;
        }
        for (var seed = 1; seed <= 8; seed++)
            data.Add(seed);
        return data;
    }

    [SimulationTheory]
    [MemberData(nameof(Seeds))]
    public async Task Edits_deletes_and_merges_settle_and_deleted_words_stay_hidden(int seed)
    {
        var random = new Random(seed);
        var folder = Path.Combine(Path.GetTempPath(), "ss-sync-simulation", $"lib-{seed}-{Guid.NewGuid():N}");
        var learner1 = Guid.NewGuid().ToString();
        var learner2 = Guid.NewGuid().ToString();
        await server.SeedLearnerAsync(learner1, 60);
        await server.SeedLearnerAsync(learner2, 60);
        var devices = new List<SimulatedDevice>();
        var log = new List<string>();
        try
        {
            for (var i = 1; i <= 3; i++)
                devices.Add(server.Device($"learner1-device{i}", learner1, folder));
            var other = server.Device("learner2-device", learner2, folder);
            devices.Add(other);
            var models = new Dictionary<string, LibrarySteps.Model> { [learner1] = new(), [learner2] = new() };
            foreach (var device in devices)
                await device.SyncAsync();

            for (var step = 0; step < 150; step++)
            {
                var device = random.Next(10) == 0 ? other : devices[random.Next(3)];
                string what;
                switch (random.Next(10))
                {
                    case 0:
                        device.Online = !device.Online;
                        what = device.Online ? "comes online" : "goes offline";
                        break;
                    case 1 or 2:
                        var result = await device.SyncAsync();
                        what = result is null ? "sync (offline)" : $"sync: pushed {result.Pushed}, refused {result.Refused}, pulled {result.Pulled}";
                        break;
                    case 3:
                        device.Restart();
                        what = "restarts";
                        break;
                    case 4:
                        await device.SyncAsync(loseTheAnswer: true);
                        what = "sync with the push's answer lost";
                        break;
                    default:
                        what = await LibrarySteps.StepAsync(device, models[device.Owner], random);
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
                Assert.True(round < 10, "Sync did not settle in 10 rounds.");
            }

            foreach (var owner in new[] { learner1, learner2 })
            {
                using var reference = server.Device("reference-" + owner[..4], owner, folder);
                await reference.SyncAsync();
                var expectedRows = await reference.SnapshotAsync();
                foreach (var device in devices.Where(d => d.Owner == owner))
                {
                    var actual = await device.SnapshotAsync();
                    foreach (var (table, rows) in expectedRows)
                        Assert.True(rows.SequenceEqual(actual[table]),
                            $"{device.Name} {table} differs from the server.\nOnly on the server: "
                            + string.Join(" / ", rows.Except(actual[table]).Take(3))
                            + "\nOnly on the device: " + string.Join(" / ", actual[table].Except(rows).Take(3)));
                }
                await LibrarySteps.CheckAsync(server, owner, models[owner], devices);
            }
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
