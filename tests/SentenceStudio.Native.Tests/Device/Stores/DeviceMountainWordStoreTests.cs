using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Data.Stores;
using SentenceStudio.DeviceData;
using SentenceStudio.Native.Device.Stores;
using SentenceStudio.Services.Plans;
using SentenceStudio.Services.Progress;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Tests.Device.Stores;

/// <summary>The mountain's words on a device and through EF, from the same rows of two learners.</summary>
public sealed class DeviceMountainWordStoreTests : IDisposable
{
    private static readonly string A = DeviceStoreParityFixture.OwnerA;
    private static readonly string B = DeviceStoreParityFixture.OwnerB;
    private readonly DeviceStoreParityFixture _fixture = new();

    private DeviceMountainWordStore Device => new(_fixture.Databases, _fixture.Scope, NullLogger<DeviceMountainWordStore>.Instance);

    public void Dispose() => _fixture.Dispose();

    private async Task SetAsync(string owner, string language, LearningMode mode)
    {
        await _fixture.EfQueryAsync(async db =>
        {
            await db.UserProfiles.Where(row => row.Id == owner).ExecuteUpdateAsync(set => set
                .SetProperty(row => row.TargetLanguage, language).SetProperty(row => row.LearningMode, mode));
            return new List<int>();
        });
        var database = await _fixture.Databases.ForOwnerAsync(owner, default);
        await database.WriteAsync((connection, transaction) => connection.ExecuteAsync(transaction,
            "UPDATE \"UserProfile\" SET \"TargetLanguage\" = @language, \"LearningMode\" = @mode WHERE \"Id\" = @owner", default,
            ("@language", language), ("@mode", mode.ToString()), ("@owner", owner)), default);
    }

    [Fact]
    public async Task Both_read_the_words_the_header_counts_in_each_language_and_mode()
    {
        foreach (var owner in new[] { A, B })
        {
            _fixture.Activate(owner);
            foreach (var language in new[] { "Korean", "German", "Spanish" })
                foreach (var mode in new[] { LearningMode.LearnerLed, LearningMode.PracticeLed })
                {
                    await SetAsync(owner, language, mode);

                    var device = Mountain.BySource(await Device.GetMountainWordsAsync(owner));
                    var server = Mountain.BySource(await _fixture.EfMountain.GetMountainWordsAsync(owner));

                    Assert.Equal(server.Words, device.Words);
                    Assert.Equal(server.Sources, device.Sources);
                    var (fresh, learning, familiar, review, known) = await _fixture.DeviceProgress.GetVocabSummaryCountsAsync(owner);
                    Assert.Equal((fresh + learning + familiar + review + known, known), (device.Met, device.Known));
                }
        }
    }

    [Fact]
    public async Task A_word_has_its_source_its_mark_and_never_practiced_means_no_attempts()
    {
        _fixture.Activate(A);
        await SetAsync(A, "Korean", LearningMode.LearnerLed);
        var words = (await Device.GetMountainWordsAsync(A)).ToDictionary(word => word.Id);

        // w1 is in a word list and, later, a podcast.
        Assert.Equal("audio", words["w1"].Source);
        // w6 is in a smart list alone, marked Known by the learner; w8 has dates from a lookup and no attempt.
        Assert.Equal((null, true), (words["w6"].Source, words["w6"].IsKnown));
        Assert.Equal((false, null, 0), (words["w8"].IsPracticed, words["w8"].LastPracticedAt, words["w8"].Attempts));
        await SetAsync(A, "Korean", LearningMode.PracticeLed);
        Assert.False((await Device.GetMountainWordsAsync(A)).Single(word => word.Id == "w6").IsKnown);
    }

    // The learner's day begins at six in the morning UTC.
    private sealed class Date(DateTime now) : IPlanDateContext
    {
        private readonly PlanDateContext _inner = new(TimeZoneInfo.FindSystemTimeZoneById("America/Chicago"), () => now);
        public TimeZoneInfo TimeZone => _inner.TimeZone;
        public DateTime UtcNow => _inner.UtcNow;
        public DateOnly UserLocalDate => _inner.UserLocalDate;
        public DateOnly ToUserLocal(DateTime utc) => _inner.ToUserLocal(utc);
        public DateTime ToUtcMidnight(DateOnly userLocal) => _inner.ToUtcMidnight(userLocal);
    }

    /// <summary>The same stage change and answer in both databases.</summary>
    private async Task AddAsync(string owner, string id, string word, VocabularyStage from, VocabularyStage to, DateTime at)
    {
        await _fixture.EfQueryAsync(async db =>
        {
            db.VocabularyStageChanges.Add(new VocabularyStageChange { Id = id, UserProfileId = owner, VocabularyWordId = word, FromStage = from, ToStage = to, ChangedAt = at });
            await db.SaveChangesAsync();
            return new List<int>();
        });
        var database = await _fixture.Databases.ForOwnerAsync(owner, default);
        await database.WriteAsync((connection, transaction) => connection.ExecuteAsync(transaction,
            """INSERT INTO "VocabularyStageChange" VALUES (@id, @owner, @word, @from, @to, @at)""", default,
            ("@id", id), ("@owner", owner), ("@word", word), ("@from", from.ToString()), ("@to", to.ToString()), ("@at", at)), default);
    }

    /// <summary>Takes away the changes EF recorded for the fixture's own rows.</summary>
    private async Task ForgetChangesAsync()
    {
        await _fixture.EfQueryAsync(async db => new List<int> { await db.VocabularyStageChanges.ExecuteDeleteAsync() });
        foreach (var owner in new[] { A, B })
            await (await _fixture.Databases.ForOwnerAsync(owner, default)).WriteAsync((connection, transaction) =>
                connection.ExecuteAsync(transaction, "DELETE FROM \"VocabularyStageChange\"", default), default);
    }

    private async Task AnswerAsync(string id, string progress, DateTime at, string mode = "Text", string? context = null)
    {
        await _fixture.EfQueryAsync(async db =>
        {
            db.VocabularyLearningContexts.Add(new VocabularyLearningContext { Id = id, VocabularyProgressId = progress, Activity = "VocabularyQuiz",
                InputMode = mode, ContextType = context, LearnedAt = at, CreatedAt = at, UpdatedAt = at });
            await db.SaveChangesAsync();
            return new List<int>();
        });
        var database = await _fixture.Databases.ForOwnerAsync(A, default);
        await database.WriteAsync((connection, transaction) => connection.ExecuteAsync(transaction,
            """
            INSERT INTO "VocabularyLearningContext" ("Id", "VocabularyProgressId", "Activity", "InputMode", "ContextType", "WasCorrect",
                "DifficultyScore", "ResponseTimeMs", "LearnedAt", "CorrectAnswersInContext", "CreatedAt", "UpdatedAt")
            VALUES (@id, @progress, 'VocabularyQuiz', @mode, @context, 1, 0, 0, @at, 0, @at, @at)
            """, default, ("@id", id), ("@progress", progress), ("@mode", mode), ("@context", context), ("@at", at)), default);
    }

    private async Task ReviewAsync(string id, string owner, string word, DateOnly day, bool? right)
    {
        var key = SentenceStudio.Services.DailyReview.DailyReviewRules.DayKey(day);
        await _fixture.EfQueryAsync(async db =>
        {
            db.DailyReviewAnswers.Add(new DailyReviewAnswer { Id = id, UserProfileId = owner, VocabularyWordId = word, SessionDay = key, Kind = "visit",
                Step = "Recall", WasCorrect = right, AnsweredAt = _fixture.Now });
            await db.SaveChangesAsync();
            return new List<int>();
        });
        await (await _fixture.Databases.ForOwnerAsync(A, default)).WriteAsync((connection, transaction) => connection.ExecuteAsync(transaction,
            """
            INSERT INTO "DailyReviewAnswer" ("Id", "UserProfileId", "VocabularyWordId", "SessionDay", "Kind", "Step", "Prompt", "ExpectedAnswer",
                "WasCorrect", "ResponseTimeMs", "AnsweredAt")
            VALUES (@id, @owner, @word, @day, 'visit', 'Recall', '', '', @right, 0, @at)
            """, default, ("@id", id), ("@owner", owner), ("@word", word), ("@day", key), ("@right", right), ("@at", _fixture.Now)), default);
    }

    [Fact]
    public async Task Todays_words_are_the_sets_with_what_was_so_as_the_day_began()
    {
        // w1 was last practiced a day ago (the fixture's time), which is today here.
        var practiced = _fixture.Now.AddDays(-1);
        var date = new Date(practiced.AddMinutes(5));
        var start = date.ToUtcMidnight(date.UserLocalDate);
        await ForgetChangesAsync();
        _fixture.Activate(A);
        await SetAsync(A, "Korean", LearningMode.LearnerLed);
        await AnswerAsync("earlier", "p1", start.AddDays(-20));
        await AnswerAsync("before", "p1", start.AddMinutes(-1));
        await AnswerAsync("lookup", "p1", start.AddSeconds(-1), "Passive", "Exposure");
        await AnswerAsync("now", "p1", start.AddSeconds(2));
        // Daily Review keeps its own answers: w2's is one, a recording is none, and the other rows are another day's or learner's.
        await ReviewAsync("review", A, "w2", date.UserLocalDate, right: false);
        await ReviewAsync("said", A, "w10", date.UserLocalDate, right: null);
        await ReviewAsync("old", A, "w11", date.UserLocalDate.AddDays(-1), right: true);
        await ReviewAsync("theirs", B, "w10", date.UserLocalDate, right: true);
        await AddAsync(A, "today", "w2", VocabularyStage.Learning, VocabularyStage.Known, start.AddSeconds(1));
        await AddAsync(A, "yesterday", "w1", VocabularyStage.Learning, VocabularyStage.Known, start.AddSeconds(-1));
        await AddAsync(B, "theirs", "bw1", VocabularyStage.Learning, VocabularyStage.Known, start.AddSeconds(1));

        foreach (var store in new ITodaysMountainStore[] { Device, _fixture.EfMountain })
        {
            // A word of another language, of another learner and one that is gone are not among them.
            var named = await store.GetTodaysWordsAsync(A, new(["w1", "w2", "w4", "bw1", "gone"], []), date);
            Assert.Equal(["w1", "w2"], named.Words.Select(word => word.Id).Order());
            Assert.Equal("audio", named.Words.Single(word => word.Id == "w1").Source);
            Assert.Equal(start, named.StartUtc);
            Assert.Equal(start.AddMinutes(-1), named.PracticedBefore["w1"]);
            Assert.Equal([("w2", start.AddSeconds(1))], named.BecameKnown);
            Assert.Equal(["w1", "w2"], named.PracticedToday.Order());

            // r2 is a podcast of this learner's, b1 a list of the other's, rs a smart list.
            var listed = await store.GetTodaysWordsAsync(A, new([], ["r2", "b1"]), date);
            Assert.Equal(["w1", "w10", "w11"], listed.Words.Select(word => word.Id).Order());
            Assert.Equal(["w1"], listed.PracticedToday);
            Assert.Equal(["w1", "w6", "w7"], (await store.GetTodaysWordsAsync(A, new([], ["rs"]), date)).Words.Select(word => word.Id).Order());
            Assert.Same(TodaysWords.None, await store.GetTodaysWordsAsync(A, TodaysSet.None, date));
            Assert.Empty((await store.GetTodaysWordsAsync(string.Empty, new(["w1"], []), date)).Words);
        }
        Assert.Empty((await Device.GetTodaysWordsAsync(B, new(["bw1"], []), date)).Words);
    }

    [Fact]
    public async Task A_past_is_the_same_from_both_and_only_of_words_the_learner_has()
    {
        var at = _fixture.Now.AddDays(-12);
        await ForgetChangesAsync();
        await AddAsync(A, "2", "w1", VocabularyStage.Known, VocabularyStage.Learning, at.AddDays(2));
        await AddAsync(A, "1", "w1", VocabularyStage.New, VocabularyStage.Known, at);
        await AddAsync(A, "gone", "merged-away", VocabularyStage.New, VocabularyStage.Known, at.AddDays(-3));
        await AddAsync(B, "theirs", "bw1", VocabularyStage.New, VocabularyStage.Known, at);
        foreach (var owner in new[] { A, B })
        {
            _fixture.Activate(owner);
            foreach (var mode in new[] { LearningMode.LearnerLed, LearningMode.PracticeLed })
            {
                await SetAsync(owner, owner == A ? "Korean" : "German", mode);
                var device = await Device.GetMountainHistoryAsync(owner);
                var server = await _fixture.EfMountain.GetMountainHistoryAsync(owner);

                string Show(MountainPast past) => $"{past.Word}|{past.MetAt?.Ticks}|{past.MasteredAt?.Ticks}|{past.DeclaredAt?.Ticks}|{string.Join(',', past.Changes.Select(change => (change.From, change.To, change.At.Ticks)))}";
                Assert.Equal(server.Words.Select(Show).Order(), device.Words.Select(Show).Order());
                Assert.Equal(server.ChangesKeptSince, device.ChangesKeptSince);
                Assert.Equal(owner == A ? at.AddDays(-3) : at, device.ChangesKeptSince);
                Assert.DoesNotContain(device.Words, past => past.Word.Id == "merged-away");

                // The last week is what the header says today.
                var timeline = MountainTimeline.From(device, TimeZoneInfo.Utc, _fixture.Now)!;
                var words = Mountain.BySource(await Device.GetMountainWordsAsync(owner));
                Assert.Equal((words.Met, words.Known), (timeline.Weeks[^1].Met, timeline.Weeks[^1].Known));
            }
        }
        Assert.Empty((await Device.GetMountainHistoryAsync(A)).Words);
        Assert.Empty((await _fixture.EfMountain.GetMountainHistoryAsync(string.Empty)).Words);
    }

    [Fact]
    public async Task Nobody_and_another_learner_read_nothing()
    {
        _fixture.Activate(A);
        Assert.Empty(await Device.GetMountainWordsAsync(B));
        Assert.Empty(await Device.GetMountainWordsAsync(string.Empty));
        Assert.Empty(await _fixture.EfMountain.GetMountainWordsAsync(string.Empty));
        Assert.Empty(await _fixture.EfMountain.GetMountainWordsAsync(DeviceStoreParityFixture.Nobody));
    }
}
