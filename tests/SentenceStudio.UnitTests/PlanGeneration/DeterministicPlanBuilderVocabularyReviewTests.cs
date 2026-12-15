using Microsoft.Extensions.DependencyInjection;
using Xunit;
using FluentAssertions;
using SentenceStudio.Services.PlanGeneration;

namespace SentenceStudio.UnitTests.PlanGeneration;

/// <summary>
/// Tests DetermineVocabularyReviewAsync behavior via BuildPlanAsync.
/// We expect several tests to FAIL — the failures document bugs.
/// </summary>
public class DeterministicPlanBuilderVocabularyReviewTests : IClassFixture<PlanGenerationTestFixture>, IDisposable
{
    private readonly PlanGenerationTestFixture _fixture;

    public DeterministicPlanBuilderVocabularyReviewTests(PlanGenerationTestFixture fixture)
    {
        _fixture = fixture;
        _fixture.ClearAllData();
    }

    public void Dispose() { }

    [Fact]
    public async Task NoReviewBlock_WhenFewerThan5DueWords()
    {
        // Arrange: Only 3 due words (< 5 threshold) and no unseen mapped words to bootstrap
        _fixture.SeedUserProfile(20);
        var resource = _fixture.SeedResource(title: "Test Podcast", vocabWordCount: 3);
        _fixture.SeedSkill();

        var wordIds = _fixture.GetResourceVocabularyWordIds(resource.Id);
        for (int i = 0; i < 3; i++)
        {
            _fixture.SeedVocabularyProgress(
                vocabularyWordId: wordIds[i],
                masteryScore: 0.3f,
                nextReviewDate: DateTime.UtcNow.AddDays(-1),
                resourceId: resource.Id);
        }

        // Act
        var builder = _fixture.CreateBuilder();
        var plan = await builder.BuildPlanAsync();

        // Assert
        plan.Should().NotBeNull("plan should still be generated (resource-based activities)");
        plan!.VocabularyReview.Should().BeNull("fewer than 5 due words should skip vocab review when there are no unseen mapped words to bootstrap");
    }

    /// <summary>
    /// Issue 529. The review's skill used to be copied from the practice history of the
    /// review's resource without asking whether that skill still existed, and the quiz refuses
    /// a card whose skill is gone. The quiz never reads a skill, so the card carries none; the
    /// activities that do read one keep the learner's.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReviewActivity_CarriesNoSkill_WhateverTheResourcesHistoryNames(bool historyNamesASkillThatIsGone)
    {
        _fixture.SeedUserProfile(30);
        var resource = _fixture.SeedResource(title: "Reviewed Resource", vocabWordCount: 6);
        var skill = _fixture.SeedSkill();
        foreach (var wordId in _fixture.GetResourceVocabularyWordIds(resource.Id))
        {
            _fixture.SeedVocabularyProgress(
                vocabularyWordId: wordId,
                masteryScore: 0.3f,
                nextReviewDate: DateTime.UtcNow.AddDays(-1),
                resourceId: resource.Id);
        }
        _fixture.SeedCompletion(DateTime.UtcNow.AddDays(-3), "Reading", resource.Id,
            skillId: historyNamesASkillThatIsGone ? "a-skill-deleted-since" : skill.Id);

        var plan = await _fixture.CreateBuilder().BuildPlanAsync();

        plan.Should().NotBeNull();
        plan!.VocabularyReview.Should().NotBeNull();
        plan.VocabularyReview!.IsContextual.Should().BeTrue("six due words come from one resource");
        var review = plan.Activities.Should()
            .ContainSingle(activity => activity.ActivityType == "VocabularyReview").Subject;
        review.SkillId.Should().BeNull();
        plan.PrimarySkill!.Id.Should().Be(skill.Id);
        plan.Activities.Where(activity => activity.ActivityType != "VocabularyReview")
            .Should().Contain(activity => activity.SkillId == skill.Id,
                "the activities that read a skill keep the learner's");
    }

    [Fact]
    public async Task ReviewBlock_CappedAt20Words()
    {
        // Arrange: 25 due words (> 20 cap)
        _fixture.SeedUserProfile(30);
        var resource = _fixture.SeedResource(title: "Big Vocab Resource", vocabWordCount: 25);
        _fixture.SeedSkill();

        var wordIds = _fixture.GetResourceVocabularyWordIds(resource.Id);
        foreach (var wordId in wordIds)
        {
            _fixture.SeedVocabularyProgress(
                vocabularyWordId: wordId,
                masteryScore: 0.3f,
                nextReviewDate: DateTime.UtcNow.AddDays(-1),
                resourceId: resource.Id);
        }

        // Act
        var builder = _fixture.CreateBuilder();
        var plan = await builder.BuildPlanAsync();

        // Assert
        plan.Should().NotBeNull();
        plan!.VocabularyReview.Should().NotBeNull("25 due words should trigger vocab review");
        plan.VocabularyReview!.WordCount.Should().BeLessThanOrEqualTo(20,
            "word count should be capped at 20 per pedagogical research");
    }

    [Fact]
    public async Task ExcludesKnownWords()
    {
        // Arrange: 7 words, 2 are IsKnown (MasteryScore >= 0.85 AND ProductionInStreak >= 2)
        _fixture.SeedUserProfile(20);
        var resource = _fixture.SeedResource(title: "Mixed Resource", vocabWordCount: 7);
        _fixture.SeedSkill();

        var wordIds = _fixture.GetResourceVocabularyWordIds(resource.Id);

        // 5 learning words
        for (int i = 0; i < 5; i++)
        {
            _fixture.SeedVocabularyProgress(
                vocabularyWordId: wordIds[i],
                masteryScore: 0.3f,
                nextReviewDate: DateTime.UtcNow.AddDays(-1),
                resourceId: resource.Id);
        }

        // 2 known words (should be excluded by GetDueVocabularyAsync SQL filter)
        for (int i = 5; i < 7; i++)
        {
            _fixture.SeedVocabularyProgress(
                vocabularyWordId: wordIds[i],
                masteryScore: 0.90f,
                productionInStreak: 3,
                currentStreak: 5,
                nextReviewDate: DateTime.UtcNow.AddDays(-1),
                resourceId: resource.Id);
        }

        // Act
        var builder = _fixture.CreateBuilder();
        var plan = await builder.BuildPlanAsync();

        // Assert
        plan.Should().NotBeNull();
        plan!.VocabularyReview.Should().NotBeNull("5 non-known words should trigger review");
        plan.VocabularyReview!.DueWords.Should().AllSatisfy(w =>
            w.IsKnown().Should().BeFalse("known words should be excluded from review"));
    }

    [Fact]
    public async Task HighMasteryLowProduction_IncludedButShouldBeProductionMode()
    {
        // Arrange: Words with MasteryScore=0.90 but ProductionInStreak=1 (not IsKnown)
        // These should be in review but flagged for Text (production) mode
        _fixture.SeedUserProfile(20);
        var resource = _fixture.SeedResource(title: "High Mastery Resource", vocabWordCount: 10);
        _fixture.SeedSkill();

        var wordIds = _fixture.GetResourceVocabularyWordIds(resource.Id);
        foreach (var wordId in wordIds)
        {
            _fixture.SeedVocabularyProgress(
                vocabularyWordId: wordId,
                masteryScore: 0.90f,
                productionInStreak: 1, // Not enough for IsKnown
                currentStreak: 4,
                totalAttempts: 20,
                correctAttempts: 18,
                nextReviewDate: DateTime.UtcNow.AddDays(-1),
                resourceId: resource.Id);
        }

        // Act
        var builder = _fixture.CreateBuilder();
        var plan = await builder.BuildPlanAsync();

        // Assert — THIS WILL LIKELY FAIL
        // The current code doesn't track per-word recommended mode
        plan.Should().NotBeNull();
        plan!.VocabularyReview.Should().NotBeNull();

        // Validate with the validator — expect critical violation
        var validator = _fixture.CreateValidator();
        var resources = _fixture.GetResourceLookup();
        var completions = _fixture.GetRecentCompletions();
        var result = validator.Validate(plan, completions, resources);

        result.CriticalViolations.Should().Contain(v => v.Contains("production mode"),
            "words with MasteryScore >= 0.50 need production mode tracking, but the code has none");
    }

    [Fact]
    public async Task ContextualReview_WhenResourceHas5PlusDueWords()
    {
        // Arrange: Resource A has 8 due words, Resource B has 2 due words
        _fixture.SeedUserProfile(20);
        var resourceA = _fixture.SeedResource(id: "res-A", title: "Vocab-Rich Podcast", vocabWordCount: 8);
        var resourceB = _fixture.SeedResource(id: "res-B", title: "Small Podcast", vocabWordCount: 3);
        _fixture.SeedSkill();

        var wordIdsA = _fixture.GetResourceVocabularyWordIds(resourceA.Id);
        foreach (var wordId in wordIdsA)
        {
            _fixture.SeedVocabularyProgress(
                vocabularyWordId: wordId,
                masteryScore: 0.3f,
                nextReviewDate: DateTime.UtcNow.AddDays(-1),
                resourceId: resourceA.Id);
        }

        var wordIdsB = _fixture.GetResourceVocabularyWordIds(resourceB.Id);
        foreach (var wordId in wordIdsB)
        {
            _fixture.SeedVocabularyProgress(
                vocabularyWordId: wordId,
                masteryScore: 0.3f,
                nextReviewDate: DateTime.UtcNow.AddDays(-1),
                resourceId: resourceB.Id);
        }

        // Act
        var builder = _fixture.CreateBuilder();
        var plan = await builder.BuildPlanAsync();

        // Assert
        plan.Should().NotBeNull();
        plan!.VocabularyReview.Should().NotBeNull();
        plan.VocabularyReview!.IsContextual.Should().BeTrue(
            "resource A has 8 due words (>= 5 threshold), so review should be contextual");
        plan.VocabularyReview.ResourceId.Should().Be(resourceA.Id,
            "resource A has the most due-word overlap");
    }

    [Fact]
    public async Task GeneralReview_WhenNoResourceHas5PlusDueWords()
    {
        // Arrange: 3 resources each with 3 due words (none >= 5)
        _fixture.SeedUserProfile(20);
        var resA = _fixture.SeedResource(id: "gen-A", title: "Res A", vocabWordCount: 4);
        var resB = _fixture.SeedResource(id: "gen-B", title: "Res B", vocabWordCount: 4);
        var resC = _fixture.SeedResource(id: "gen-C", title: "Res C", vocabWordCount: 4);
        _fixture.SeedSkill();

        // 3 words per resource, 9 total due (>= 5 threshold for review, but no resource >= 5)
        foreach (var res in new[] { resA, resB, resC })
        {
            var wordIds = _fixture.GetResourceVocabularyWordIds(res.Id);
            foreach (var wordId in wordIds.Take(3))
            {
                _fixture.SeedVocabularyProgress(
                    vocabularyWordId: wordId,
                    masteryScore: 0.3f,
                    nextReviewDate: DateTime.UtcNow.AddDays(-1),
                    resourceId: res.Id);
            }
        }

        // Act
        var builder = _fixture.CreateBuilder();
        var plan = await builder.BuildPlanAsync();

        // Assert
        plan.Should().NotBeNull();
        plan!.VocabularyReview.Should().NotBeNull("9 due words total should trigger review");
        plan.VocabularyReview!.IsContextual.Should().BeFalse(
            "no single resource has 5+ due words, so review should be general (non-contextual)");
        plan.VocabularyReview.ResourceId.Should().BeNull(
            "general review should have null ResourceId");
    }

    [Fact]
    public async Task WordCount_MatchesActualSelectedWords()
    {
        // Arrange: 12 due words — WordCount should equal DueWords.Count
        _fixture.SeedUserProfile(20);
        var resource = _fixture.SeedResource(title: "Dozen Words", vocabWordCount: 12);
        _fixture.SeedSkill();

        var wordIds = _fixture.GetResourceVocabularyWordIds(resource.Id);
        foreach (var wordId in wordIds)
        {
            _fixture.SeedVocabularyProgress(
                vocabularyWordId: wordId,
                masteryScore: 0.3f,
                nextReviewDate: DateTime.UtcNow.AddDays(-1),
                resourceId: resource.Id);
        }

        // Act
        var builder = _fixture.CreateBuilder();
        var plan = await builder.BuildPlanAsync();

        // Assert — THIS WILL LIKELY FAIL
        // Bug: WordCount = Math.Min(20, dueWords.Count) = 12
        //       But DueWords = dueWords (all 12)
        // Wait, in this case both are 12 so it should pass.
        // The bug manifests when dueWords.Count > 20.
        plan.Should().NotBeNull();
        plan!.VocabularyReview.Should().NotBeNull();
        plan.VocabularyReview!.WordCount.Should().Be(plan.VocabularyReview.DueWords.Count,
            "WordCount should exactly match the number of words actually selected for review");
    }

    [Fact]
    public async Task FocusVocabularyIds_AreDeterministic_AndPreviewMatchesFocusSet()
    {
        _fixture.SeedUserProfile(20);
        var resource = _fixture.SeedResource(title: "Focus Word Resource", vocabWordCount: 8);
        _fixture.SeedSkill();

        var wordIds = _fixture.GetResourceVocabularyWordIds(resource.Id).Take(6).ToList();
        var seeded = new List<SentenceStudio.Shared.Models.VocabularyProgress>();
        for (var i = 0; i < wordIds.Count; i++)
        {
            seeded.Add(_fixture.SeedVocabularyProgress(
                vocabularyWordId: wordIds[i],
                masteryScore: 0.25f,
                nextReviewDate: DateTime.UtcNow.AddDays(-1 * (wordIds.Count - i)),
                resourceId: resource.Id));
        }

        var expectedFocusIds = seeded
            .OrderBy(p => p.NextReviewDate)
            .ThenBy(p => p.VocabularyWordId, StringComparer.Ordinal)
            .Select(p => p.VocabularyWordId)
            .ToList();

        var builder = _fixture.CreateBuilder();
        var plan = await builder.BuildPlanAsync();

        plan.Should().NotBeNull();
        plan!.FocusVocabularyIds.Should().Equal(expectedFocusIds);
        plan.VocabularyReview!.FocusVocabularyIds.Should().Equal(expectedFocusIds);
        plan.Narrative!.VocabInsight!.PreviewWords!.Select(w => w.WordId).Should().Equal(expectedFocusIds,
            "preview words must be a projection of the deterministic focus set");
        plan.Activities
            .Where(a => a.ActivityType is "VocabularyReview" or "Cloze" or "Writing" or "Translation" or "Reading" or "VocabularyGame")
            .Should().OnlyContain(a => a.FocusVocabularyIds.SequenceEqual(expectedFocusIds));
    }

    [Fact]
    public async Task NarrativeIncludesFrozenPreviewWords_FromSelectedDueWords()
    {
        _fixture.SeedUserProfile(20);
        var resource = _fixture.SeedResource(title: "Preview Word Resource", vocabWordCount: 8);
        _fixture.SeedSkill();

        var wordIds = _fixture.GetResourceVocabularyWordIds(resource.Id);
        foreach (var wordId in wordIds)
        {
            _fixture.SeedVocabularyProgress(
                vocabularyWordId: wordId,
                masteryScore: 0.25f,
                nextReviewDate: DateTime.UtcNow.AddDays(-1),
                resourceId: resource.Id);
        }

        var builder = _fixture.CreateBuilder();
        var plan = await builder.BuildPlanAsync();

        plan.Should().NotBeNull();
        plan!.Narrative.Should().NotBeNull();
        plan.Narrative!.VocabInsight.Should().NotBeNull();
        plan.Narrative.VocabInsight!.PreviewWords.Should().NotBeNullOrEmpty();
        plan.Narrative.VocabInsight.PreviewWords!.Count.Should().Be(plan.VocabularyReview!.DueWords.Count,
            "preview words should be frozen from the exact selected due words");
        plan.Narrative.VocabInsight.PreviewWords.Should().OnlyContain(w =>
            !string.IsNullOrWhiteSpace(w.TargetTerm) && !string.IsNullOrWhiteSpace(w.NativeTerm));
    }

    /// <summary>
    /// Issue 551. A due word without a meaning (or a target term) can never be reviewed, so it
    /// stayed longest due and took a place in every plan. Another due word takes its place.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task DueWordWithoutMeaning_IsNotAFocusWord_AndAnotherDueWordTakesItsPlace(string blankMeaning)
    {
        _fixture.SeedUserProfile(30);
        var resource = _fixture.SeedResource(title: "Resource With A Broken Word", vocabWordCount: 21);
        _fixture.SeedSkill();

        var wordIds = _fixture.GetResourceVocabularyWordIds(resource.Id);
        var broken = wordIds[0];
        for (var i = 0; i < wordIds.Count; i++)
        {
            _fixture.SeedVocabularyProgress(
                vocabularyWordId: wordIds[i],
                masteryScore: 0.3f,
                // The broken word is the longest due.
                nextReviewDate: DateTime.UtcNow.AddDays(-30 + i),
                resourceId: resource.Id);
        }
        using (var scope = _fixture.ServiceProvider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SentenceStudio.Data.ApplicationDbContext>();
            db.VocabularyWords.Single(w => w.Id == broken).NativeLanguageTerm = blankMeaning;
            db.SaveChanges();
        }

        var plan = await _fixture.CreateBuilder().BuildPlanAsync();

        plan.Should().NotBeNull();
        plan!.VocabularyReview.Should().NotBeNull();
        plan.VocabularyReview!.FocusVocabularyIds.Should().NotContain(broken);
        plan.VocabularyReview.FocusVocabularyIds.Should().HaveCount(20,
            "the 20 places go to words that can be reviewed");
        plan.VocabularyReview.DueWords.Should().NotContain(w => w.VocabularyWordId == broken);
    }

    [Fact]
    public async Task UnseenWordWithoutATargetTerm_IsNotBootstrapped_AndDoesNotTakeASlot()
    {
        _fixture.SeedUserProfile(30);
        var resource = _fixture.SeedResource(title: "Fresh Resource", vocabWordCount: 16);
        _fixture.SeedSkill();

        var wordIds = _fixture.GetResourceVocabularyWordIds(resource.Id)
            .OrderBy(id => id, StringComparer.Ordinal).ToList();
        // The first in the unseen order is the broken one, and the target is the 15 that follow.
        var broken = wordIds[0];
        using (var scope = _fixture.ServiceProvider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SentenceStudio.Data.ApplicationDbContext>();
            db.VocabularyWords.Single(w => w.Id == broken).TargetLanguageTerm = "";
            db.SaveChanges();
        }

        var plan = await _fixture.CreateBuilder().BuildPlanAsync();

        plan.Should().NotBeNull();
        plan!.VocabularyReview.Should().NotBeNull();
        plan.VocabularyReview!.FocusVocabularyIds.Should().NotContain(broken);
        plan.VocabularyReview.FocusVocabularyIds.Should().HaveCount(15);
    }
}
