using SentenceStudio.Services.Plans;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using SentenceStudio.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Services.PlanGeneration;
using SentenceStudio.Services.Progress;
using SentenceStudio.Shared.Models;
using SentenceStudio.Shared.Models.DailyPlanGeneration;
using SentenceStudio.UnitTests;

namespace SentenceStudio.UnitTests.Services.Progress;

public sealed class ProgressServiceFocusVocabularyContractTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly ServiceProvider _provider;
    private readonly FakeLlmPlanGenerationService _llmPlanService;

    private const string UserA = "focus-progress-user-a";

    public ProgressServiceFocusVocabularyContractTests()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        _connection.Open();

        var services = new ServiceCollection();
        services.AddDbContext<ApplicationDbContext>(opt =>
            opt.UseSqlite(_connection)
               .ConfigureWarnings(w =>
                   w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning)));

        var preferences = new Mock<IPreferencesService>();
        preferences.Setup(p => p.Get("active_profile_id", It.IsAny<string>())).Returns(UserA);
        var fileSystem = new Mock<IFileSystemService>();
        fileSystem.Setup(f => f.AppDataDirectory).Returns(Directory.GetCurrentDirectory());

        _llmPlanService = new FakeLlmPlanGenerationService();

        services.AddSingleton(preferences.Object);
        services.AddSingleton(fileSystem.Object);
        services.AddSingleton<ISyncService>(new NoOpSyncService());
        services.AddSingleton(_llmPlanService);
        services.AddSingleton<ILlmPlanGenerationService>(_llmPlanService);
        services.AddLogging(builder => builder.SetMinimumLevel(LogLevel.Debug));

        services.AddScoped<UserProfileRepository>();
        services.AddScoped<LearningResourceRepository>();
        services.AddScoped<SkillProfileRepository>();
        services.AddScoped<UserActivityRepository>();
        services.AddScoped<VocabularyProgressRepository>();
        services.AddScoped<VocabularyLearningContextRepository>();
        services.AddScoped<VocabularyProgressService>();
        services.AddSingleton<ProgressCacheService>();
        services.AddScoped<ProgressService>();

        _provider = services.BuildServiceProvider();

        using var bootstrap = _provider.CreateScope();
        var db = bootstrap.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        db.Database.EnsureCreated();
        db.UserProfiles.Add(new UserProfile
        {
            Id = UserA,
            Name = "Focus Progress User",
            NativeLanguage = "English",
            TargetLanguage = "Korean",
            PreferredSessionMinutes = 30,
            CreatedAt = DateTime.UtcNow,
        });
        db.SaveChanges();
    }

    [Fact]
    public async Task FocusVocabulary_ProgressServiceGenerateTodaysPlanPersistsFocusFacts_SqliteRoundTrip()
    {
        var focusIds = new List<string>
        {
            "focus-progress-word-01",
            "focus-progress-word-02",
            "focus-progress-word-03",
            "focus-progress-word-04",
            "focus-progress-word-05",
        };
        _llmPlanService.Response = CreateFocusResponse(focusIds);

        var generated = await NewService().GenerateTodaysPlanAsync();
        AssertTodaysPlanCarriesFocus(generated, focusIds);

        _provider.GetRequiredService<ProgressCacheService>().InvalidateTodaysPlan(DateTime.UtcNow.Date);
        var reloaded = await NewService().GetCachedPlanAsync(DateTime.UtcNow.Date);

        reloaded.Should().NotBeNull("legacy ProgressService must reconstruct focus facts from DailyPlanCompletion rows");
        AssertTodaysPlanCarriesFocus(reloaded!, focusIds);
    }

    [Fact]
    public async Task AFocusWordThatIsKnownByNow_LeavesTheSteps_ButNotTheDaysWords()
    {
        _llmPlanService.Response = CreateFocusResponse(["word-1", "word-2", "word-3", "word-4", "word-5"]);
        await NewService().GenerateTodaysPlanAsync();
        using (var scope = _provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.VocabularyWords.Add(new VocabularyWord { Id = "word-2", UserProfileId = UserA, TargetLanguageTerm = "말", NativeLanguageTerm = "word" });
            db.VocabularyProgresses.Add(new VocabularyProgress { Id = "p", VocabularyWordId = "word-2", UserId = UserA, VerificationState = VerificationStatus.Confirmed });
            await db.SaveChangesAsync();
        }

        // Read twice, as the second time it comes from what the first one kept.
        for (var read = 0; read < 2; read++)
        {
            _provider.GetRequiredService<ProgressCacheService>().InvalidateTodaysPlan(DateTime.UtcNow.Date);
            var plan = (await NewService().GetCachedPlanAsync(DateTime.UtcNow.Date))!;
            plan.FocusVocabularyIds.Should().Equal("word-1", "word-3", "word-4", "word-5");
            plan.DayFocusVocabularyIds.Should().Equal(["word-1", "word-2", "word-3", "word-4", "word-5"], "today's mountain shows it filled in");
        }
    }

    // A plan another client made can hold a step this build does not know. Failing on it used to
    // look like "no plan", so a new one was generated and today's steps were archived.
    [Fact]
    public async Task AStepOfAnUnknownTypeIsLeftOutAndTodaysPlanIsNotReplaced()
    {
        var today = DateTime.UtcNow.Date;
        using (var scope = _provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            foreach (var (id, type) in new[] { ("moon", "MoonWalk"), ("read", "Reading") })
                db.DailyPlanCompletions.Add(new DailyPlanCompletion
                {
                    Id = "row-" + id, UserProfileId = UserA, Language = "Korean", Date = today,
                    PlanItemId = id, ActivityType = type, EstimatedMinutes = 10, Priority = id == "moon" ? 1 : 2,
                    CreatedAt = today, UpdatedAt = today,
                });
            await db.SaveChangesAsync();
        }
        _llmPlanService.Response = CreateFocusResponse(["word-1", "word-2", "word-3", "word-4", "word-5"]);

        var first = await NewService().GenerateTodaysPlanAsync();
        var second = await NewService().GenerateTodaysPlanAsync();

        first.Items.Select(item => item.Id).Should().Equal("read");
        second.Items.Select(item => item.Id).Should().Equal("read");
        second.TotalCount.Should().Be(1);
        using var verify = _provider.CreateScope();
        var rows = await verify.ServiceProvider.GetRequiredService<ApplicationDbContext>()
            .DailyPlanCompletions.AsNoTracking().ToListAsync();
        rows.Should().HaveCount(2).And.OnlyContain(row => !row.IsArchived);
    }

    // Generate on a day of nothing but newer steps: the new steps go beside them, and a failure
    // leaves them as they were.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ADayOfOnlyUnknownStepsIsKept_WhetherGeneratingWorksOrNot(bool fails)
    {
        var today = DateTime.UtcNow.Date;
        using (var scope = _provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.DailyPlanCompletions.Add(new DailyPlanCompletion
            {
                Id = "row-moon", UserProfileId = UserA, Language = "Korean", Date = today,
                PlanItemId = "moon", ActivityType = "MoonWalk", EstimatedMinutes = 10, Priority = 1,
                CreatedAt = today, UpdatedAt = today,
            });
            await db.SaveChangesAsync();
        }
        _llmPlanService.Response = CreateFocusResponse(["word-1", "word-2", "word-3", "word-4", "word-5"]);
        _llmPlanService.ThrowOnNextCall = fails;

        (await NewService().GetCachedPlanAsync())!.Items.Should().BeEmpty();
        (await NewService().GenerateTodaysPlanAsync()).Items.Should().HaveCount(fails ? 0 : 2);

        using var verify = _provider.CreateScope();
        (await verify.ServiceProvider.GetRequiredService<ApplicationDbContext>().DailyPlanCompletions
            .AsNoTracking().SingleAsync(row => row.Id == "row-moon")).IsArchived.Should().BeFalse();
    }

    [Fact]
    public async Task AGeneratedPlanWithNoStepThisBuildKnowsFallsBackInsteadOfClearingToday()
    {
        _llmPlanService.Response = CreateFocusResponse(["word-1", "word-2", "word-3", "word-4", "word-5"]);
        foreach (var activity in _llmPlanService.Response.Activities)
            activity.ActivityType = "MoonWalk";

        var plan = await NewService().GenerateTodaysPlanAsync();

        plan.Rationale.Should().BeNull("the fallback plan carries no rationale");
    }

    // A longer study time makes the plan again over the one there is; Regenerate starts the day over.
    [Fact]
    public async Task APlanMadeAgain_KeepsWhatIsDone_AndStaysAsItWasWhenNoneCanBeMade()
    {
        _llmPlanService.Response = CreateFocusResponse(["word-1", "word-2", "word-3", "word-4", "word-5"]);
        var made = await NewService().GenerateTodaysPlanAsync();
        using (var scope = _provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var row = await db.DailyPlanCompletions.SingleAsync(row => row.PlanItemId == made.Items[0].Id);
            (row.IsCompleted, row.CompletedAt, row.MinutesSpent) = (true, DateTime.UtcNow, 7);
            await db.SaveChangesAsync();
        }
        _llmPlanService.Response = CreateFocusResponse(["word-1", "word-2", "word-3", "word-4", "word-5"]);
        _llmPlanService.Response.Activities[1].EstimatedMinutes = 25;

        var again = await NewService().RemakeTodaysPlanAsync();

        again.Items.Select(item => item.Id).Should().Equal(made.Items.Select(item => item.Id));
        (again.Items[0].IsCompleted, again.Items[0].MinutesSpent, again.Items[1].EstimatedMinutes).Should().Be((true, 7, 25));

        // A step one remake drops and the next has again comes back with its minutes.
        var review = _llmPlanService.Response.Activities[0];
        _llmPlanService.Response.Activities.RemoveAt(0);
        (await NewService().RemakeTodaysPlanAsync()).Items.Should().NotContain(item => item.Id == made.Items[0].Id);
        _llmPlanService.Response.Activities.Insert(0, review);
        again = await NewService().RemakeTodaysPlanAsync();
        (await NewService().GetCachedPlanAsync())!.Items.Single(item => item.Id == made.Items[0].Id).Should().Match<DailyPlanItem>(item => item.IsCompleted && item.MinutesSpent == 7);
        _llmPlanService.Pinned.Should().HaveCount(3).And.OnlyContain(resource => resource == null, "these steps have no resource");
        PlanDayRules.KeptResource([Row("b", 2, "r2"), Row("a", 1, "r1"), Row("old", 0, "r0", archived: true), Row("adhoc-x", 0, "r9")]).Should().Be("r1");

        static DailyPlanCompletion Row(string item, int priority, string resource, bool archived = false) =>
            new() { PlanItemId = item, Priority = priority, ResourceId = resource, IsArchived = archived };

        _llmPlanService.ThrowOnNextCall = true;
        var fails = () => NewService().RemakeTodaysPlanAsync();
        await fails.Should().ThrowAsync<Exception>();
        (await NewService().GetCachedPlanAsync())!.Items.Select(item => (item.Id, item.IsCompleted)).Should()
            .Equal(again.Items.Select(item => (item.Id, item.IsCompleted)));
    }

    private ProgressService NewService()
    {
        var scope = _provider.CreateScope();
        return scope.ServiceProvider.GetRequiredService<ProgressService>();
    }

    private static DailyPlanResponse CreateFocusResponse(List<string> focusIds)
    {
        var activities = new List<PlanActivity>
        {
            new()
            {
                ActivityType = "VocabularyReview",
                ResourceId = null,
                SkillId = null,
                EstimatedMinutes = 8,
                Priority = 1,
                VocabWordCount = focusIds.Count,
            },
            new()
            {
                ActivityType = "Cloze",
                ResourceId = null,
                SkillId = "focus-skill",
                EstimatedMinutes = 10,
                Priority = 2,
            },
        };

        foreach (var activity in activities)
        {
            FocusVocabularyContractTestHelpers.SetRequiredFocusVocabularyIds(
                activity,
                focusIds,
                "legacy ProgressService must persist focus IDs from PlanActivity through DailyPlanCompletion");
        }

        return new DailyPlanResponse
        {
            Activities = activities,
            FocusVocabularyIds = focusIds,
            Rationale = "Focus vocabulary progress service contract test",
            Narrative = new PlanNarrative(
                Resources: new List<PlanResourceSummary>(),
                VocabInsight: new VocabInsight(
                    TotalDue: focusIds.Count,
                    ReviewCount: focusIds.Count,
                    NewCount: 0,
                    AverageMastery: 0.25f,
                    StrugglingCategories: new List<TagInsight>(),
                    SampleStrugglingWords: new List<string>(),
                    PatternInsight: "Focus vocabulary progress service contract test",
                    PreviewWords: focusIds.Select(id => new PlanPreviewWord(id, $"target-{id}", $"native-{id}")).ToList()),
                Story: "Focus vocabulary progress service contract test story.",
                FocusAreas: new List<string> { "Focus vocabulary" }),
        };
    }

    private static void AssertTodaysPlanCarriesFocus(TodaysPlan plan, List<string> focusIds)
    {
        FocusVocabularyContractTestHelpers.GetRequiredFocusVocabularyIds(
                plan,
                "TodaysPlan must expose focus vocabulary for the legacy dashboard path")
            .Should().Equal(focusIds);

        FocusVocabularyContractTestHelpers.GetPreviewWordIds(plan.Narrative)
            .Should().Equal(focusIds, "legacy preview words must be derived from focus IDs");

        var alignedItems = plan.Items
            .Where(item => FocusVocabularyContractTestHelpers.IsVocabularyAlignedActivity(item.ActivityType.ToString()))
            .ToList();
        alignedItems.Should().NotBeEmpty();
        foreach (var item in alignedItems)
        {
            FocusVocabularyContractTestHelpers.GetRequiredFocusVocabularyIds(
                    item,
                    $"{item.ActivityType} DailyPlanItem must carry focus IDs after ProgressService reconstruction")
                .Should().Equal(focusIds);
        }
    }

    [Fact]
    public async Task FocusVocabulary_ProgressServicePersistsNarrativeAndRationaleFacts_SqliteRoundTrip()
    {
        var focusIds = new List<string>
        {
            "facts-progress-word-01",
            "facts-progress-word-02",
            "facts-progress-word-03",
            "facts-progress-word-04",
            "facts-progress-word-05",
        };
        _llmPlanService.Response = CreateFocusResponse(focusIds);

        var generated = await NewService().GenerateTodaysPlanAsync();
        generated.Should().NotBeNull();

        using var verifyScope = _provider.CreateScope();
        var db = verifyScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var planRow = await db.DailyPlans
            .FirstOrDefaultAsync(p => p.UserProfileId == UserA && p.Date == DateTime.UtcNow.Date);

        planRow.Should().NotBeNull(
            "ProgressService.InitializePlanCompletionRecordsAsync must persist a DailyPlan row");

        planRow!.FocusVocabularyFacts.Should().NotBeNullOrWhiteSpace(
            "FocusVocabularyFacts must be persisted on the DailyPlan row");

        planRow.NarrativeFacts.Should().NotBeNullOrWhiteSpace(
            "NarrativeFacts must be persisted on the DailyPlan row so the dashboard insight panel and Preview button can render after a reload or sync round-trip");

        planRow.RationaleFacts.Should().NotBeNullOrWhiteSpace(
            "RationaleFacts must be persisted on the DailyPlan row so the rationale text survives a reload or sync round-trip");

        planRow.NarrativeFacts.Should().Contain("\"story\"")
            .And.Contain("\"vocabInsight\"")
            .And.Contain("\"previewWords\"")
            .And.Contain("facts-progress-word-01",
                "the serialized NarrativeFacts must include the PreviewWords derived from the focus vocabulary set, in camelCase (matches PlanService wire format for sync interoperability)");

        planRow.RationaleFacts.Should().Contain("\"resourceSelectionReason\"")
            .And.Contain("Focus vocabulary progress service contract test");
    }

    [Fact]
    public async Task NarrativeFacts_DeserializeViaSharedSerializer_CrossSystemCompatibility_SqliteRoundTrip()
    {
        // This test guards Critical Issue 1 from the /review pass:
        // mobile ProgressService used to serialize PascalCase, webapp PlanService
        // deserializes camelCase + case-sensitive → silently returns NULL narrative.
        // Fix: hoisted PlanFactsSerializer used by BOTH services. This test verifies
        // that whatever ProgressService writes is decipherable by the shared
        // deserializer that PlanService also uses.
        var focusIds = new List<string>
        {
            "interop-word-01",
            "interop-word-02",
            "interop-word-03",
        };
        _llmPlanService.Response = CreateFocusResponse(focusIds);

        var generated = await NewService().GenerateTodaysPlanAsync();
        generated.Should().NotBeNull();

        using var verifyScope = _provider.CreateScope();
        var db = verifyScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var planRow = await db.DailyPlans
            .FirstOrDefaultAsync(p => p.UserProfileId == UserA && p.Date == DateTime.UtcNow.Date);

        planRow.Should().NotBeNull();
        planRow!.NarrativeFacts.Should().NotBeNullOrWhiteSpace();

        // Deserialize through the SAME path PlanService uses.
        var narrativeDto = SentenceStudio.Services.Plans.PlanFactsSerializer
            .DeserializeNarrativeFacts(planRow.NarrativeFacts);

        narrativeDto.Should().NotBeNull(
            "PlanFactsSerializer.DeserializeNarrativeFacts must return a non-null DTO — otherwise the cross-system sync round-trip silently drops the narrative");
        narrativeDto!.Story.Should().NotBeNullOrEmpty(
            "Story must survive serialize→deserialize (was NULL before the casing fix)");
        narrativeDto.VocabInsight.Should().NotBeNull(
            "VocabInsight must survive serialize→deserialize (was NULL before the casing fix)");
        narrativeDto.VocabInsight!.PreviewWords.Should().NotBeNullOrEmpty(
            "PreviewWords must survive serialize→deserialize (count was -1/null before the casing fix)");
        narrativeDto.VocabInsight.PreviewWords!.Should().HaveCount(focusIds.Count);
        narrativeDto.VocabInsight.PreviewWords!.Select(w => w.WordId).Should().Equal(focusIds);

        // Also verify Rationale interoperability.
        planRow.RationaleFacts.Should().NotBeNullOrWhiteSpace();
        var rationale = SentenceStudio.Services.Plans.PlanFactsSerializer
            .DeserializeRationaleFacts(planRow.RationaleFacts);
        rationale.Should().NotBeNull(
            "RationaleFacts must round-trip through the shared deserializer");
        rationale!.ResourceSelectionReason.Should().Contain("Focus vocabulary progress service contract test");

        // And focus vocabulary IDs.
        planRow.FocusVocabularyFacts.Should().NotBeNullOrWhiteSpace();
        var focus = SentenceStudio.Services.Plans.PlanFactsSerializer
            .DeserializeFocusVocabularyFacts(planRow.FocusVocabularyFacts);
        focus.Should().Equal(focusIds);
    }

    /// <summary>
    /// Code review 2026-11-03: the fallback plan gave its Vocabulary Review card a resource
    /// (picked across every learner's mappings). Every client launches that card with no
    /// resource, and the plan-item check compares the two, so it could never start or complete.
    /// </summary>
    [Fact]
    public async Task FallbackPlan_VocabularyReviewCard_CarriesNoResource()
    {
        using (var seed = _provider.CreateScope())
        {
            var db = seed.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.LearningResources.Add(new LearningResource
            {
                // In the learner's target language: untagged content is studied in no language.
                Id = "fallback-resource", Title = "Fallback", UserProfileId = UserA, Language = "Korean"
            });
            for (var i = 0; i < 6; i++)
            {
                var wordId = $"fallback-word-{i}";
                db.VocabularyWords.Add(new VocabularyWord { Id = wordId, TargetLanguageTerm = $"단어{i}", UserProfileId = UserA });
                db.ResourceVocabularyMappings.Add(new ResourceVocabularyMapping
                {
                    Id = $"fallback-map-{i}", ResourceId = "fallback-resource", VocabularyWordId = wordId
                });
                db.VocabularyProgresses.Add(new VocabularyProgress
                {
                    Id = $"fallback-progress-{i}", UserId = UserA, VocabularyWordId = wordId,
                    NextReviewDate = DateTime.UtcNow.AddDays(-2)
                });
            }
            await db.SaveChangesAsync();
        }

        _llmPlanService.ThrowOnNextCall = true;
        var plan = await NewService().GenerateTodaysPlanAsync();

        _llmPlanService.ThrowOnNextCall.Should().BeFalse("the fallback path must have run");
        var card = plan.Items.Should().ContainSingle(
            item => item.ActivityType == PlanActivityType.VocabularyReview).Which;
        card.ResourceId.Should().BeNull();
    }

    [Fact]
    public async Task NarrativeFacts_FallbackPlanDoesNotClobberPreviousFacts_SqliteRoundTrip()
    {
        // This test guards Issue 3 from the /review pass:
        // CreateFallbackPlan constructs a TodaysPlan with null Narrative
        // (exception recovery path). Without the null-coalesce guard, the
        // update branch of InitializePlanCompletionRecordsAsync would write
        // NULL over the previously-persisted facts, destroying user data.
        //
        // Setup requires forcing GenerateTodaysPlanAsync to actually reach the
        // LLM call (not short-circuit via the cache/DB reconstruction path):
        //   - Invalidate the in-memory cache (clears the cache short-circuit at L213)
        //   - Delete DailyPlanCompletion rows (forces ReconstructPlanFromDatabase
        //     to return null at L1294, so GetCachedPlanAsync returns null)
        //   - Keep the DailyPlan row so the UPDATE branch of
        //     InitializePlanCompletionRecordsAsync is the one being tested
        var focusIds = new List<string>
        {
            "preserve-word-01",
            "preserve-word-02",
            "preserve-word-03",
        };

        // 1. First generation succeeds → row gets full facts persisted.
        _llmPlanService.Response = CreateFocusResponse(focusIds);
        await NewService().GenerateTodaysPlanAsync();

        string? originalNarrativeFacts;
        string? originalRationaleFacts;
        string? originalFocusFacts;
        using (var scope1 = _provider.CreateScope())
        {
            var db1 = scope1.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var row1 = await db1.DailyPlans
                .FirstOrDefaultAsync(p => p.UserProfileId == UserA && p.Date == DateTime.UtcNow.Date);
            row1.Should().NotBeNull();
            originalNarrativeFacts = row1!.NarrativeFacts;
            originalRationaleFacts = row1.RationaleFacts;
            originalFocusFacts = row1.FocusVocabularyFacts;
            originalNarrativeFacts.Should().NotBeNullOrWhiteSpace(
                "first generation must persist NarrativeFacts");
            originalRationaleFacts.Should().NotBeNullOrWhiteSpace(
                "first generation must persist RationaleFacts");
            originalFocusFacts.Should().NotBeNullOrWhiteSpace(
                "first generation must persist FocusVocabularyFacts");
        }

        // 2. Delete DailyPlanCompletion rows for today (but KEEP DailyPlan row).
        //    This forces ReconstructPlanFromDatabase to return null on the next
        //    call, which in turn forces GenerateTodaysPlanAsync to invoke the LLM.
        using (var purgeScope = _provider.CreateScope())
        {
            var purgeDb = purgeScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var today = DateTime.UtcNow.Date;
            var rows = await purgeDb.DailyPlanCompletions
                .Where(c => c.UserProfileId == UserA && c.Date == today)
                .ToListAsync();
            purgeDb.DailyPlanCompletions.RemoveRange(rows);
            await purgeDb.SaveChangesAsync();
            rows.Should().NotBeEmpty("first generation must have created completion rows");

            // Sanity: confirm DailyPlan row STILL exists (no cascade delete).
            var planStillThere = await purgeDb.DailyPlans
                .FirstOrDefaultAsync(p => p.UserProfileId == UserA && p.Date == today);
            planStillThere.Should().NotBeNull(
                "DailyPlan row must survive DailyPlanCompletion deletion (no FK cascade) — " +
                "otherwise the update branch we're testing is unreachable");
            planStillThere!.NarrativeFacts.Should().Be(originalNarrativeFacts,
                "DailyPlan.NarrativeFacts must still be intact after deleting completion rows");
        }

        // 3. Force LLM failure → second generation falls back to GenerateFallbackPlanAsync,
        //    which constructs TodaysPlan with null Narrative + null Rationale + null FocusVocabularyIds.
        _llmPlanService.ThrowOnNextCall = true;
        _provider.GetRequiredService<ProgressCacheService>().InvalidateTodaysPlan(DateTime.UtcNow.Date);
        await NewService().GenerateTodaysPlanAsync();

        // 3a. Verify the throw was actually consumed (proves the LLM call happened
        //     and the fallback path was entered — without this, the test could
        //     silently pass via the cache reconstruction short-circuit).
        _llmPlanService.ThrowOnNextCall.Should().BeFalse(
            "ThrowOnNextCall should be reset to false after the LLM throws — " +
            "if it's still true, the LLM was never called and the fallback path was never exercised");

        // 4. Verify the row STILL has the original facts — they must not be clobbered.
        using var verifyScope = _provider.CreateScope();
        var db = verifyScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var planRow = await db.DailyPlans
            .FirstOrDefaultAsync(p => p.UserProfileId == UserA && p.Date == DateTime.UtcNow.Date);

        planRow.Should().NotBeNull();
        planRow!.NarrativeFacts.Should().Be(originalNarrativeFacts,
            "fallback path must NOT clobber previously-persisted NarrativeFacts with NULL");
        planRow.RationaleFacts.Should().Be(originalRationaleFacts,
            "fallback path must NOT clobber previously-persisted RationaleFacts with NULL");
        planRow.FocusVocabularyFacts.Should().Be(originalFocusFacts,
            "fallback path must NOT clobber previously-persisted FocusVocabularyFacts with NULL");
    }

    [Fact]
    public async Task FocusVocabulary_ReconstructionFallsBackToPreviewWords_WhenDailyPlanRowMissing_SqliteRoundTrip()
    {
        // GUARD: User-reported bug — "Preview plan vocabulary" shows 20 words but
        // the Vocabulary Quiz shows totally different words.
        //
        // Repro scenario (matches squad-jayne case on iOS sim 2026-06-09):
        //   • Mobile DB has DailyPlanCompletion rows (synced down) but NO DailyPlan
        //     row (out-of-order sync, or generated before AddFocusVocabularyFacts).
        //   • NarrativeJson.PreviewWords IS present (20 words) — that's what powers
        //     the dashboard insight and Preview button.
        //   • Without this fallback, ReconstructPlanFromDatabase reads NULL focus
        //     facts → returns empty FocusVocabularyIds → activity URL omits them →
        //     VocabQuiz falls back to legacy selection → DIFFERENT words.
        //
        // Fix: when planFocusVocabularyIds is empty AND narrative has PreviewWords,
        // hydrate from narrative so the reconstructed plan items carry the same
        // word set the preview shows.
        var focusIds = new List<string>
        {
            "preview-fallback-word-01",
            "preview-fallback-word-02",
            "preview-fallback-word-03",
            "preview-fallback-word-04",
            "preview-fallback-word-05",
        };

        // 1) Generate normally so completion rows + narrative get written.
        _llmPlanService.Response = CreateFocusResponse(focusIds);
        await NewService().GenerateTodaysPlanAsync();

        // 2) Simulate the bug-state on disk: DailyPlan row missing entirely
        //    (just like squad-jayne's local SQLite on the iOS sim).
        using (var purgeScope = _provider.CreateScope())
        {
            var purgeDb = purgeScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var today = DateTime.UtcNow.Date;
            var rows = await purgeDb.DailyPlans
                .Where(p => p.UserProfileId == UserA && p.Date == today)
                .ToListAsync();
            purgeDb.DailyPlans.RemoveRange(rows);
            await purgeDb.SaveChangesAsync();
            rows.Should().NotBeEmpty(
                "first generation must have created a DailyPlan row — otherwise this test " +
                "is not exercising the deletion path");

            // Confirm DailyPlanCompletion rows are still present (the bug requires them).
            var completions = await purgeDb.DailyPlanCompletions
                .Where(c => c.UserProfileId == UserA && c.Date == today)
                .ToListAsync();
            completions.Should().NotBeEmpty(
                "DailyPlanCompletion rows must remain for ReconstructPlanFromDatabase " +
                "to find anything to reconstruct from");
            completions.First().NarrativeJson.Should().NotBeNullOrWhiteSpace(
                "NarrativeJson must be present on completion rows — that is the data " +
                "source the fallback hydration reads from");
        }

        // 3) Force reconstruction path via cache invalidation + fresh service call.
        _provider.GetRequiredService<ProgressCacheService>().InvalidateTodaysPlan(DateTime.UtcNow.Date);
        var reconstructed = await NewService().GetCachedPlanAsync(DateTime.UtcNow.Date);

        reconstructed.Should().NotBeNull(
            "ReconstructPlanFromDatabase must produce a plan from DailyPlanCompletion rows " +
            "even when the DailyPlan row is missing");

        FocusVocabularyContractTestHelpers.GetRequiredFocusVocabularyIds(
                reconstructed!,
                "reconstruction must hydrate TodaysPlan.FocusVocabularyIds from narrative " +
                "PreviewWords when DailyPlan.FocusVocabularyFacts is null — otherwise " +
                "the Vocabulary Quiz launched from the dashboard will receive empty " +
                "FocusVocabularyIds and pick different words than the Preview shows")
            .Should().BeEquivalentTo(focusIds);

        var vocabReview = reconstructed!.Items
            .FirstOrDefault(item => FocusVocabularyContractTestHelpers.IsVocabularyAlignedActivity(
                item.ActivityType.ToString()));
        vocabReview.Should().NotBeNull(
            "reconstructed plan must include a VocabularyReview item for this assertion to be meaningful");
        FocusVocabularyContractTestHelpers.GetRequiredFocusVocabularyIds(
                vocabReview!,
                "VocabularyReview PlanItem must carry the same focus IDs as the " +
                "dashboard preview — this is the assertion that directly maps to the " +
                "user-reported bug ('the words in the Quiz don't match the words in the Preview')")
            .Should().BeEquivalentTo(focusIds);
    }

    [Fact]
    public async Task Reconstruction_ReadsNarrativeFromPlanRow_WhenCompletionRowsCarryNone_SqliteRoundTrip()
    {
        // A plan made on a phone (PlanDayRules.NewCompletionRow) or by the API's PlanService
        // keeps its narrative only on the DailyPlan row; its completion rows have no
        // NarrativeJson. The web's Guided card shows "Preview plan vocabulary" and the words in
        // review from the narrative, so it must come back for such a plan too (issue 896).
        var focusIds = new List<string>
        {
            "plan-row-narrative-word-01",
            "plan-row-narrative-word-02",
            "plan-row-narrative-word-03",
        };
        _llmPlanService.Response = CreateFocusResponse(focusIds);
        await NewService().GenerateTodaysPlanAsync();

        using (var scope = _provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var today = DateTime.UtcNow.Date;
            var completions = await db.DailyPlanCompletions
                .Where(c => c.UserProfileId == UserA && c.Date == today)
                .ToListAsync();
            completions.Should().NotBeEmpty();
#pragma warning disable CS0618 // the legacy column a device-made plan leaves empty
            foreach (var completion in completions)
                completion.NarrativeJson = null;
#pragma warning restore CS0618
            await db.SaveChangesAsync();
        }

        _provider.GetRequiredService<ProgressCacheService>().InvalidateTodaysPlan(DateTime.UtcNow.Date);
        var reconstructed = await NewService().GetCachedPlanAsync(DateTime.UtcNow.Date);

        reconstructed.Should().NotBeNull();
        reconstructed!.Narrative.Should().NotBeNull(
            "the narrative is on the DailyPlan row's NarrativeFacts, as the native apps read it");
        reconstructed.Narrative!.VocabInsight.Should().NotBeNull();
        reconstructed.Narrative.VocabInsight!.PreviewWords.Select(word => word.WordId)
            .Should().BeEquivalentTo(focusIds);
    }

    [Fact]
    public async Task Reconstruction_CarriesResourceTitles_OwnerScoped_SqliteRoundTrip()
    {
        // A reconstructed plan's items name their resources, so the web's Guided card shows
        // the resource title (issue 901). Only the active profile's own resource supplies one.
        const string OtherUser = "focus-progress-user-b";
        using (var scope = _provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.UserProfiles.Add(new UserProfile
            {
                Id = OtherUser,
                Name = "Other User",
                NativeLanguage = "English",
                TargetLanguage = "Korean",
                CreatedAt = DateTime.UtcNow,
            });
            db.LearningResources.Add(new LearningResource
            {
                Id = "own-resource",
                Title = "Own resource title",
                UserProfileId = UserA,
                Language = "Korean",
            });
            db.LearningResources.Add(new LearningResource
            {
                Id = "other-resource",
                Title = "Other user's resource title",
                UserProfileId = OtherUser,
                Language = "Korean",
            });
            await db.SaveChangesAsync();
        }

        _llmPlanService.Response = CreateFocusResponse(new List<string> { "title-word-01" });
        await NewService().GenerateTodaysPlanAsync();

        using (var scope = _provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var today = DateTime.UtcNow.Date;
            var completions = await db.DailyPlanCompletions
                .Where(c => c.UserProfileId == UserA && c.Date == today)
                .OrderBy(c => c.Priority)
                .ToListAsync();
            completions.Should().HaveCountGreaterThan(1);
            completions[0].ResourceId = "own-resource";
            completions[1].ResourceId = "other-resource";
            await db.SaveChangesAsync();
        }

        _provider.GetRequiredService<ProgressCacheService>().InvalidateTodaysPlan(DateTime.UtcNow.Date);
        var reconstructed = await NewService().GetCachedPlanAsync(DateTime.UtcNow.Date);

        reconstructed.Should().NotBeNull();
        var items = reconstructed!.Items.OrderBy(i => i.Priority).ToList();
        items[0].ResourceTitle.Should().Be("Own resource title");
        items[1].ResourceTitle.Should().BeNull("another user's resource title is never read");
        reconstructed.ResourceTitles.Should().Be("Own resource title");
    }

    [Fact]
    public async Task Reconstruction_ReadsRationaleFromPlanRow_WhenCompletionRowsCarryNone_SqliteRoundTrip()
    {
        // A plan made on a phone or by the API's PlanService keeps its rationale only on the
        // DailyPlan row's RationaleFacts. The web's Guided card explains the plan with it
        // (issue 900), so it must come back for such a plan too.
        _llmPlanService.Response = CreateFocusResponse(new List<string> { "plan-row-rationale-word-01" });
        await NewService().GenerateTodaysPlanAsync();

        using (var scope = _provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var today = DateTime.UtcNow.Date;
            var completions = await db.DailyPlanCompletions
                .Where(c => c.UserProfileId == UserA && c.Date == today)
                .ToListAsync();
            completions.Should().NotBeEmpty();
#pragma warning disable CS0618 // the legacy column a device-made plan leaves empty
            foreach (var completion in completions)
                completion.Rationale = string.Empty;
#pragma warning restore CS0618
            await db.SaveChangesAsync();
        }

        _provider.GetRequiredService<ProgressCacheService>().InvalidateTodaysPlan(DateTime.UtcNow.Date);
        var reconstructed = await NewService().GetCachedPlanAsync(DateTime.UtcNow.Date);

        reconstructed.Should().NotBeNull();
        reconstructed!.Rationale.Should().Be("Focus vocabulary progress service contract test",
            "the rationale is on the DailyPlan row's RationaleFacts, as the native apps read it");
    }

    public void Dispose()
    {
        _provider.Dispose();
        _connection.Close();
        _connection.Dispose();
    }

    private sealed class FakeLlmPlanGenerationService : ILlmPlanGenerationService
    {
        public DailyPlanResponse? Response { get; set; }

        public bool ThrowOnNextCall { get; set; }

        public List<string?> Pinned { get; } = [];

        public Task<DailyPlanResponse?> GeneratePlanAsync(string? resourceId, CancellationToken ct)
        {
            Pinned.Add(resourceId);
            return GeneratePlanAsync(ct);
        }

        public Task<DailyPlanResponse?> GeneratePlanAsync(CancellationToken ct = default)
        {
            if (ThrowOnNextCall)
            {
                ThrowOnNextCall = false;
                throw new InvalidOperationException("Simulated LLM failure for fallback path test");
            }
            return Task.FromResult(Response);
        }
    }
}
