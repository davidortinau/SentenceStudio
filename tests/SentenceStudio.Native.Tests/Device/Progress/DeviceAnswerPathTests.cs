using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Contracts.Sync;
using SentenceStudio.Data;
using SentenceStudio.DeviceData;
using SentenceStudio.Native.Device.History;
using SentenceStudio.Native.Device.Progress;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;
using SentenceStudio.Shared.Models.Numbers;

namespace SentenceStudio.Native.Tests.Device.Progress;

/// <summary>
/// The answer path every activity shares on the device data layer, on a real device database:
/// what an answer, a mark, an exposure and a history row write here and queue for the server.
/// </summary>
public sealed class DeviceAnswerPathTests
{
    private const string Owner = DeviceTestDatabase.OwnerA;
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task An_answer_scores_the_devices_copy_and_queues_the_answer_as_history()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(Owner, words: ["word"]);
        var service = Service(db);

        var progress = await service.RecordAttemptAsync(Attempt("word", correct: true));

        Assert.Equal(1, progress.TotalAttempts);
        Assert.Equal(1, progress.CorrectAttempts);
        // Progress is calculated: the device's own copy, never queued as a row.
        Assert.Equal([progress.Id], await db.ProvisionalAsync(Owner, "VocabularyProgress"));
        var queued = Assert.Single(await db.OutboxAsync(Owner));
        Assert.Equal((SyncChangeKinds.VocabularyAttempt, "VocabularyProgress", "word"), (queued.Kind, queued.Table, queued.Row));
        var answer = JsonSerializer.Deserialize<SyncVocabularyAttempt>(queued.Data, Web)!;
        var context = Assert.Single(await db.QueryAsync(Owner,
            "SELECT \"Id\", \"Activity\" FROM \"VocabularyLearningContext\"", r => (Id: r.Str("Id"), Activity: r.Str("Activity"))));
        Assert.Equal(context.Id, answer.ContextId);
        Assert.Equal("Cloze", context.Activity);

        var second = await service.RecordAttemptAsync(Attempt("word", correct: false));
        Assert.Equal(progress.Id, second.Id);
        Assert.Equal(2, second.TotalAttempts);
        Assert.Equal(2, (await db.OutboxAsync(Owner)).Count);
    }

    [Fact]
    public async Task An_answer_to_a_word_that_is_not_the_learners_writes_nothing_and_fails()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(Owner, words: ["word"]);

        await Assert.ThrowsAsync<InvalidOperationException>(() => Service(db).RecordAttemptAsync(Attempt("someone-elses")));

        Assert.Empty(await db.OutboxAsync(Owner));
        Assert.Empty(await db.QueryAsync(Owner, "SELECT 1 FROM \"VocabularyProgress\"", r => 1));
    }

    [Fact]
    public async Task Signed_out_an_answer_writes_nothing_and_fails()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(Owner, words: ["word"]);
        db.Scope.Owner = null;

        var attempt = Attempt("word");
        attempt.UserId = string.Empty;
        await Assert.ThrowsAsync<InvalidOperationException>(() => Service(db).RecordAttemptAsync(attempt));
        Assert.Empty(await db.OutboxAsync(Owner));
    }

    [Fact]
    public async Task A_phrase_answer_exposes_its_parts_as_the_devices_own_rows()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(Owner, words: ["phrase", "part"]);
        await db.ExecAsync(Owner, "UPDATE \"VocabularyWord\" SET \"LexicalUnitType\" = @type WHERE \"Id\" = 'phrase'",
            ("@type", (int)LexicalUnitType.Phrase));
        await db.ExecAsync(Owner,
            """INSERT INTO "PhraseConstituent" ("Id", "PhraseWordId", "ConstituentWordId", "CreatedAt") VALUES ('pc', 'phrase', 'part', @now)""",
            ("@now", DateTime.UtcNow));

        await Service(db).RecordAttemptAsync(Attempt("phrase", correct: true));

        var part = Assert.Single(await db.QueryAsync(Owner,
            "SELECT \"Id\", \"ExposureCount\", \"TotalAttempts\" FROM \"VocabularyProgress\" WHERE \"VocabularyWordId\" = 'part'",
            r => (Id: r.Str("Id"), Exposures: r.Int("ExposureCount"), Attempts: r.Int("TotalAttempts"))));
        Assert.Equal(1, part.Exposures);
        Assert.Equal(0, part.Attempts);
        // Only the phrase's answer is queued; the part's exposure is the device's own row.
        Assert.Single(await db.OutboxAsync(Owner));
        Assert.Single(await db.ProvisionalAsync(Owner, "VocabularyLearningContext"));
    }

    [Fact]
    public async Task A_passive_exposure_moves_no_score_and_queues_nothing()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(Owner, words: ["word"]);

        await Service(db).RecordPassiveExposureAsync("word", Owner, "Reading");

        var row = Assert.Single(await db.QueryAsync(Owner,
            "SELECT \"ExposureCount\", \"TotalAttempts\" FROM \"VocabularyProgress\"",
            r => (Exposures: r.Int("ExposureCount"), Attempts: r.Int("TotalAttempts"))));
        Assert.Equal((1, 0), row);
        Assert.Empty(await db.OutboxAsync(Owner));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Service(db).RecordPassiveExposureAsync("someone-elses", Owner, "Reading"));
    }

    [Fact]
    public async Task Marks_follow_the_learners_mode_and_queue_one_change_per_word()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(Owner, words: ["a", "b"]);
        var service = Service(db);

        var practiceAgainNew = await service.SetLearnerMarkAsync(["a"], VocabularyLearnerAction.PracticeAgain, Owner);
        Assert.Equal("Vocabulary_PracticeAgainNotKnown", practiceAgainNew.RefusalKey);

        var known = await service.SetLearnerMarkAsync(["a", "b", "not-mine"], VocabularyLearnerAction.MarkKnown, Owner);
        Assert.Equal(2, known.Changed);
        var marks = await db.OutboxAsync(Owner);
        Assert.Equal(["a", "b"], marks.Select(m => m.Row).ToArray());
        Assert.All(marks, m => Assert.Equal(SyncVocabularyMarks.Known,
            JsonSerializer.Deserialize<SyncVocabularyMark>(m.Data, Web)!.Mark));

        var again = await service.SetLearnerMarkAsync(["a"], VocabularyLearnerAction.PracticeAgain, Owner);
        Assert.Equal(1, again.Changed);
        Assert.Equal(SyncVocabularyMarks.PracticeAgain,
            JsonSerializer.Deserialize<SyncVocabularyMark>((await db.OutboxAsync(Owner))[^1].Data, Web)!.Mark);

        await db.ExecAsync(Owner, "UPDATE \"UserProfile\" SET \"LearningMode\" = 'PracticeLed'");
        Assert.Equal("Vocabulary_MarkKnownPracticeLed",
            (await service.SetLearnerMarkAsync(["a"], VocabularyLearnerAction.MarkKnown, Owner)).RefusalKey);
    }

    [Fact]
    public async Task Reads_return_only_the_learners_rows_and_an_unsaved_new_row_for_an_unseen_word()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(Owner, words: ["seen", "unseen"]);
        var service = Service(db);
        await service.RecordAttemptAsync(Attempt("seen"));

        Assert.Equal(["seen"], (await service.GetAllProgressAsync(Owner)).Select(p => p.VocabularyWordId).ToArray());
        Assert.Equal(["seen"], (await service.GetProgressForWordsAsync(["seen", "unseen"], Owner)).Keys.ToArray());
        var fresh = await service.GetProgressAsync("unseen", Owner);
        Assert.Equal(0, fresh.TotalAttempts);
        Assert.Single(await db.QueryAsync(Owner, "SELECT 1 FROM \"VocabularyProgress\"", r => 1));
        Assert.Empty(await service.GetAllProgressAsync(DeviceTestDatabase.OwnerB));
    }

    [Fact]
    public async Task Graded_words_are_matched_and_scored_as_answers()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(Owner, words: ["사과"]);
        var vocabulary = new List<VocabularyWord> { new() { Id = "사과", TargetLanguageTerm = "사과 " } };

        var results = await Service(db).ExtractAndScoreVocabularyAsync(
            [new VocabularyAnalysis { DictionaryForm = "사과", UsedForm = "사과를", UsageCorrect = true },
             new VocabularyAnalysis { DictionaryForm = "없는", UsageCorrect = true }],
            vocabulary, Owner, "Writing", 1f);

        var scored = Assert.Single(results);
        Assert.Equal(1, scored.UpdatedProgress.TotalAttempts);
        Assert.Equal(SyncChangeKinds.VocabularyAttempt, Assert.Single(await db.OutboxAsync(Owner)).Kind);
    }

    [Fact]
    public async Task A_history_row_is_written_once_and_queued_once()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(Owner);
        var writer = Writer(db);
        var row = new UserActivity { Id = "ua1", UserProfileId = Owner, Activity = "Cloze", Input = "x", Accuracy = 90 };

        Assert.True(await writer.AddUserActivityAsync(row, default));
        Assert.False(await writer.AddUserActivityAsync(row, default));

        var queued = Assert.Single(await db.OutboxAsync(Owner));
        Assert.Equal((SyncChangeKinds.HistoryAdd, "UserActivity", "ua1"), (queued.Kind, queued.Table, queued.Row));
        var add = JsonSerializer.Deserialize<SyncHistoryAdd>(queued.Data, Web)!;
        Assert.Equal("Cloze", add.Fields.GetProperty("Activity").GetString());
        Assert.Single(await db.QueryAsync(Owner, "SELECT 1 FROM \"UserActivity\"", r => 1));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => writer.AddUserActivityAsync(
            new UserActivity { Id = "ua2", UserProfileId = DeviceTestDatabase.OwnerB }, default));
        db.Scope.Owner = null;
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => writer.AddUserActivityAsync(
            new UserActivity { Id = "ua3", UserProfileId = Owner }, default));
    }

    [Fact]
    public async Task A_number_answer_moves_the_devices_copy_of_its_mastery()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(Owner);
        var writer = Writer(db);

        foreach (var (id, correct) in new[] { ("n1", true), ("n2", false) })
            await writer.AddNumberAttemptAsync(new NumberAttempt
            {
                Id = id, UserProfileId = Owner, LanguageCode = "ko", ContextCode = "age", SubModeCode = "read",
                System = NumberSystem.Native, Bucket = "1-10", PromptValue = "3", ExpectedAnswer = "셋",
                UserAnswer = "셋", IsCorrect = correct, LatencyMs = 2000, AttemptedAt = DateTime.UtcNow,
            }, default);

        var mastery = Assert.Single(await db.QueryAsync(Owner,
            "SELECT \"Id\", \"TotalCount\", \"CorrectCount\", \"System\" FROM \"NumberMasteryProgress\"",
            r => (Id: r.Str("Id"), Total: r.Int("TotalCount"), Correct: r.Int("CorrectCount"), System: r.Str("System"))));
        Assert.Equal((2, 1, "Native"), (mastery.Total, mastery.Correct, mastery.System));
        Assert.Equal([mastery.Id], await db.ProvisionalAsync(Owner, "NumberMasteryProgress"));
        Assert.Equal(2, (await db.OutboxAsync(Owner)).Count(q => q.Table == "NumberAttempt"));
    }

    [Fact]
    public async Task Word_Association_and_Minimal_Pairs_rows_are_history()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(Owner);
        var writer = Writer(db);

        await writer.AddWordAssociationScoreAsync(new WordAssociationScore
        {
            Id = "wa", UserProfileId = Owner, RoundScore = 3, TotalClues = 5, WordIds = "a,b",
        }, default);
        await writer.AddMinimalPairAttemptAsync(new MinimalPairAttempt
        {
            Id = "mp", UserId = Owner, SessionId = "s", PairId = "p", PromptWordId = "a", SelectedWordId = "b",
            IsCorrect = false, SequenceNumber = 1,
        }, default);

        Assert.Equal(["WordAssociationScore", "MinimalPairAttempt"],
            (await db.OutboxAsync(Owner)).Select(q => q.Table).ToArray());
        Assert.Single(await db.QueryAsync(Owner, "SELECT 1 FROM \"MinimalPairAttempt\" WHERE \"UserId\" = @o", r => 1, ("@o", Owner)));
    }

    private static DeviceVocabularyProgressService Service(DeviceTestDatabase db) =>
        new(db.Databases, db.Scope, NullLogger<DeviceVocabularyProgressService>.Instance);

    private static DeviceHistoryWriter Writer(DeviceTestDatabase db) =>
        new(db.Databases, db.Scope, NullLogger<DeviceHistoryWriter>.Instance);

    private static VocabularyAttempt Attempt(string word, bool correct = true) => new()
    {
        VocabularyWordId = word,
        UserId = Owner,
        Activity = "Cloze",
        InputMode = InputMode.Text.ToString(),
        WasCorrect = correct,
        DifficultyWeight = 1f,
        ContextType = "Sentence",
        UserInput = word,
        ExpectedAnswer = word,
    };
}
