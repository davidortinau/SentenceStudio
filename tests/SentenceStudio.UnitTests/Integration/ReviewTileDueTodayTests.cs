using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Data;
using SentenceStudio.Services.Plans;
using SentenceStudio.Shared.Models;
using SentenceStudio.UnitTests.PlanGeneration;
using Xunit;

namespace SentenceStudio.UnitTests.Integration;

/// <summary>
/// Issue 808: a word due later today is due for the plan and Daily Review (end-of-day cutoff), so
/// the Review and Learning tiles must count it the same way.
/// </summary>
public class ReviewTileDueTodayTests : IClassFixture<PlanGenerationTestFixture>
{
    private const string UserA = PlanGenerationTestFixture.TestUserId;
    private readonly PlanGenerationTestFixture _fixture;

    public ReviewTileDueTodayTests(PlanGenerationTestFixture fixture)
    {
        _fixture = fixture;
        _fixture.ClearAllData();
        _fixture.SeedUserProfile();
    }

    [Fact]
    public async Task WordDueLaterToday_IsInTheReviewTile_AsDailyReviewHoldsIt()
    {
        var resource = _fixture.SeedResource(vocabWordCount: 2);
        var words = _fixture.GetResourceVocabularyWordIds(resource.Id);

        using var scope = _fixture.ServiceProvider.CreateScope();
        var cutoff = scope.ServiceProvider.GetRequiredService<IPlanDateContext>().DueCutoffUtc();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        // One word due at the end of today (still in the future now), one due tomorrow.
        AddProgress(db, words[0], cutoff.AddSeconds(-1));
        AddProgress(db, words[1], cutoff.AddHours(2));
        db.SaveChanges();

        var repo = scope.ServiceProvider.GetRequiredService<VocabularyProgressRepository>();
        var counts = await repo.GetVocabSummaryCountsAsync(UserA);
        var dailyReview = await repo.GetDueVocabularyAsync(cutoff, UserA);

        counts.Review.Should().Be(1, "a word due later today is due, as for Daily Review");
        counts.Learning.Should().Be(1, "a word due tomorrow is still learning");
        dailyReview.Select(p => p.VocabularyWordId).Should().Equal(words[0]);
    }

    private static void AddProgress(ApplicationDbContext db, string wordId, DateTime nextReview) =>
        db.VocabularyProgresses.Add(new VocabularyProgress
        {
            Id = Guid.NewGuid().ToString(), VocabularyWordId = wordId, UserId = UserA,
            TotalAttempts = 1, CorrectAttempts = 1, MasteryScore = 0.3f,
            NextReviewDate = nextReview,
            FirstSeenAt = nextReview.AddDays(-3), LastPracticedAt = nextReview.AddDays(-1),
            CreatedAt = nextReview.AddDays(-3), UpdatedAt = nextReview.AddDays(-1)
        });
}
