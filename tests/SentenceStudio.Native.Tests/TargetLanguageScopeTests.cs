using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Data;
using SentenceStudio.Native;
using SentenceStudio.Services;
using SentenceStudio.Services.PlanGeneration;
using SentenceStudio.Services.Plans;
using SentenceStudio.Shared.Models;
using SentenceStudio.Shared.Models.Numbers;

namespace SentenceStudio.Native.Tests;

/// <summary>
/// "If I select German I should only be doing German whether guided or self study. If I go into
/// any activity it should be German content." (the Captain, 2026-12-15). One learner holds Korean,
/// German and untagged content on real SQLite; each study path reads only the target language's,
/// untagged content is in no language, and a second learner's German content stays theirs.
/// </summary>
public sealed class TargetLanguageScopeTests
{
    private const string UserA = NativeSliceFixture.UserA;
    private const string UserB = NativeSliceFixture.UserB;
    // The fixture's own day (its IPlanDateContext).
    private static readonly DateTime Today = new(2026, 9, 28, 10, 0, 0, DateTimeKind.Utc);

    // Owner A: the fixture's Korean resource with word-A-0..3, plus these.
    private const string GermanResource = "res-de-a";
    private const string UntaggedResource = "res-none-a";
    private const string GermanWord = "de-1";              // Language "German"
    private const string GermanByResource = "de-2";        // no language; only in the German resource
    private const string KoreanByResource = "ko-fallback"; // blank language; in the Korean resource
    private const string UntaggedWord = "none-1";          // no language; only in the untagged resource
    private const string KoreanSkill = "skill-ko-a";
    private const string GermanSkill = "skill-de-a";
    private const string UntaggedSkill = "skill-none-a";

    [Fact]
    public void Rule_ComparesTrimmedIgnoringCase_AndUntaggedContentIsInNoLanguage()
    {
        Assert.True(TargetLanguageScope.Matches(" german ", "German"));
        Assert.False(TargetLanguageScope.Matches(null, "German"));
        Assert.False(TargetLanguageScope.Matches("  ", "German"));
        Assert.False(TargetLanguageScope.Matches("Korean", "German"));

        var german = new LearningResource { Language = "German" };
        var smartKorean = new LearningResource { Language = "Korean", IsSmartResource = true };
        Assert.True(TargetLanguageScope.IsWordIn(null, [german], "german"));
        Assert.True(TargetLanguageScope.IsWordIn("", [german], "German"));
        // A word's own language wins over its resource's.
        Assert.False(TargetLanguageScope.IsWordIn("Korean", [german], "German"));
        // A smart list's stored language gives a word none.
        Assert.False(TargetLanguageScope.IsWordIn(null, [smartKorean], "Korean"));
        Assert.False(TargetLanguageScope.IsWordIn(null, Array.Empty<string?>(), "Korean"));
        // No target language recorded: nothing is scoped.
        Assert.True(TargetLanguageScope.IsWordIn(null, Array.Empty<string?>(), null));
        Assert.True(TargetLanguageScope.IsResourceIn(smartKorean, "German"));
        Assert.False(TargetLanguageScope.IsSkillIn(new SkillProfile { Language = "" }, "Korean"));
    }

    [Fact]
    public async Task Queries_KeepToTheTargetLanguage_WithTheResourceFallback_AndPerOwner()
    {
        using var fixture = await SeedAsync();
        using var scope = fixture.Scope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        Assert.Equal("Korean", await TargetLanguageQueries.ForOwnerAsync(db, UserA));
        Assert.Equal(
            Sorted([.. KoreanWords, KoreanByResource]),
            await WordIdsAsync(db.VocabularyWords.OwnedBy(UserA).InLanguage("Korean")));
        Assert.Equal(
            [GermanWord, GermanByResource],
            await WordIdsAsync(db.VocabularyWords.OwnedBy(UserA).InLanguage(" german")));
        Assert.Equal(
            Sorted(GermanResource, "smart-a"),
            (await db.LearningResources.Where(r => r.UserProfileId == UserA).InLanguage("German")
                .Select(r => r.Id).ToListAsync()).Order(StringComparer.Ordinal).ToArray());
        Assert.Equal([GermanSkill],
            await db.SkillProfiles.Where(s => s.UserProfileId == UserA).InLanguage("German")
                .Select(s => s.Id).ToArrayAsync());
        // The untagged resource gives no language to switch to.
        Assert.Equal(["German", "Korean"],
            (await TargetLanguageQueries.ContentLanguagesAsync(db, UserA)).Order(StringComparer.Ordinal).ToArray());
        // Owner B's German words are never A's.
        Assert.DoesNotContain(
            await WordIdsAsync(db.VocabularyWords.OwnedBy(UserA).InLanguage("German")),
            id => id.StartsWith("b-", StringComparison.Ordinal));
    }

    [Fact]
    public async Task CountsAndQueues_FollowTheTargetLanguage()
    {
        using var fixture = await SeedAsync();
        var progress = fixture.Provider.GetRequiredService<VocabularyProgressRepository>();
        var resources = fixture.Provider.GetRequiredService<LearningResourceRepository>();
        var cutoff = Today.AddDays(1);

        // Korean: five words (word-A-0 due), the German and untagged ones not counted.
        Assert.Equal((4, 0, 0, 1, 0), await progress.GetVocabSummaryCountsAsync(UserA));
        Assert.Equal([KoreanWords[0]], (await progress.GetDueVocabularyAsync(cutoff, UserA))
            .Select(row => row.VocabularyWordId).ToArray());
        Assert.Equal(1, await progress.GetDueVocabCountAsync(cutoff, UserA));
        Assert.Equal(Sorted([.. KoreanWords.Skip(1), KoreanByResource]),
            (await progress.GetUnseenMappedVocabularyAsync(UserA, 20))
                .Select(row => row.VocabularyWordId).Order(StringComparer.Ordinal).ToArray());
        Assert.Equal(0.5, await progress.GetSuccessRate7dAsync(UserA));
        var stats = await progress.GetResourceWordStatsAsync(UserA,
            [fixture.ResourceId(UserA), GermanResource, UntaggedResource]);
        Assert.Equal(5, stats[fixture.ResourceId(UserA)].Words);
        Assert.Equal(0, stats[GermanResource].Words);
        Assert.Equal(0, stats[UntaggedResource].Words);
        Assert.Equal(5, (await progress.GetVocabularyCountsAsync(UserA)).AllOwned);

        await SetTargetAsync(fixture, UserA, "German");

        Assert.Equal((1, 0, 0, 1, 0), await progress.GetVocabSummaryCountsAsync(UserA));
        Assert.Equal([GermanWord], (await progress.GetDueVocabularyAsync(cutoff, UserA))
            .Select(row => row.VocabularyWordId).ToArray());
        Assert.Equal([GermanByResource], (await progress.GetUnseenMappedVocabularyAsync(UserA, 20))
            .Select(row => row.VocabularyWordId).ToArray());
        Assert.Equal(1.0, await progress.GetSuccessRate7dAsync(UserA));
        stats = await progress.GetResourceWordStatsAsync(UserA, [fixture.ResourceId(UserA), GermanResource]);
        Assert.Equal(0, stats[fixture.ResourceId(UserA)].Words);
        Assert.Equal(2, stats[GermanResource].Words);
        Assert.Equal(Sorted(GermanWord, GermanByResource),
            (await resources.GetVocabularyWordsInTargetLanguageAsync(UserA))
                .Select(word => word.Id).Order(StringComparer.Ordinal).ToArray());

        // Owner B (German too) counts only their own word.
        Assert.Equal((0, 0, 0, 1, 0), await progress.GetVocabSummaryCountsAsync(UserB));
        Assert.Equal(["b-de"], (await progress.GetDueVocabularyAsync(cutoff, UserB))
            .Select(row => row.VocabularyWordId).ToArray());
    }

    [Fact]
    public async Task Plan_PicksOnlyTheTargetLanguagesResourceWordsAndSkill_AndNumbersOnlyInKorean()
    {
        using var fixture = await SeedAsync(realPlanGenerator: true);
        var builder = fixture.Provider.GetRequiredService<DeterministicPlanBuilder>();
        var request = new PlanBuildRequest { UserProfileId = UserA, AllowWrites = false };

        var korean = await builder.BuildPlanAsync(request);
        Assert.NotNull(korean);
        Assert.Equal(fixture.ResourceId(UserA), korean!.PrimaryResource!.Id);
        Assert.Equal(KoreanSkill, korean.PrimarySkill!.Id);
        Assert.All(korean.FocusVocabularyIds, id =>
            Assert.Contains(id, (string[])[.. KoreanWords, KoreanByResource]));
        Assert.Contains(korean.Activities, activity => activity.ActivityType == "NumberDrill");

        await SetTargetAsync(fixture, UserA, "German");
        var german = await builder.BuildPlanAsync(request);

        Assert.NotNull(german);
        Assert.Equal(GermanResource, german!.PrimaryResource!.Id);
        Assert.Equal(GermanSkill, german.PrimarySkill!.Id);
        Assert.Equal([GermanWord, GermanByResource], german.FocusVocabularyIds);
        Assert.DoesNotContain(german.Activities, activity => activity.ActivityType == "NumberDrill");
        Assert.All(german.Activities.Where(activity => activity.SkillId is not null),
            activity => Assert.Equal(GermanSkill, activity.SkillId));
        Assert.All(german.Activities.Where(activity => activity.ResourceId is not null),
            activity => Assert.Equal(GermanResource, activity.ResourceId));

        // A focus word kept from the Korean plan is not studied in German.
        var focused = await builder.BuildPlanAsync(request with
        {
            FocusVocabularyWordIds = [KoreanWords[0], GermanWord]
        });
        Assert.Equal([GermanWord], focused!.FocusVocabularyIds);
    }

    [Fact]
    public async Task SelfStudy_OffersTheTargetLanguagesResourcesAndSkills_AndDropsASavedChoiceFromAnother()
    {
        using var fixture = await SeedAsync();
        fixture.Activate(UserA);
        var dashboard = fixture.Dashboard;
        dashboard.SetMode(NativeDashboardMode.ChooseOwn);

        var korean = (await dashboard.LoadAsync()).ChooseOwn!;
        Assert.Equal(Sorted("smart-a", fixture.ResourceId(UserA)),
            korean.Resources.Select(option => option.Id).Order(StringComparer.Ordinal).ToArray());
        Assert.Equal([KoreanSkill], korean.Skills.Select(option => option.Id).ToArray());
        // The Guided card's skill sheet shows the description the option carries.
        Assert.Equal("About " + KoreanSkill, korean.Skills[0].Description);
        ChooseOwnSelectionPreferences.Save(fixture.Preferences, UserA,
            new ChooseOwnSelection([fixture.ResourceId(UserA)], KoreanSkill));

        await SetTargetAsync(fixture, UserA, "German");
        var german = (await dashboard.LoadAsync()).ChooseOwn!;

        Assert.Equal(Sorted(GermanResource, "smart-a"),
            german.Resources.Select(option => option.Id).Order(StringComparer.Ordinal).ToArray());
        Assert.Equal([GermanSkill], german.Skills.Select(option => option.Id).ToArray());
        Assert.Empty(german.SelectedResourceIds);
        Assert.Null(german.SelectedSkillId);
        // Only the preference changed: the Korean content is all still stored.
        using var scope = fixture.Scope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.True(await db.LearningResources.AnyAsync(r => r.Id == fixture.ResourceId(UserA)));
        Assert.True(await db.SkillProfiles.AnyAsync(s => s.Id == KoreanSkill));
    }

    [Fact]
    public async Task QuizLaunch_RefusesAFocusWordOutsideTheTargetLanguage()
    {
        using var fixture = await SeedAsync();
        fixture.Activate(UserA);
        var launches = fixture.Provider.GetRequiredService<NativeQuizLaunchService>();

        Assert.NotNull(await launches.CreateChooseOwnAsync(UserA, [], null,
            focusVocabularyIds: [KoreanWords[0], KoreanByResource]));
        Assert.Null(await launches.CreateChooseOwnAsync(UserA, [], null,
            focusVocabularyIds: [GermanWord]));
        Assert.Null(await launches.CreateChooseOwnAsync(UserA, [], null,
            focusVocabularyIds: [UntaggedWord]));

        await SetTargetAsync(fixture, UserA, "German");
        Assert.NotNull(await launches.CreateChooseOwnAsync(UserA, [], null,
            focusVocabularyIds: [GermanWord, GermanByResource]));
        Assert.Null(await launches.CreateChooseOwnAsync(UserA, [], null,
            focusVocabularyIds: [KoreanWords[0]]));
    }

    [Fact]
    public async Task MinimalPairs_ListAndPractiseOnlyTheTargetLanguagesPairs()
    {
        using var fixture = await SeedAsync();
        var store = fixture.Provider.GetRequiredService<NativeMinimalPairStore>();
        var koreanPair = await store.CreatePairAsync(UserA, KoreanWords[0], KoreanWords[1], null, default);
        var germanPair = await store.CreatePairAsync(UserA, GermanWord, GermanByResource, null, default);
        Assert.NotNull(koreanPair);
        Assert.NotNull(germanPair);

        Assert.Equal([koreanPair!.Id], (await store.ListPairsAsync(UserA, default)).Select(p => p.Id));
        Assert.Empty(await store.GetPairsAsync(UserA, [germanPair!.Id], default));
        Assert.DoesNotContain(await store.ListWordsAsync(UserA, default), word => word.Id == GermanWord);

        await SetTargetAsync(fixture, UserA, "German");

        Assert.Equal([germanPair.Id], (await store.ListPairsAsync(UserA, default)).Select(p => p.Id));
        Assert.Single(await store.GetPairsAsync(UserA, [germanPair.Id, koreanPair.Id], default));
        Assert.Equal(Sorted(GermanWord, GermanByResource),
            (await store.ListWordsAsync(UserA, default)).Select(word => word.Id).Order(StringComparer.Ordinal));
        // Both pairs are still stored.
        using var scope = fixture.Scope();
        Assert.Equal(2, await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
            .MinimalPairs.CountAsync());
    }

    [Fact]
    public async Task SmartList_RefillsWithTheTargetLanguagesWords()
    {
        using var fixture = await SeedAsync();
        fixture.Activate(UserA);
        using var scope = fixture.Scope();
        var smart = ActivatorUtilities.CreateInstance<SmartResourceService>(scope.ServiceProvider);

        await smart.RefreshSmartResourceAsync("smart-a", UserA);
        Assert.Equal([KoreanWords[0]], await ListWordsAsync(fixture, "smart-a"));

        await SetTargetAsync(fixture, UserA, "German");
        await smart.RefreshSmartResourceAsync("smart-a", UserA);
        Assert.Equal([GermanWord], await ListWordsAsync(fixture, "smart-a"));
    }

    private static string[] Sorted(params string[] ids) => [.. ids.Order(StringComparer.Ordinal)];

    private static readonly string[] KoreanWords =
        [.. Enumerable.Range(0, 4).Select(i => $"word-{UserA}-{i}")];

    private static async Task<NativeSliceFixture> SeedAsync(bool realPlanGenerator = false)
    {
        var fixture = new NativeSliceFixture(realPlanGenerator: realPlanGenerator);
        await fixture.SeedAsync(UserA);
        await fixture.SeedAsync(UserB, wordCount: 0);
        using var scope = fixture.Scope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        // A long session so a plan reaches its closer.
        await db.UserProfiles.Where(p => p.Id == UserA)
            .ExecuteUpdateAsync(set => set.SetProperty(p => p.PreferredSessionMinutes, 45));
        db.LearningResources.AddRange(
            Resource(GermanResource, UserA, "German"),
            Resource(UntaggedResource, UserA, null),
            new LearningResource
            {
                Id = "smart-a", UserProfileId = UserA, Title = "Daily Review",
                MediaType = "Smart Vocabulary List", Language = "Korean", IsSmartResource = true,
                SmartResourceType = SmartResourceService.SmartResourceType_DailyReview,
                CreatedAt = Today, UpdatedAt = Today
            },
            Resource("res-de-b", UserB, "German"));
        db.VocabularyWords.AddRange(
            Word(GermanWord, UserA, "German"),
            Word(GermanByResource, UserA, null),
            Word(KoreanByResource, UserA, " "),
            Word(UntaggedWord, UserA, null),
            Word("b-de", UserB, "German"));
        db.ResourceVocabularyMappings.AddRange(
            Map(GermanResource, GermanWord), Map(GermanResource, GermanByResource),
            Map(fixture.ResourceId(UserA), KoreanByResource),
            Map(UntaggedResource, UntaggedWord),
            Map("res-de-b", "b-de"));
        db.SkillProfiles.AddRange(
            Skill(KoreanSkill, UserA, "Korean"), Skill(GermanSkill, UserA, "German"),
            Skill(UntaggedSkill, UserA, ""), Skill("skill-de-b", UserB, "German"));
        // Due: one Korean, one German and one untagged word; practised this week, the Korean
        // word half right and the German one all right.
        db.VocabularyProgresses.AddRange(
            Due(KoreanWords[0], UserA, correct: 1), Due(GermanWord, UserA, correct: 2),
            Due(UntaggedWord, UserA, correct: 0), Due("b-de", UserB, correct: 2));
        db.NumberMasteryProgresses.Add(new NumberMasteryProgress
        {
            UserProfileId = UserA, LanguageCode = "ko", ContextCode = "age", Bucket = "1-10",
            DueDate = Today.AddDays(-1)
        });
        await db.SaveChangesAsync();
        await SetTargetAsync(fixture, UserB, "German");
        return fixture;
    }

    private static LearningResource Resource(string id, string owner, string? language) => new()
    {
        Id = id, UserProfileId = owner, Title = id, Language = language,
        MediaType = "Vocabulary List", CreatedAt = Today, UpdatedAt = Today
    };

    private static VocabularyWord Word(string id, string owner, string? language) => new()
    {
        Id = id, UserProfileId = owner, TargetLanguageTerm = "t-" + id, NativeLanguageTerm = "n-" + id,
        Language = language, CreatedAt = Today, UpdatedAt = Today
    };

    private static ResourceVocabularyMapping Map(string resource, string word) => new()
    {
        Id = $"map-{resource}-{word}", ResourceId = resource, VocabularyWordId = word
    };

    private static SkillProfile Skill(string id, string owner, string language) => new()
    {
        Id = id, UserProfileId = owner, Title = id, Description = "About " + id, Language = language,
        CreatedAt = Today, UpdatedAt = Today
    };

    private static VocabularyProgress Due(string word, string owner, int correct) => new()
    {
        Id = "progress-" + word, VocabularyWordId = word, UserId = owner, MasteryScore = 0.3f,
        TotalAttempts = 2, CorrectAttempts = correct, NextReviewDate = Today.AddDays(-1),
        LastPracticedAt = DateTime.UtcNow.AddDays(-1), ReviewInterval = 1, EaseFactor = 2.5f,
        CreatedAt = Today, UpdatedAt = Today
    };

    private static async Task SetTargetAsync(NativeSliceFixture fixture, string owner, string language)
    {
        using var scope = fixture.Scope();
        await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().UserProfiles
            .Where(profile => profile.Id == owner)
            .ExecuteUpdateAsync(set => set.SetProperty(profile => profile.TargetLanguage, language));
    }

    private static async Task<string[]> WordIdsAsync(IQueryable<VocabularyWord> words) =>
        (await words.Select(word => word.Id).ToListAsync()).Order(StringComparer.Ordinal).ToArray();

    private static async Task<string[]> ListWordsAsync(NativeSliceFixture fixture, string listId)
    {
        using var scope = fixture.Scope();
        return (await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
                .ResourceVocabularyMappings.Where(m => m.ResourceId == listId)
                .Select(m => m.VocabularyWordId).ToListAsync())
            .Order(StringComparer.Ordinal).ToArray();
    }
}
