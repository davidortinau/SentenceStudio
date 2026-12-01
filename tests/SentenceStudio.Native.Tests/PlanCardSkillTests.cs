using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Data;
using SentenceStudio.Native;
using SentenceStudio.Services.Progress;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Tests;

/// <summary>
/// Issue 529, as the phone's own log named it on 2026-11-30: the Vocabulary Review card was
/// refused because its skill profile was "missing, unowned, or archived". The planner copied
/// the card's skill from the practice history of the review's resource without asking whether
/// that skill still existed, so every day's card carried it and regenerating returned it again.
/// The quiz never reads a skill, so the card now carries none.
/// </summary>
public sealed class PlanCardSkillTests
{
    private const string UserA = NativeSliceFixture.UserA;

    [Fact]
    public async Task VocabularyReviewCard_WhenTheResourcesHistoryNamesAnArchivedSkill_CarriesNoSkillAndOpens()
    {
        using var fixture = new NativeSliceFixture(productionAdapters: true, realPlanGenerator: true);
        await fixture.SeedAsync(UserA, wordCount: 8);
        var resourceId = fixture.ResourceId(UserA);
        // The fixture's day is 2026-09-28.
        var before = new DateTime(2026, 9, 26, 10, 0, 0, DateTimeKind.Utc);
        using (var scope = fixture.Scope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.SkillProfiles.Add(new SkillProfile
            {
                Id = "skill-archived",
                Title = "Archived since",
                Language = "Korean",
                UserProfileId = UserA,
                IsArchived = true,
                CreatedAt = before,
                UpdatedAt = before
            });
            // Six words due, all practised from the one resource: the planner's "contextual"
            // review, the path that looked for a skill in that resource's history.
            for (var i = 0; i < 6; i++)
            {
                var progressId = $"progress-due-{i}";
                db.VocabularyProgresses.Add(new VocabularyProgress
                {
                    Id = progressId,
                    UserId = UserA,
                    VocabularyWordId = fixture.WordId(UserA, i),
                    MasteryScore = 0.3f,
                    TotalAttempts = 5,
                    CorrectAttempts = 2,
                    NextReviewDate = before,
                    ReviewInterval = 1,
                    EaseFactor = 2.5f,
                    FirstSeenAt = before.AddDays(-7),
                    LastPracticedAt = before,
                    CreatedAt = before,
                    UpdatedAt = before
                });
                db.VocabularyLearningContexts.Add(new VocabularyLearningContext
                {
                    Id = $"context-due-{i}",
                    VocabularyProgressId = progressId,
                    LearningResourceId = resourceId,
                    Activity = "VocabularyQuiz",
                    InputMode = "MultipleChoice",
                    WasCorrect = true,
                    LearnedAt = before,
                    CreatedAt = before,
                    UpdatedAt = before
                });
            }
            // What the learner practised from this resource while the skill was still theirs.
            db.DailyPlanCompletions.Add(new DailyPlanCompletion
            {
                Id = "history-row",
                UserProfileId = UserA,
                Date = before.Date,
                PlanItemId = "history-item",
                ActivityType = nameof(PlanActivityType.Reading),
                ResourceId = resourceId,
                SkillId = "skill-archived",
                IsCompleted = true,
                CompletedAt = before,
                MinutesSpent = 10,
                EstimatedMinutes = 10,
                Priority = 1,
                TitleKey = "plan_item_reading_title",
                DescriptionKey = "plan_item_reading_desc",
                Rationale = "history",
                CreatedAt = before,
                UpdatedAt = before
            });
            await db.SaveChangesAsync();
        }
        fixture.Activate(UserA);

        var dashboard = await fixture.Dashboard.GenerateAsync();
        Assert.Equal(NativePhase.Ready, dashboard.Phase);
        var card = Assert.Single(dashboard.Cards,
            item => item.Activity == PlanActivityType.VocabularyReview);

        var launch = await fixture.Dashboard.SelectAssignedQuizAsync(card.Id);
        Assert.NotNull(launch);
        using var quiz = fixture.Quiz;
        var state = await quiz.OpenAsync(launch);

        // The refusal first: it is what the learner met.
        Assert.Null(state.ErrorKey);
        Assert.Equal(NativePhase.Ready, state.Phase);
        Assert.Null(card.SkillId);
    }
}
