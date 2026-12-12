using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;
using SentenceStudio.UnitTests.PlanGeneration;
using Xunit;

namespace SentenceStudio.UnitTests.Integration;

/// <summary>
/// Issue 505: a practised word the learner started over, or practises again, comes back in the
/// Daily Review list the same day, not tomorrow. Daily Review reads "due" as a date at or before
/// the start of the learner's day, so this goes through the real list refresh, not a due query
/// with a cutoff of its own.
/// </summary>
public class KnownWordsDailyReviewTests : IDisposable
{
    private const string Learner = "known-words-daily-review";
    private readonly PlanGenerationTestFixture _fixture = PlanGenerationTestFixture.CreateWithSmartResourceSeeding();

    public KnownWordsDailyReviewTests()
    {
        _fixture.ClearAllData();
        _fixture.SeedUserProfile(userId: Learner);
    }

    public void Dispose() => _fixture.Dispose();

    [Theory]
    [InlineData(VocabularyLearnerAction.StartOver)]
    [InlineData(VocabularyLearnerAction.PracticeAgain)]
    public async Task AWordReset_TodayIsInTheDailyReviewListToday(VocabularyLearnerAction action)
    {
        var resource = _fixture.SeedResource(vocabWordCount: 1, userProfileId: Learner);
        var word = _fixture.GetResourceVocabularyWordIds(resource.Id)[0];

        using var scope = _fixture.ServiceProvider.CreateScope();
        var loggers = scope.ServiceProvider.GetRequiredService<ILoggerFactory>();
        var progress = new VocabularyProgressService(
            scope.ServiceProvider.GetRequiredService<VocabularyProgressRepository>(),
            new VocabularyLearningContextRepository(_fixture.ServiceProvider,
                loggers.CreateLogger<VocabularyLearningContextRepository>()),
            loggers.CreateLogger<VocabularyProgressService>(), _fixture.ServiceProvider);
        for (var i = 0; i < 3; i++)
            await progress.RecordAttemptAsync(new VocabularyAttempt
            {
                VocabularyWordId = word, UserId = Learner, Activity = "VocabularyQuiz", InputMode = "Text",
                WasCorrect = true, ContextType = "Isolated", ResponseTimeMs = 1000
            });
        if (action == VocabularyLearnerAction.PracticeAgain)
            await progress.SetLearnerMarkAsync([word], VocabularyLearnerAction.MarkKnown, Learner);
        await progress.SetLearnerMarkAsync([word], action, Learner);

        await scope.ServiceProvider.GetRequiredService<SmartResourceService>()
            .InitializeSmartResourcesAsync("Korean", Learner);

        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var dailyReview = await db.LearningResources.AsNoTracking().SingleAsync(r =>
            r.UserProfileId == Learner && r.SmartResourceType == SmartResourceService.SmartResourceType_DailyReview);
        var members = await db.ResourceVocabularyMappings.AsNoTracking()
            .Where(m => m.ResourceId == dailyReview.Id).Select(m => m.VocabularyWordId).ToListAsync();

        members.Should().BeEquivalentTo([word], "a word reset today is due at once, not tomorrow");
        (await db.VocabularyProgresses.AsNoTracking().SingleAsync(p => p.VocabularyWordId == word))
            .TotalAttempts.Should().Be(3, "the reset keeps the history");
    }
}
