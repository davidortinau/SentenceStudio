using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Data.Stores;
using SentenceStudio.DeviceData;
using SentenceStudio.Native.Device.DailyReview;
using SentenceStudio.Native.Tests.Device.Study;
using SentenceStudio.Services;
using SentenceStudio.Services.DailyReview;
using SentenceStudio.Services.Plans;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Tests.Device.DailyReview;

/// <summary>
/// Daily Review's EF and device stores over the same rows of one database: they choose the same
/// words, and a session worked through day by day never touches a score.
/// </summary>
public sealed class DailyReviewStoreTests : IDisposable
{
    private const string A = StudyDeviceHarness.OwnerA, B = StudyDeviceHarness.OwnerB;
    private static readonly TimeZoneInfo StLouis = TimeZoneInfo.FindSystemTimeZoneById("America/Chicago");

    private readonly StudyDeviceHarness _h = new();
    private readonly DeviceTestDatabase.SignedInLearner _scope = new() { Owner = A };

    public void Dispose() => _h.Dispose();

    private DeviceDailyReviewStore Device => new(_h.Databases, _scope, NullLogger<DeviceDailyReviewStore>.Instance);

    /// <summary>Noon in St. Louis on a day of March 2030 (the 9th is the plan the misses are from).</summary>
    private static PlanDateContext On(int day, int utcHour = 18) => new(StLouis, () => new DateTime(2030, 3, day, utcHour, 0, 0, DateTimeKind.Utc));

    private static DateTime At(int day, int hour) => new(2030, 3, day, hour, 0, 0, DateTimeKind.Utc);

    private Task SeedAsync(string owner) => _h.SeedAsync(owner, db =>
    {
        var mark = owner[..1];
        var before = At(1, 0);
        db.UserProfiles.Add(new UserProfile { Id = owner, Name = mark, NativeLanguage = "English", TargetLanguage = "Korean", CreatedAt = before });
        (string Id, string Target, string Native, string Language, LexicalUnitType Type)[] words =
        [
            ("listen", "듣다", "to listen", "Korean", LexicalUnitType.Word), ("weather", "날씨", "weather", "Korean", LexicalUnitType.Word),
            ("cup", "컵", "cup", "korean ", LexicalUnitType.Word), ("fast", "속도", "speed", "Korean", LexicalUnitType.Word),
            ("known", "물", "water", "Korean", LexicalUnitType.Word), ("sentence", "밥을 먹었어요.", "I ate.", "Korean", LexicalUnitType.Sentence),
            ("german", "Wasser", "water", "German", LexicalUnitType.Word), ("late", "강", "river", "Korean", LexicalUnitType.Word),
            ("fixed", "산", "mountain", "Korean", LexicalUnitType.Word),
        ];
        foreach (var word in words)
        {
            db.VocabularyWords.Add(new VocabularyWord
            {
                Id = mark + word.Id, UserProfileId = owner, TargetLanguageTerm = word.Target, NativeLanguageTerm = word.Native, Language = word.Language,
                LexicalUnitType = word.Type, CreatedAt = before, UpdatedAt = before,
                PartOfSpeech = word.Id == "listen" ? VocabularyPartOfSpeech.Verb : null,
            });
            db.VocabularyProgresses.Add(new VocabularyProgress
            {
                Id = "p" + mark + word.Id, UserId = owner, VocabularyWordId = mark + word.Id, TotalAttempts = 3, MasteryScore = 0.3f,
                NextReviewDate = At(12, 0), CreatedAt = before, UpdatedAt = before,
                VerificationState = word.Id == "known" ? VerificationStatus.Confirmed : VerificationStatus.None,
            });
        }
        void Answer(string word, DateTime at, bool right = false) => db.VocabularyLearningContexts.Add(new VocabularyLearningContext
        {
            Id = Guid.NewGuid().ToString(), VocabularyProgressId = "p" + mark + word, Activity = "VocabularyQuiz", InputMode = "Text",
            WasCorrect = right, LearnedAt = at, CreatedAt = at, UpdatedAt = at,
        });
        Answer("listen", At(9, 15));
        Answer("listen", At(9, 16));
        Answer("weather", At(9, 17));
        Answer("cup", At(9, 16));
        Answer("fast", At(9, 14));
        Answer("known", At(9, 18));
        Answer("sentence", At(9, 18));
        Answer("german", At(9, 18));
        Answer("fixed", At(9, 19), right: true); // "I was correct" saves the answer as right
        Answer("late", At(10, 5)); // 11 PM on the 9th in St. Louis
        Answer("late", At(8, 20)); // the day before
        void Step(string id, int day, bool done, string? language = "Korean") => db.DailyPlanCompletions.Add(new DailyPlanCompletion
        {
            Id = mark + id, UserProfileId = owner, Date = new DateTime(2030, 3, day, 0, 0, 0, DateTimeKind.Utc), PlanItemId = id, ActivityType = "Reading",
            Language = language, IsCompleted = done, EstimatedMinutes = 10, CreatedAt = before, UpdatedAt = before,
        });
        Step("nine", 9, true);
        Step("nine-german", 11, true, "German");
        Step("adhoc-1", 10, true);
        db.ExampleSentences.AddRange(
            new ExampleSentence { Id = mark + "e1", UserProfileId = owner, VocabularyWordId = mark + "weather", TargetSentence = "날씨가 좋아요.", NativeSentence = "The weather is nice.", CreatedAt = before, UpdatedAt = before },
            new ExampleSentence { Id = mark + "e2", UserProfileId = owner, VocabularyWordId = mark + "listen", TargetSentence = "제안된 문장", Status = ExampleSentenceStatus.Suggested, CreatedAt = before, UpdatedAt = before });
        return Task.CompletedTask;
    });

    private async Task<DailyReviewDay> SameOnBothAsync(string owner, PlanDateContext date)
    {
        var device = await Device.ReadDayAsync(owner, date);
        var ef = await _h.EfDailyReviews(owner).ReadDayAsync(owner, date);
        Assert.NotNull(device);
        Assert.Equal(JsonSerializer.Serialize(ef), JsonSerializer.Serialize(device));
        return device;
    }

    private Task<List<string>> ScoresAsync(string owner) => _h.QueryAsync(owner,
        "SELECT \"Id\" || \"MasteryScore\" || \"TotalAttempts\" || COALESCE(\"NextReviewDate\", '') || \"VerificationState\" || \"UpdatedAt\" AS \"Row\" FROM \"VocabularyProgress\" "
        + "UNION ALL SELECT \"Id\" || \"WasCorrect\" || \"LearnedAt\" FROM \"VocabularyLearningContext\" ORDER BY 1", r => r.Str("Row"));

    /// <summary>Works through the day's session with the given store; the listed steps are answered wrong.</summary>
    private static async Task<DailyReviewSession> WorkAsync(IDailyReviewStore store, string owner, PlanDateContext date, params string[] wrong)
    {
        var session = (await store.ReadDayAsync(owner, date))!.Open();
        session.Begin();
        while (session.Current is { } step)
        {
            var right = !wrong.Contains($"{step.WordId}:{step.Kind}");
            var now = date.UtcNow;
            switch (step.Kind)
            {
                case DailyReviewStepKind.Recall or DailyReviewStepKind.TypeForm:
                    session.Type(right ? step.Answers[0] : "전혀 다른 말", 10, now);
                    session.Type(step.Answers[0], 10, now);
                    break;
                case DailyReviewStepKind.Sentence: session.Sentence("문장", right, null, null, 10, now); break;
                case DailyReviewStepKind.SpotForms:
                    for (var i = 0; i < step.Options.Length; i++)
                        if (step.Options[i].IsRight)
                            session.Toggle(i);
                    session.CheckForms(10, now);
                    break;
                case DailyReviewStepKind.Say or DailyReviewStepKind.Offer or DailyReviewStepKind.WhatChanged: break;
                default: session.Choose(step.Options.Select((o, i) => (o, i)).First(x => x.o.IsRight == right).i, 10, now); break;
            }
            // Every step is saved and the session taken up again from the store, as after a restart.
            Assert.True(await store.SaveAsync(owner, session.Next(now)!, now));
            session = (await store.ReadDayAsync(owner, date))!.Open();
        }
        return session;
    }

    [Fact]
    public async Task The_misses_of_the_last_finished_plan_day_are_ranked_and_the_rest_left_out()
    {
        await SeedAsync(A);

        var day = await SameOnBothAsync(A, On(10));

        Assert.Equal(new DateOnly(2030, 3, 9), day.Material.SourceDay);
        Assert.Equal(["1listen", "1late", "1weather"], day.Material.Candidates.Select(word => word.WordId));
        Assert.Equal(2, day.Material.Candidates[0].Misses);
        Assert.Null(day.Material.Candidates[0].Example);
        Assert.Equal("날씨가 좋아요.", day.Material.Candidates[2].Example);
        Assert.Empty(day.Material.Returning);
        Assert.DoesNotContain(day.Material.Pool, word => word.WordId is "1german" or "1sentence");
    }

    [Fact]
    public async Task AWordMetInTwoTextsComesUpAgain_TheSameOnBoth_UntilItIsUsedOrPutOff()
    {
        foreach (var owner in new[] { A, B })
        {
            await SeedAsync(owner);
            await _h.SeedAsync(owner, db =>
            {
                var mark = owner[..1];
                void Text(string id, string text, string language, bool smart, params string[] words)
                {
                    db.LearningResources.Add(new LearningResource
                    {
                        Id = id, UserProfileId = owner, Title = id, Transcript = text, Language = language, IsSmartResource = smart, MediaType = "Video", CreatedAt = At(1, 0), UpdatedAt = At(1, 0),
                    });
                    foreach (var word in words)
                        db.ResourceVocabularyMappings.Add(new ResourceVocabularyMapping { Id = id + word, ResourceId = id, VocabularyWordId = mark + word });
                }
                Text(mark + "one", $"{mark}. 날씨가 좋아요.", "Korean", false, "weather", "known");
                Text(mark + "two", "오늘 날씨는 추워요. 물을 마셔요.", "Korean", false, "weather", "known", "cup");
                Text(mark + "three", "물이 좋아요. 컵이 커요.", "Korean", false, "known");
                Text(mark + "smart", "컵을 주세요.", "Korean", true, "cup");
                Text("mw:" + owner, "컵이 없어요.", "Korean", false, "cup");
                return Task.CompletedTask;
            });
        }
        var day = new DateOnly(2030, 3, 10);
        async Task<DailyReviewAgain?> BothAsync(string owner, DateOnly on)
        {
            _scope.Owner = owner;
            var device = await Device.ReadAgainAsync(owner, "Korean", on);
            Assert.Equal(JsonSerializer.Serialize(await _h.EfDailyReviews(owner).ReadAgainAsync(owner, "Korean", on)), JsonSerializer.Serialize(device));
            return device;
        }

        var again = await BothAsync(A, day);
        Assert.Equal((A[..1] + "weather", 2), (again!.WordId, again.Count));
        Assert.Equal(["오늘 날씨는 추워요.", "날씨가 좋아요."], again.Places.Select(place => place.Sentence).OrderByDescending(text => text.Length));
        Assert.All(again.Places, place => Assert.Equal(WordSources.Drama, place.Source));
        Assert.Equal(B[..1] + "weather", (await BothAsync(B, day))!.WordId);
        _scope.Owner = A;
        Assert.Null(await Device.ReadAgainAsync(B, "Korean", day));
        Assert.Null(await Device.ReadAgainAsync(A, "German", day));

        async Task AnswerAsync(string step, bool? right) => await _h.SeedAsync(A, db =>
        {
            db.DailyReviewAnswers.Add(new DailyReviewAnswer
            {
                Id = step + right, UserProfileId = A, VocabularyWordId = A[..1] + "weather", SessionDay = "2030-03-10", Kind = "mix", Step = step, WasCorrect = right, AnsweredAt = At(10, 18),
            });
            return Task.CompletedTask;
        });
        await AnswerAsync(DailyReviewAgainRules.LaterStep, null);
        Assert.Null(await BothAsync(A, day.AddDays(1)));
        Assert.NotNull(await BothAsync(A, day.AddDays(DailyReviewAgainRules.RestDays)));
        await AnswerAsync(nameof(DailyReviewStepKind.Sentence), true);
        Assert.Null(await BothAsync(A, day.AddDays(100)));
        Assert.NotNull(await BothAsync(B, day.AddDays(100)));
    }

    private Task KnownAsync(string word, DateTime at, bool known = true) => _h.SeedAsync(A, async db =>
    {
        await db.VocabularyProgresses.Where(row => row.VocabularyWordId == word).ExecuteUpdateAsync(set => set.SetProperty(
            row => row.VerificationState, known ? VerificationStatus.Confirmed : VerificationStatus.Reopened));
        db.VocabularyStageChanges.Add(new VocabularyStageChange
        {
            Id = Guid.NewGuid().ToString("N"), UserProfileId = A, VocabularyWordId = word, ChangedAt = at,
            FromStage = known ? VocabularyStage.Learning : VocabularyStage.Known, ToStage = known ? VocabularyStage.Known : VocabularyStage.Learning,
        });
    });

    private static IEnumerable<string> Shown(DailyReviewDay day) => SentenceStudio.Services.Progress.TodaysSet.ReviewWords(day);

    [Fact]
    public async Task The_days_planned_word_is_the_same_all_day_also_when_it_becomes_known()
    {
        await SeedAsync(A);
        Assert.Equal(["1listen"], Shown(await SameOnBothAsync(A, On(10))));

        await KnownAsync("1listen", At(10, 15));
        var learned = await SameOnBothAsync(A, On(10));
        Assert.Equal("1late", learned.Material.Candidates[0].WordId);
        Assert.Equal(["1listen"], Shown(learned));

        // The session takes the next word; the first stays too, and both stay when that one is settled.
        var session = learned.Open();
        Assert.True(await Device.SaveAsync(A, session.Save(), At(10, 18)));
        Assert.Equal(["1listen", "1late"], Shown(await SameOnBothAsync(A, On(10))));
        await WorkAsync(Device, A, On(10));
        Assert.Equal(["1listen", "1late"], Shown(await SameOnBothAsync(A, On(10))));
        // It was known before the next day began.
        Assert.DoesNotContain("1listen", Shown(await SameOnBothAsync(A, On(11))));
    }

    [Fact]
    public async Task A_planned_word_the_learner_swapped_away_does_not_come_back_when_it_becomes_known()
    {
        await SeedAsync(A);
        var session = (await SameOnBothAsync(A, On(10))).Open();
        Assert.True(session.Swap("1weather"));
        Assert.True(await Device.SaveAsync(A, session.Save(), At(10, 15)));
        await KnownAsync("1listen", At(10, 16));

        Assert.Equal(["1weather"], Shown(await SameOnBothAsync(A, On(10))));
    }

    [Fact]
    public async Task A_word_known_as_the_day_began_was_not_the_one_planned()
    {
        await SeedAsync(A);
        await KnownAsync("1listen", At(9, 20));
        Assert.Equal(["1late"], Shown(await SameOnBothAsync(A, On(10))));

        await KnownAsync("1listen", At(10, 15), known: false);
        Assert.Equal(["1late"], Shown(await SameOnBothAsync(A, On(10))));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_missed_word_is_worked_on_and_comes_back_until_it_is_done_and_no_score_changes(bool device)
    {
        await SeedAsync(A);
        IDailyReviewStore store = device ? Device : _h.EfDailyReviews(A);
        var scores = await ScoresAsync(A);

        var first = await WorkAsync(store, A, On(10), "1listen:MeaningForm");
        Assert.True(first.State.Finished);
        Assert.True((await SameOnBothAsync(A, On(10))).Finished);

        var second = await SameOnBothAsync(A, On(11));
        var back = Assert.Single(second.Material.Returning);
        Assert.Equal("1listen", back.WordId);
        Assert.True(back.MissedForm);
        Assert.Equal(["1late", "1weather", "1cup"], second.Material.Candidates.Select(word => word.WordId));
        await WorkAsync(store, A, On(11), "1listen:Recall");

        var third = await SameOnBothAsync(A, On(12));
        Assert.Contains(third.Material.Returning, word => word.WordId == "1listen" && word.Row!.MissedStep == "Recall" && word.Row.VisitsDone == 0);
        await WorkAsync(store, A, On(12));
        Assert.DoesNotContain((await SameOnBothAsync(A, On(14))).Material.Returning, word => word.WordId == "1listen");
        await WorkAsync(store, A, On(15));
        await WorkAsync(store, A, On(22));

        var rows = await _h.QueryAsync(A, "SELECT \"VisitsDone\", \"CompletedAt\" FROM \"DailyReviewWord\" WHERE \"VocabularyWordId\" = '1listen'",
            r => (Visits: r.Int("VisitsDone"), Done: r.StrOrNull("CompletedAt")));
        var row = Assert.Single(rows);
        Assert.Equal(3, row.Visits);
        Assert.NotNull(row.Done);
        Assert.Equal(scores, await ScoresAsync(A));
    }

    [Fact]
    public async Task A_device_queues_the_session_and_the_visit_as_rows_and_an_answer_once_as_history()
    {
        await SeedAsync(A);
        await WorkAsync(Device, A, On(10));
        var queued = await _h.QueryAsync(A, "SELECT \"Kind\", \"TableName\", \"RowId\" FROM \"_sync_outbox\"",
            r => (Kind: r.Str("Kind"), Table: r.Str("TableName"), Row: r.Str("RowId")));

        Assert.All(queued.Where(q => q.Table is "ActivitySession" or "DailyReviewWord"), q => Assert.Equal("row.upsert", q.Kind));
        var answers = queued.Where(q => q.Table == "DailyReviewAnswer").ToList();
        Assert.All(answers, q => Assert.Equal("history.add", q.Kind));
        Assert.Equal(answers.Count, answers.Select(q => q.Row).Distinct().Count());
        Assert.Equal(answers.Count, (int)(await _h.QueryAsync(A, "SELECT COUNT(*) AS \"N\" FROM \"DailyReviewAnswer\"", r => r.Long("N")))[0]);
        Assert.Contains(queued, q => q.Table == "DailyReviewWord");
    }

    [Fact]
    public async Task Another_learners_words_sessions_and_writes_stay_theirs()
    {
        await SeedAsync(A);
        await SeedAsync(B);
        await WorkAsync(Device, A, On(10));
        var state = (await Device.ReadDayAsync(A, On(10)))!.Session!;

        Assert.Null(await Device.ReadDayAsync(B, On(10)));
        Assert.False(await Device.SaveAsync(B, new(state), At(10, 18)));
        Assert.False(await _h.EfDailyReviews(A).SaveAsync(B, new(state), At(10, 18)));
        Assert.Null(await _h.EfDailyReviews(A).ReadDayAsync("", On(10)));
        _scope.Owner = B;
        var other = await SameOnBothAsync(B, On(10));
        Assert.Null(other.Session);
        Assert.All(other.Material.Candidates, word => Assert.StartsWith("2", word.WordId));
        Assert.All(other.Material.Pool, word => Assert.StartsWith("2", word.WordId));
        _scope.Owner = null;
        Assert.Null(await Device.ReadDayAsync("", On(10)));
    }

    [Fact]
    public async Task Two_rows_of_a_merged_word_are_visited_once_and_settled_together()
    {
        await SeedAsync(A);
        await _h.SeedAsync(A, db =>
        {
            db.DailyReviewWords.AddRange(Row("one", 2), Row("two", 0));
            return Task.CompletedTask;
            static DailyReviewWord Row(string id, int visits) => new()
            {
                Id = id, UserProfileId = A, VocabularyWordId = "1weather", Language = "Korean", SourceDay = "2030-03-08", PickedOn = "2030-03-09",
                VisitsDone = visits, NextVisitOn = "2030-03-10", CreatedAt = At(9, 0), UpdatedAt = At(9, 0),
            };
        });
        Assert.Equal("two", Assert.Single((await SameOnBothAsync(A, On(10))).Material.Returning).Row!.Id);

        await WorkAsync(Device, A, On(10));

        var rows = await _h.QueryAsync(A, "SELECT \"Id\", \"VisitsDone\", \"CompletedAt\" FROM \"DailyReviewWord\" WHERE \"VocabularyWordId\" = '1weather' ORDER BY \"Id\"",
            r => (r.Str("Id"), r.Int("VisitsDone"), r.StrOrNull("CompletedAt") is not null));
        Assert.Equal([("one", 2, true), ("two", 1, false)], rows);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_page_left_open_does_not_undo_a_finished_session(bool device)
    {
        await SeedAsync(A);
        IDailyReviewStore store = device ? Device : _h.EfDailyReviews(A);
        var leftOpen = (await store.ReadDayAsync(A, On(10)))!.Open();
        leftOpen.Begin();
        await WorkAsync(store, A, On(10));

        Assert.True(await store.SaveAsync(A, leftOpen.Save(), At(10, 23)));

        Assert.True((await SameOnBothAsync(A, On(10))).Finished);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Finishing_the_words_finishes_todays_step_and_no_other(bool device)
    {
        await SeedAsync(A);
        await _h.SeedAsync(A, db =>
        {
            DailyPlanCompletion Row(string id, int day, string type, string language = "Korean", string? item = null, bool archived = false) => new()
            {
                Id = id, UserProfileId = A, Date = new DateTime(2030, 3, day, 0, 0, 0, DateTimeKind.Utc), PlanItemId = item ?? "item-" + id,
                ActivityType = type, Language = language, EstimatedMinutes = 13, IsArchived = archived,
            };
            db.DailyPlanCompletions.AddRange(Row("review", 10, "DailyReview"), Row("reading", 10, "Reading"),
                Row("german", 10, "DailyReview", "German"), Row("tile", 10, "DailyReview", item: "adhoc-2"), Row("old", 10, "DailyReview", archived: true));
            return Task.CompletedTask;
        });
        IDailyReviewStore store = device ? Device : _h.EfDailyReviews(A);
        Task<List<string>> Done() => _h.QueryAsync(A,
            "SELECT \"Id\" FROM \"DailyPlanCompletion\" WHERE \"IsCompleted\" = 1 AND substr(\"Date\", 1, 10) = '2030-03-10' ORDER BY 1", r => r.Str("Id"));

        var session = await WorkAsync(store, A, On(10));

        Assert.True(session.State.Finished);
        // The tile row the seed holds was done already.
        Assert.Equal(["1adhoc-1", "review"], await Done());
    }

    [Fact]
    public async Task Todays_misses_are_offered_once_the_plan_is_finished_and_a_quick_pass_changes_no_visit()
    {
        await SeedAsync(A);
        await _h.SeedAsync(A, db =>
        {
            db.DailyPlanCompletions.Add(new DailyPlanCompletion
            {
                Id = "today", UserProfileId = A, Date = new DateTime(2030, 3, 10, 0, 0, 0, DateTimeKind.Utc), PlanItemId = "today",
                ActivityType = "Reading", Language = "Korean", IsCompleted = false, EstimatedMinutes = 10,
            });
            db.VocabularyLearningContexts.Add(new VocabularyLearningContext
            {
                Id = "miss-today", VocabularyProgressId = "p1cup", Activity = "VocabularyQuiz", InputMode = "Text", WasCorrect = false, LearnedAt = At(10, 16),
            });
            return Task.CompletedTask;
        });
        Assert.False((await SameOnBothAsync(A, On(10))).OffersQuickPass);
        await _h.SeedAsync(A, db => db.DailyPlanCompletions.Where(row => row.Id == "today").ExecuteUpdateAsync(set => set.SetProperty(row => row.IsCompleted, true)));
        var day = await SameOnBothAsync(A, On(10));
        Assert.True(day.OffersQuickPass);
        Assert.Equal(["1cup"], day.Material.TodaysMisses.Select(word => word.WordId));

        var pass = day.OpenQuickPass();
        while (pass.Current is { } step)
        {
            if (step.Options.IsEmpty)
                pass.DontKnow(5, At(10, 18));
            else
                pass.Choose(0, 5, At(10, 18));
            if (!pass.CanGoOn)
                pass.Type(step.Answers[0], 5, At(10, 18));
            await Device.SaveAsync(A, pass.Next(At(10, 18))!, At(10, 18));
        }
        var after = await SameOnBothAsync(A, On(10));
        Assert.False(after.OffersQuickPass);
        Assert.Equal(["1cup"], after.Material.TodaysMisses.Select(word => word.WordId));
        Assert.Empty(await _h.QueryAsync(A, "SELECT \"Id\" FROM \"DailyReviewWord\"", r => r.Str("Id")));
    }
}
