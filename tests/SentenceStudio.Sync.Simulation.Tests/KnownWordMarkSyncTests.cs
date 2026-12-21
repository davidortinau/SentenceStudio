using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Api.Sync.V2;
using SentenceStudio.Contracts.Sync;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Sync.Simulation.Tests;

/// <summary>
/// The learner's marks on a word (Mark Known, Practice again) against answers and marks made
/// elsewhere, through sync v2: the outcomes CoreSync's progress merge kept
/// (VocabularyProgressConcurrentMerge and its tests, removed with CoreSync). A miss cannot undo a
/// mark; a stale Known copy cannot undo Practice again; an answer made before a Practice again
/// elsewhere counts but moves neither the reopened score nor the practice after it; between two
/// marks the later one stands, whichever arrives last, from a device or from the web, also when a
/// mark names several words and only some were marked again later.
/// </summary>
public sealed class KnownWordMarkSyncTests(SyncSimulationTests.Server server) : IClassFixture<SyncSimulationTests.Server>
{
    [SimulationFact]
    public async Task A_miss_on_another_device_cannot_undo_a_mark_made_elsewhere()
    {
        var (owner, word, folder) = await SeedAsync();
        using var phone = server.Device("phone", owner, folder);
        using var tablet = server.Device("tablet", owner, folder);
        try
        {
            await phone.SyncAsync();
            await AnswerAsync(phone, owner, word, correct: true);
            await phone.SyncAsync();
            await tablet.SyncAsync();

            // The tablet answers wrongly offline, before and after the phone's mark.
            tablet.Online = false;
            await AnswerAsync(tablet, owner, word, correct: false);
            await Task.Delay(5);
            Assert.Null((await phone.Progress.SetLearnerMarkAsync([word], VocabularyLearnerAction.MarkKnown, owner)).RefusalKey);
            await phone.SyncAsync();
            await Task.Delay(5);
            await AnswerAsync(tablet, owner, word, correct: false);
            tablet.Online = true;
            await tablet.SyncAsync();
            await phone.SyncAsync();

            var stored = await ServerProgressAsync(owner, word);
            Assert.Equal(VerificationStatus.Confirmed, stored.VerificationState);
            Assert.True(VocabularyKnownRule.IsKnown(stored, LearningMode.LearnerLed));
            Assert.Equal(3, stored.TotalAttempts);
            Assert.Equal(1, stored.CorrectAttempts);
            foreach (var device in new[] { phone, tablet })
            {
                Assert.Equal(nameof(VerificationStatus.Confirmed), await DeviceStateAsync(device, word));
                Assert.Equal(0, await device.PendingAsync());
            }
        }
        finally
        {
            Cleanup(folder);
        }
    }

    [SimulationFact]
    public async Task Practice_again_on_one_device_is_not_undone_by_answers_on_a_stale_known_copy()
    {
        var (owner, word, folder) = await SeedAsync();
        using var phone = server.Device("phone", owner, folder);
        using var tablet = server.Device("tablet", owner, folder);
        try
        {
            await phone.SyncAsync();
            Assert.Null((await phone.Progress.SetLearnerMarkAsync([word], VocabularyLearnerAction.MarkKnown, owner)).RefusalKey);
            await phone.SyncAsync();
            await tablet.SyncAsync();
            Assert.Equal(nameof(VerificationStatus.Confirmed), await DeviceStateAsync(tablet, word));

            tablet.Online = false;
            Assert.Null((await phone.Progress.SetLearnerMarkAsync([word], VocabularyLearnerAction.PracticeAgain, owner)).RefusalKey);
            await phone.SyncAsync();
            await Task.Delay(5);
            // The tablet still holds the word Known and answers it correctly afterwards.
            await AnswerAsync(tablet, owner, word, correct: true);
            tablet.Online = true;
            await tablet.SyncAsync();
            await phone.SyncAsync();

            var stored = await ServerProgressAsync(owner, word);
            Assert.Equal(VerificationStatus.Reopened, stored.VerificationState);
            Assert.False(VocabularyKnownRule.IsKnown(stored, LearningMode.LearnerLed));
            Assert.True(stored.MasteryScore < VocabularyKnownRule.HighConfidenceMasteryFloor);
            Assert.Equal(1, stored.TotalAttempts);
            Assert.Equal(nameof(VerificationStatus.Reopened), await DeviceStateAsync(tablet, word));
            Assert.Equal(nameof(VerificationStatus.Reopened), await DeviceStateAsync(phone, word));
        }
        finally
        {
            Cleanup(folder);
        }
    }

    [SimulationFact]
    public async Task An_answer_made_before_a_practice_again_elsewhere_counts_but_does_not_raise_the_reopened_score()
    {
        var (owner, word, folder) = await SeedAsync();
        using var phone = server.Device("phone", owner, folder);
        using var tablet = server.Device("tablet", owner, folder);
        try
        {
            await phone.SyncAsync();
            Assert.Null((await phone.Progress.SetLearnerMarkAsync([word], VocabularyLearnerAction.MarkKnown, owner)).RefusalKey);
            await phone.SyncAsync();
            await tablet.SyncAsync();

            // The tablet answers offline; the phone reopens the word later and syncs first.
            tablet.Online = false;
            await AnswerAsync(tablet, owner, word, correct: true);
            await Task.Delay(5);
            Assert.Null((await phone.Progress.SetLearnerMarkAsync([word], VocabularyLearnerAction.PracticeAgain, owner)).RefusalKey);
            await phone.SyncAsync();
            tablet.Online = true;
            await tablet.SyncAsync();

            var stored = await ServerProgressAsync(owner, word);
            Assert.Equal(VerificationStatus.Reopened, stored.VerificationState);
            Assert.Equal(VocabularyKnownMarks.PracticeAgainMastery, stored.MasteryScore);
            Assert.Equal(0f, stored.CurrentStreak);
            Assert.Equal(0, stored.ProductionInStreak);
            Assert.Equal(1, stored.TotalAttempts);
            Assert.Equal(1, stored.CorrectAttempts);
            Assert.True(stored.NextReviewDate <= DateTime.UtcNow, "the reopened word stays due");
        }
        finally
        {
            Cleanup(folder);
        }
    }

    [SimulationFact]
    public async Task An_answer_made_before_a_practice_again_does_not_undo_the_practice_after_it()
    {
        var (owner, word, folder) = await SeedAsync();
        using var phone = server.Device("phone", owner, folder);
        using var tablet = server.Device("tablet", owner, folder);
        try
        {
            await phone.SyncAsync();
            Assert.Null((await phone.Progress.SetLearnerMarkAsync([word], VocabularyLearnerAction.MarkKnown, owner)).RefusalKey);
            await phone.SyncAsync();
            await tablet.SyncAsync();

            // The tablet misses the word offline; the phone then reopens it and practises it twice.
            tablet.Online = false;
            await AnswerAsync(tablet, owner, word, correct: false);
            await Task.Delay(5);
            Assert.Null((await phone.Progress.SetLearnerMarkAsync([word], VocabularyLearnerAction.PracticeAgain, owner)).RefusalKey);
            await Task.Delay(5);
            await AnswerAsync(phone, owner, word, correct: true);
            await AnswerAsync(phone, owner, word, correct: true);
            await phone.SyncAsync();
            var practised = await ServerProgressAsync(owner, word);
            Assert.True(practised.MasteryScore > VocabularyKnownMarks.PracticeAgainMastery);

            tablet.Online = true;
            await tablet.SyncAsync();

            var stored = await ServerProgressAsync(owner, word);
            Assert.Equal(practised.MasteryScore, stored.MasteryScore);
            Assert.Equal(practised.CurrentStreak, stored.CurrentStreak);
            Assert.Equal(practised.ReviewInterval, stored.ReviewInterval);
            Assert.Equal(practised.NextReviewDate, stored.NextReviewDate);
            Assert.Equal(practised.VerificationState, stored.VerificationState);
            Assert.Equal(3, stored.TotalAttempts);
            Assert.Equal(2, stored.CorrectAttempts);
        }
        finally
        {
            Cleanup(folder);
        }
    }

    [SimulationFact]
    public async Task A_mark_on_several_words_keeps_a_later_mark_on_some_and_sends_their_rows_back()
    {
        // The apps queue one word per mark; the contract takes several, so a client may send them.
        var owner = Guid.NewGuid().ToString();
        var words = await server.SeedLearnerAsync(owner, 3);
        var (first, second) = (words[0], words[1]);
        await WebMarkAsync(owner, first, VocabularyLearnerAction.MarkKnown);
        await WebMarkAsync(owner, second, VocabularyLearnerAction.MarkKnown);
        var reopenedAt = DateTime.UtcNow;
        await Task.Delay(5);
        await WebMarkAsync(owner, first, VocabularyLearnerAction.MarkKnown);

        var reopen = new SyncPushedChange(Guid.NewGuid().ToString(), SyncChangeKinds.VocabularyMark,
            JsonSerializer.SerializeToElement(new SyncVocabularyMark([first, second], SyncVocabularyMarks.PracticeAgain),
                new JsonSerializerOptions(JsonSerializerDefaults.Web)),
            reopenedAt);
        await using var db = server.Harness.NewContext();
        var response = await DeviceSyncEndpoints.PushAsync(db, owner, new SyncPushRequest(Guid.NewGuid().ToString(), [reopen]),
            NullLogger.Instance, CancellationToken.None);

        // Refused so the client takes the server's rows for both words; the second's reopening stays.
        var result = Assert.Single(response.Results);
        Assert.Equal(SyncPushStatus.Refused, result.Status);
        Assert.NotNull(result.Rows);
        Assert.Equal(2, result.Rows!.Count(row => row.Row is not null));
        Assert.Equal(VerificationStatus.Confirmed, (await ServerProgressAsync(owner, first)).VerificationState);
        Assert.Equal(VerificationStatus.Reopened, (await ServerProgressAsync(owner, second)).VerificationState);
    }

    [SimulationFact]
    public async Task An_older_offline_mark_arriving_last_does_not_undo_a_later_practice_again()
    {
        var (owner, word, folder) = await SeedAsync();
        using var phone = server.Device("phone", owner, folder);
        using var tablet = server.Device("tablet", owner, folder);
        try
        {
            await phone.SyncAsync();
            await tablet.SyncAsync();
            phone.Online = false;
            Assert.Null((await tablet.Progress.SetLearnerMarkAsync([word], VocabularyLearnerAction.MarkKnown, owner)).RefusalKey);
            await tablet.SyncAsync();
            await Task.Delay(5);
            Assert.Null((await phone.Progress.SetLearnerMarkAsync([word], VocabularyLearnerAction.MarkKnown, owner)).RefusalKey);
            await Task.Delay(5);
            Assert.Null((await tablet.Progress.SetLearnerMarkAsync([word], VocabularyLearnerAction.PracticeAgain, owner)).RefusalKey);
            await tablet.SyncAsync();

            phone.Online = true;
            await phone.SyncAsync();
            await phone.SyncAsync();
            await tablet.SyncAsync();

            var stored = await ServerProgressAsync(owner, word);
            Assert.Equal(VerificationStatus.Reopened, stored.VerificationState);
            Assert.False(VocabularyKnownRule.IsKnown(stored, LearningMode.LearnerLed));
            Assert.Equal(nameof(VerificationStatus.Reopened), await DeviceStateAsync(phone, word));
            Assert.Equal(nameof(VerificationStatus.Reopened), await DeviceStateAsync(tablet, word));
            Assert.Equal(0, await phone.PendingAsync());
        }
        finally
        {
            Cleanup(folder);
        }
    }

    [SimulationFact]
    public async Task An_older_offline_practice_again_arriving_last_does_not_undo_a_later_mark()
    {
        var (owner, word, folder) = await SeedAsync();
        using var phone = server.Device("phone", owner, folder);
        using var tablet = server.Device("tablet", owner, folder);
        try
        {
            await phone.SyncAsync();
            Assert.Null((await phone.Progress.SetLearnerMarkAsync([word], VocabularyLearnerAction.MarkKnown, owner)).RefusalKey);
            await phone.SyncAsync();
            await tablet.SyncAsync();

            phone.Online = false;
            Assert.Null((await phone.Progress.SetLearnerMarkAsync([word], VocabularyLearnerAction.PracticeAgain, owner)).RefusalKey);
            await Task.Delay(5);
            // The tablet marks the word Known again afterwards and syncs first.
            Assert.Null((await tablet.Progress.SetLearnerMarkAsync([word], VocabularyLearnerAction.MarkKnown, owner)).RefusalKey);
            await tablet.SyncAsync();

            phone.Online = true;
            await phone.SyncAsync();
            await phone.SyncAsync();

            var stored = await ServerProgressAsync(owner, word);
            Assert.Equal(VerificationStatus.Confirmed, stored.VerificationState);
            Assert.True(VocabularyKnownRule.IsKnown(stored, LearningMode.LearnerLed));
            Assert.Equal(nameof(VerificationStatus.Confirmed), await DeviceStateAsync(phone, word));
            Assert.Equal(0, await phone.PendingAsync());
        }
        finally
        {
            Cleanup(folder);
        }
    }

    [SimulationFact]
    public async Task The_webs_mark_and_a_devices_offline_mark_the_later_one_stands()
    {
        var (owner, word, folder) = await SeedAsync();
        using var phone = server.Device("phone", owner, folder);
        try
        {
            await phone.SyncAsync();
            Assert.Null((await phone.Progress.SetLearnerMarkAsync([word], VocabularyLearnerAction.MarkKnown, owner)).RefusalKey);
            await phone.SyncAsync();

            // The phone reopens the word offline; the web marks it Known afterwards.
            phone.Online = false;
            Assert.Null((await phone.Progress.SetLearnerMarkAsync([word], VocabularyLearnerAction.PracticeAgain, owner)).RefusalKey);
            await Task.Delay(5);
            await WebMarkAsync(owner, word, VocabularyLearnerAction.MarkKnown);
            phone.Online = true;
            await phone.SyncAsync();
            await phone.SyncAsync();
            Assert.Equal(VerificationStatus.Confirmed, (await ServerProgressAsync(owner, word)).VerificationState);
            Assert.Equal(nameof(VerificationStatus.Confirmed), await DeviceStateAsync(phone, word));

            // Now the web reopens it, and the phone, offline, reopens and marks it Known later.
            phone.Online = false;
            await WebMarkAsync(owner, word, VocabularyLearnerAction.PracticeAgain);
            await Task.Delay(5);
            Assert.Null((await phone.Progress.SetLearnerMarkAsync([word], VocabularyLearnerAction.PracticeAgain, owner)).RefusalKey);
            Assert.Null((await phone.Progress.SetLearnerMarkAsync([word], VocabularyLearnerAction.MarkKnown, owner)).RefusalKey);
            phone.Online = true;
            await phone.SyncAsync();
            await phone.SyncAsync();
            var stored = await ServerProgressAsync(owner, word);
            Assert.Equal(VerificationStatus.Confirmed, stored.VerificationState);
            Assert.Equal(VocabularyKnownMarks.PracticeAgainMastery, stored.MasteryScore);
            Assert.Equal(0, await phone.PendingAsync());
        }
        finally
        {
            Cleanup(folder);
        }
    }

    private async Task<(string Owner, string Word, string Folder)> SeedAsync()
    {
        var owner = Guid.NewGuid().ToString();
        var word = (await server.SeedLearnerAsync(owner, 3))[0];
        return (owner, word, Path.Combine(Path.GetTempPath(), "ss-sync-simulation", $"marks-{Guid.NewGuid():N}"));
    }

    private static Task AnswerAsync(SimulatedDevice device, string owner, string word, bool correct) =>
        device.Progress.RecordAttemptAsync(new VocabularyAttempt
        {
            VocabularyWordId = word, UserId = owner, Activity = "VocabularyQuiz", InputMode = InputMode.Text.ToString(),
            WasCorrect = correct, DifficultyWeight = 1f, ContextType = "Isolated", UserInput = word,
            ExpectedAnswer = word, ResponseTimeMs = 1500,
        });

    /// <summary>The web's mark: the repository on PostgreSQL, at the server's time.</summary>
    private async Task WebMarkAsync(string owner, string word, VocabularyLearnerAction action)
    {
        await using var db = server.Harness.NewContext();
        var result = await VocabularyProgressRepository.ApplyLearnerActionAsync(db, [word], action, owner,
            NullLogger.Instance);
        Assert.Null(result.RefusalKey);
        await db.SaveChangesAsync();
    }

    private async Task<VocabularyProgress> ServerProgressAsync(string owner, string word)
    {
        await using var db = server.Harness.NewContext();
        return await db.VocabularyProgresses.AsNoTracking()
            .SingleAsync(p => p.UserId == owner && p.VocabularyWordId == word);
    }

    private static async Task<string> DeviceStateAsync(SimulatedDevice device, string word) =>
        Enum.GetName((VerificationStatus)Assert.Single(await device.QueryAsync(
            "SELECT \"VerificationState\" FROM \"VocabularyProgress\" WHERE \"VocabularyWordId\" = @w",
            r => Convert.ToInt32(r.GetValue(0)), ("@w", word))))!;

    private static void Cleanup(string folder)
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(folder))
            Directory.Delete(folder, recursive: true);
    }
}
