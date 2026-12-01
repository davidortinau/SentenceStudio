using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Data;
using SentenceStudio.Native;
using SentenceStudio.Services.Progress;

namespace SentenceStudio.Native.Tests;

/// <summary>
/// Issue 529: cards of today's plan that answered "no longer available for the active profile"
/// every day, for the learner who owns the plan. A card of the learner's own plan for today
/// opens; what it cannot use is left out, not turned into a refusal of the whole card.
/// </summary>
public sealed class PlanCardLaunchTests
{
    private const string UserA = NativeSliceFixture.UserA;

    /// <summary>
    /// The planner gives its input activity the learner's skill (DeterministicPlanBuilder,
    /// BuildActivitySequenceAsync), so a Video Watching row carries one. The page records no
    /// skill, and the timer's check compared that absence with the row.
    /// </summary>
    [Fact]
    public async Task VideoWatchingCard_WhoseRowCarriesTheLearnersSkill_Opens()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(UserA, wordCount: 0);
        using (var scope = fixture.Scope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var resource = await db.LearningResources.SingleAsync(item => item.Id == fixture.ResourceId(UserA));
            resource.MediaType = "Video";
            resource.MediaUrl = "https://www.youtube.com/watch?v=dQw4w9WgXcQ";
            await db.SaveChangesAsync();
        }
        fixture.SetPlanActivities(UserA,
            (nameof(PlanActivityType.VocabularyReview), null, null, 6, 1),
            (nameof(PlanActivityType.VideoWatching), fixture.ResourceId(UserA), "skill-a", 20, 2));
        Assert.Equal(NativePhase.Ready,
            (await fixture.Auth.SignInAsync(NativeSliceFixture.EmailA, "fixture-password")).Phase);
        var plan = await fixture.Dashboard.GenerateAsync();
        var card = plan.Cards.Single(item => item.Activity == PlanActivityType.VideoWatching);
        Assert.Equal("skill-a", card.SkillId);
        var launch = await fixture.Provider.GetRequiredService<NativeActivityLaunchService>()
            .FromPlanCardAsync(card.Id);
        Assert.NotNull(launch);

        using var video = fixture.Provider.GetRequiredService<NativeVideoWatchingPresenter>();
        var state = await video.OpenAsync(launch);

        Assert.Null(state.ErrorKey);
        Assert.Equal(NativePhase.Ready, state.Phase);
    }

    /// <summary>
    /// The planner takes the words longest due, and does not ask whether each can be quizzed. One
    /// with no meaning recorded cannot, and the quiz refused the whole card for it; never
    /// reviewed, the word stayed longest due, so the next day's card held it again.
    /// </summary>
    [Fact]
    public async Task VocabularyReviewCard_WithAFocusWordThatHasNoMeaning_QuizzesTheOthers()
    {
        using var fixture = new NativeSliceFixture(productionAdapters: true);
        await fixture.SeedAsync(UserA);
        var blank = fixture.WordId(UserA, 1);
        using (var scope = fixture.Scope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            (await db.VocabularyWords.SingleAsync(word => word.Id == blank)).NativeLanguageTerm = "";
            await db.SaveChangesAsync();
        }
        var planItemId = await fixture.GenerateQuizPlanAsync(UserA);
        var launch = await fixture.Dashboard.SelectAssignedQuizAsync(planItemId);
        Assert.NotNull(launch);
        Assert.Contains(blank, launch.FocusVocabularyIds);
        fixture.Activate(UserA);

        using var quiz = fixture.Quiz;
        var state = await quiz.OpenAsync(launch);

        Assert.Null(state.ErrorKey);
        Assert.Equal(NativePhase.Ready, state.Phase);
        // The word that cannot be asked is not asked, and an answer on another is scored.
        Assert.NotEqual(blank, state.Prompt!.WordId);
        var feedback = await quiz.AnswerAsync(state.Choices[0].Text);
        Assert.Null(feedback.ErrorKey);
        Assert.Equal(NativePhase.Feedback, feedback.Phase);
        var next = await quiz.NextAsync();
        Assert.True(next.Phase is NativePhase.Ready or NativePhase.Summary, $"{next.Phase}: {next.ErrorKey}");
        Assert.Equal(1, await fixture.TotalAttemptsAsync(UserA, state.Prompt.WordId));
        Assert.Equal(0, await fixture.TotalAttemptsAsync(UserA, blank));
    }

    /// <summary>A word deleted after today's plan was made leaves the card with the others.</summary>
    [Fact]
    public async Task VocabularyReviewCard_WithAFocusWordDeletedSinceThePlan_QuizzesTheOthers()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(UserA);
        var planItemId = await fixture.GenerateQuizPlanAsync(UserA);
        var gone = fixture.WordId(UserA, 2);
        using (var scope = fixture.Scope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.ResourceVocabularyMappings.RemoveRange(await db.ResourceVocabularyMappings
                .Where(mapping => mapping.VocabularyWordId == gone).ToListAsync());
            db.VocabularyWords.Remove(await db.VocabularyWords.SingleAsync(word => word.Id == gone));
            await db.SaveChangesAsync();
        }
        var launch = await fixture.Dashboard.SelectAssignedQuizAsync(planItemId);
        Assert.NotNull(launch);
        fixture.Activate(UserA);

        var state = await fixture.Quiz.OpenAsync(launch);

        Assert.Null(state.ErrorKey);
        Assert.Equal(NativePhase.Ready, state.Phase);
    }

    /// <summary>With none of its words left to ask, the card says there is nothing to quiz.</summary>
    [Fact]
    public async Task VocabularyReviewCard_WithNoFocusWordLeftToAsk_SaysThereIsNothingToQuiz()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(UserA);
        var planItemId = await fixture.GenerateQuizPlanAsync(UserA);
        using (var scope = fixture.Scope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            foreach (var word in await db.VocabularyWords.Where(word => word.UserProfileId == UserA).ToListAsync())
                word.NativeLanguageTerm = "";
            await db.SaveChangesAsync();
        }
        var launch = await fixture.Dashboard.SelectAssignedQuizAsync(planItemId);
        Assert.NotNull(launch);
        fixture.Activate(UserA);

        var state = await fixture.Quiz.OpenAsync(launch);

        Assert.Equal(NativePhase.Empty, state.Phase);
        Assert.Equal(NativeText.QuizEmpty, state.ErrorKey);
    }
}
