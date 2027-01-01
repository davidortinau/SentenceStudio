using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Native;
using SentenceStudio.Native.Device.Library;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Sync.Simulation.Tests;

/// <summary>
/// Cases the combined simulation run found (docs/nativeaot-phase2-plan.md), each on real device
/// databases against the API's sync endpoints: after them every device holds the server's rows.
/// </summary>
public sealed class DeviceRefusalTests(SyncSimulationTests.Server server) : IClassFixture<SyncSimulationTests.Server>
{
    /// <summary>
    /// A mark the server refuses (Known while another device already switched the learner to
    /// Practice-led) on a word the server holds no progress for: the device's own row goes.
    /// </summary>
    [SimulationFact]
    public async Task A_refused_known_mark_leaves_no_progress_row_the_server_does_not_have()
    {
        await WithLearnerAsync(1, async (owner, words, devices) =>
        {
            var device = devices[0];
            device.Online = false;
            await using (var db = server.Harness.NewContext())
                await db.UserProfiles.Where(p => p.Id == owner)
                    .ExecuteUpdateAsync(set => set.SetProperty(p => p.LearningMode, LearningMode.PracticeLed));

            var marked = await device.Progress.SetLearnerMarkAsync([words[0]], VocabularyLearnerAction.MarkKnown, owner);
            Assert.Null(marked.RefusalKey);
            device.Online = true;
            Assert.Equal(1, (await device.SyncAsync())!.Refused);

            Assert.Empty(await device.QueryAsync(
                "SELECT \"Id\" FROM \"VocabularyProgress\" WHERE \"VocabularyWordId\" = @word",
                r => r.GetString(0), ("@word", words[0])));
        });
    }

    /// <summary>
    /// A merge into a word another device deleted is refused: the device gets back the copy it
    /// removed and the copy's resource link, which no later pull would send.
    /// </summary>
    [SimulationFact]
    public async Task A_merge_into_a_word_deleted_elsewhere_gives_the_copy_and_its_link_back()
    {
        await WithLearnerAsync(2, async (owner, _, devices) =>
        {
            var (deleter, merger) = (devices[0], devices[1]);
            var resources = await merger.QueryAsync("SELECT \"Id\" FROM \"LearningResource\" ORDER BY \"Id\"", r => r.GetString(0));
            // The same word made on two devices: a duplicate both hold.
            var keeper = await CreateAsync(merger, owner, "중복", resources[0]);
            await merger.SyncAsync();
            var copy = await CreateAsync(deleter, owner, "중복", resources[1]);
            await deleter.SyncAsync();
            await merger.SyncAsync();
            merger.Online = false;
            await deleter.Library().DeleteOwnedVocabularyAsync(owner, keeper, default);
            await deleter.SyncAsync();

            var merged = await merger.Library().MergeOwnedVocabularyDuplicatesAsync(owner, keeper, [copy], default);
            Assert.True(merged.Changed);
            merger.Online = true;
            await merger.SyncAsync();

            Assert.Single(await merger.QueryAsync(
                "SELECT \"Id\" FROM \"ResourceVocabularyMapping\" WHERE \"VocabularyWordId\" = @word AND \"ResourceId\" = @resource",
                r => r.GetString(0), ("@word", copy), ("@resource", resources[1])));
        });
    }

    /// <summary>
    /// An AI merge made and undone offline, while another device deleted one of its copies: the server
    /// refuses both, so it never has the copies the undo brought back. They go with their links, and an
    /// answer given on one counts for the word it was a copy of, also once that is deleted.
    /// </summary>
    [SimulationFact]
    public async Task An_undone_merge_the_server_refused_leaves_nothing_of_the_copies_it_brought_back_but_their_answers()
    {
        await WithLearnerAsync(2, async (owner, _, devices) =>
        {
            var (deleter, merger) = (devices[0], devices[1]);
            var resources = await merger.QueryAsync("SELECT \"Id\" FROM \"LearningResource\" ORDER BY \"Id\"", r => r.GetString(0));
            var first = await CreateAsync(merger, owner, "중복", resources[0]);
            await merger.SyncAsync();
            var second = await CreateAsync(deleter, owner, "중복", resources[1]);
            await deleter.SyncAsync();
            await merger.SyncAsync();
            merger.Online = false;
            await deleter.Library().DeleteOwnedVocabularyAsync(owner, second, default);
            await deleter.SyncAsync();

            var copy = string.Empty;
            await merger.WriteAsync(async (connection, transaction) =>
            {
                var (merged, decision) = await DeviceDuplicateDecisions.MergeAndRecordAsync(connection, transaction,
                    NullLogger.Instance, owner, first, [second], "중복", "word", null, VocabularyDuplicateDecider.Ai, null, default);
                Assert.True(merged.Changed);
                Assert.True(await DeviceDuplicateDecisions.UndoAsync(connection, transaction, NullLogger.Instance, owner,
                    decision, default));
                copy = SyncIds.RestoredDuplicateCopy(decision, second);
            });
            await merger.Progress.RecordAttemptAsync(new VocabularyAttempt
            {
                VocabularyWordId = copy, UserId = owner, Activity = "VocabularyQuiz", InputMode = InputMode.Text.ToString(),
                WasCorrect = true, DifficultyWeight = 1f, ContextType = "Isolated", UserInput = "word", ExpectedAnswer = "word",
                ResponseTimeMs = 1500,
            });
            merger.Online = true;
            Assert.Equal(2, (await merger.SyncAsync())!.Refused);

            Assert.Equal([first], await merger.QueryAsync(
                "SELECT \"Id\" FROM \"VocabularyWord\" WHERE \"TargetLanguageTerm\" = '중복'", r => r.GetString(0)));
            Assert.Empty(await merger.QueryAsync(
                "SELECT \"Id\" FROM \"ResourceVocabularyMapping\" WHERE \"VocabularyWordId\" NOT IN (SELECT \"Id\" FROM \"VocabularyWord\")",
                r => r.GetString(0)));
            await using var db = server.Harness.NewContext();
            Assert.Equal(1, await db.VocabularyLearningContexts.IgnoreQueryFilters().CountAsync(answer => answer.VocabularyProgress.VocabularyWordId == second));
        });
    }

    /// <summary>
    /// An answer made offline to a word another device then merged away: the server counts it for
    /// the word kept, and the progress and stage change this device calculated for the copy go.
    /// </summary>
    [SimulationFact]
    public async Task An_answer_to_a_word_merged_away_meanwhile_leaves_no_progress_of_its_own()
    {
        await WithLearnerAsync(2, async (owner, _, devices) =>
        {
            var (answerer, merger) = (devices[0], devices[1]);
            var resources = await merger.QueryAsync("SELECT \"Id\" FROM \"LearningResource\" ORDER BY \"Id\"", r => r.GetString(0));
            // The same word made on two devices: a duplicate both hold.
            var keeper = await CreateAsync(merger, owner, "중복", resources[0]);
            await merger.SyncAsync();
            var copy = await CreateAsync(answerer, owner, "중복", resources[1]);
            await answerer.SyncAsync();
            await merger.SyncAsync();

            answerer.Online = false;
            await answerer.Progress.RecordAttemptAsync(new VocabularyAttempt
            {
                VocabularyWordId = copy, UserId = owner, Activity = "VocabularyQuiz", InputMode = InputMode.Text.ToString(),
                WasCorrect = true, DifficultyWeight = 1f, ContextType = "Isolated", UserInput = copy, ExpectedAnswer = copy,
                ResponseTimeMs = 1500,
            });
            Assert.True((await merger.Library().MergeOwnedVocabularyDuplicatesAsync(owner, keeper, [copy], default)).Changed);
            await merger.SyncAsync();
            answerer.Online = true;
            await answerer.SyncAsync();

            Assert.Empty(await answerer.QueryAsync(
                "SELECT \"Id\" FROM \"VocabularyProgress\" WHERE \"VocabularyWordId\" = @word",
                r => r.GetString(0), ("@word", copy)));
            Assert.Empty(await answerer.QueryAsync(
                "SELECT \"Id\" FROM \"VocabularyStageChange\" WHERE \"VocabularyWordId\" = @word",
                r => r.GetString(0), ("@word", copy)));
        });
    }

    private static async Task<string> CreateAsync(SimulatedDevice device, string owner, string term, string resource)
    {
        var made = await device.Library().CreateOwnedVocabularyAsync(owner,
            new NativeVocabularyEditDraft(string.Empty, default, term, "word", null, "Korean", null, null, null,
                LexicalUnitType.Word, [resource]), default);
        return made.WordId ?? throw new InvalidOperationException($"Creating {term} was {made.Status}.");
    }

    /// <summary>
    /// A learner with <paramref name="count"/> synced devices; after the case every device syncs
    /// until nothing moves and holds exactly the server's rows, with nothing queued or provisional.
    /// </summary>
    private async Task WithLearnerAsync(int count, Func<string, List<string>, List<SimulatedDevice>, Task> act)
    {
        var owner = Guid.NewGuid().ToString();
        var folder = Path.Combine(Path.GetTempPath(), "ss-sync-simulation-refusal", Guid.NewGuid().ToString("N"));
        var words = await server.SeedLearnerAsync(owner, 3);
        var devices = Enumerable.Range(1, count).Select(i => server.Device($"device{i}", owner, folder)).ToList();
        try
        {
            foreach (var device in devices)
                await device.SyncAsync();
            await act(owner, words, devices);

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
            using var reference = server.Device("reference", owner, folder);
            await reference.SyncAsync();
            var expected = await reference.SnapshotAsync();
            foreach (var device in devices)
            {
                var actual = await device.SnapshotAsync();
                foreach (var (table, rows) in expected)
                    Assert.True(rows.SequenceEqual(actual[table]),
                        $"{device.Name} {table} differs from the server.\nServer: {string.Join("\n  ", rows.Except(actual[table]))}"
                        + $"\nDevice: {string.Join("\n  ", actual[table].Except(rows))}");
                Assert.Equal(0, await device.PendingAsync());
                Assert.Empty(await device.QueryAsync("SELECT \"Id\" FROM \"_sync_provisional\"", r => r.GetString(0)));
            }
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
