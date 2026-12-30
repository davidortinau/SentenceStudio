using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Data;
using SentenceStudio.Services.DailyReview;
using SentenceStudio.Services.PlanGeneration;
using SentenceStudio.Services.Plans;
using SentenceStudio.Services.Progress;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.UnitTests.PlanGeneration;

public sealed class DeterministicPlanBuilderDailyReviewTests : IClassFixture<PlanGenerationTestFixture>
{
    private readonly PlanGenerationTestFixture _fixture;
    private readonly List<string> _words;

    public DeterministicPlanBuilderDailyReviewTests(PlanGenerationTestFixture fixture)
    {
        _fixture = fixture;
        _fixture.ClearAllData();
        var resource = _fixture.SeedResource(mediaType: "Podcast", transcript: "Transcript", vocabWordCount: 12);
        _fixture.SeedSkill();
        _words = [.. _fixture.GetResourceVocabularyWordIds(resource.Id)];
        foreach (var word in _words)
            _fixture.SeedVocabularyProgress(vocabularyWordId: word, nextReviewDate: DateTime.UtcNow.AddDays(-1), resourceId: resource.Id);
    }

    private void Review(int returning, bool pick, params string[] inReview)
    {
        var words = Enumerable.Range(0, returning).Select(i => new DailyReviewWordInfo("back" + i, "말" + i, "word " + i)
            { Row = new DailyReviewWord { Id = "r" + i, VocabularyWordId = "back" + i } });
        DailyReviewWordInfo[] candidates = pick ? [new(_words[0], "말", "word")] : [];
        _fixture.DailyReview.Day = new(new(PlanGenerationTestFixture.TestUserId, "Korean", "English", DateOnly.FromDateTime(DateTime.UtcNow), null,
            [.. words], [.. candidates], [], []), null, null, false, [], new HashSet<string>(inReview));
    }

    private async Task<List<PlannedActivity>> PlanAsync(int minutes, PlanConstraints? constraints = null)
    {
        _fixture.SeedUserProfile(minutes);
        var plan = await _fixture.CreateBuilder().BuildPlanAsync(new PlanBuildRequest { UserProfileId = PlanGenerationTestFixture.TestUserId, Constraints = constraints });
        plan!.TotalMinutes.Should().Be(plan.Activities.Where(step => step.Priority < 100).Sum(step => step.EstimatedMinutes));
        return plan.Activities;
    }

    private static readonly string[] Input = ["Reading", "Listening", "VideoWatching"];

    [Fact]
    public async Task ASettledDayIsDailyReviewAndInput_AndWhatALongerTimeWouldAddIsShownPastIt()
    {
        Review(returning: 3, pick: true);

        var plan = await PlanAsync(20);

        plan[0].Should().Match<PlannedActivity>(step => step.ActivityType == "DailyReview" && step.EstimatedMinutes == 13 && step.Priority == 1);
        plan[1].Should().Match<PlannedActivity>(step => Input.Contains(step.ActivityType) && step.EstimatedMinutes == 8 && step.Priority == 2);
        plan.Skip(2).Should().OnlyContain(step => step.Priority >= 100);
        plan.Skip(2).Select(step => step.ActivityType).Should().HaveCount(2).And.Contain("VocabularyReview");
        plan.Where(step => step.Priority < 100).Sum(step => step.EstimatedMinutes).Should().Be(21, "input keeps its eight minutes past the session length");
    }

    [Theory]
    [InlineData(20)]
    [InlineData(45)]
    public async Task EveryNumberOfThePlanIsOnATileOfItsOwn(int minutes)
    {
        // Yesterday's types leave Listening as the input and Shadowing as the output the planner would choose.
        Review(returning: 3, pick: true);
        foreach (var type in new[] { "Reading", "Translation", "Cloze", "Writing" })
            _fixture.SeedCompletion(DateTime.UtcNow.Date.AddDays(-1), type, language: "Korean");

        var plan = await PlanAsync(minutes);

        plan.Should().Contain(step => step.ActivityType == "Listening");
        var routes = plan.Select(step => StudyBoardRules.TileRoute(Enum.Parse<PlanActivityType>(step.ActivityType))).ToList();
        routes.Should().OnlyHaveUniqueItems();
        routes.Count.Should().BeGreaterThan(2);
    }

    [Fact]
    public async Task TheQuizIsNotLeftOutOnTwoPlanDaysRunning()
    {
        Review(returning: 3, pick: true);
        var lastPlan = DateTime.UtcNow.Date.AddDays(-3);
        _fixture.SeedCompletion(lastPlan, "DailyReview", language: "Korean");
        _fixture.SeedCompletion(lastPlan, "Reading", language: "Korean");

        var plan = await PlanAsync(20);

        plan.Where(step => step.Priority < 100).Select(step => step.ActivityType).Should().StartWith(["DailyReview", "VocabularyReview"]).And.HaveCount(3);
        plan.Count(step => step.ActivityType == "VocabularyReview").Should().Be(1);
    }

    [Fact]
    public async Task ALongerDayHasTheQuizAndTheOutputStepToo_AndNothingPastIt()
    {
        Review(returning: 1, pick: false);

        var plan = await PlanAsync(34);

        plan.Should().OnlyContain(step => step.Priority < 100);
        plan.Select(step => step.ActivityType).Should().StartWith(["DailyReview", "VocabularyReview"]);
        plan.Should().Contain(step => Input.Contains(step.ActivityType));
        plan.Sum(step => step.EstimatedMinutes).Should().BeLessThanOrEqualTo(34);
    }

    [Fact]
    public async Task WordsInDailyReviewAndTodaysPickAreNotInTheQuiz()
    {
        Review(returning: 0, pick: true, inReview: _words[1]);

        var quiz = (await PlanAsync(34)).Single(step => step.ActivityType == "VocabularyReview");

        quiz.FocusVocabularyIds.Should().NotContain([_words[0], _words[1]]).And.HaveCount(10);
    }

    [Fact]
    public async Task NothingToReview_OrTypingOff_LeavesThePlanAsItWas()
    {
        Review(returning: 0, pick: false);
        (await PlanAsync(20)).Should().NotContain(step => step.ActivityType == "DailyReview" || step.Priority >= 100);
        Review(returning: 2, pick: true);
        var constrained = await _fixture.CreateBuilder().BuildPlanAsync(new PlanBuildRequest
            { UserProfileId = PlanGenerationTestFixture.TestUserId, Constraints = new() { TypingAllowed = false } });
        constrained!.Activities.Should().NotContain(step => step.ActivityType == "DailyReview");
    }

    [Theory]
    [InlineData(1, false, 1)]
    [InlineData(1, true, 1)]
    [InlineData(2, true, 3)]
    [InlineData(3, true, 0)]
    [InlineData(3, true, 1)]
    [InlineData(3, true, 6)]
    [InlineData(3, true, 11)]
    [InlineData(5, false, 4)]
    public async Task TheLongerTimeOfferedForAStepPlansIt(int returning, bool pick, int settled)
    {
        // Settled words are in Daily Review, so the quiz has fewer and wants less time.
        Review(returning, pick, [.. _words.Take(settled)]);
        _fixture.SeedUserProfile();
        async Task<List<PlannedActivity>> At(int time)
        {
            using var scope = _fixture.ServiceProvider.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.UserProfiles.Single(profile => profile.Id == PlanGenerationTestFixture.TestUserId).PreferredSessionMinutes = time;
            await db.SaveChangesAsync();
            return (await _fixture.CreateBuilder().BuildPlanAsync(new PlanBuildRequest { UserProfileId = PlanGenerationTestFixture.TestUserId }))!.Activities;
        }
        foreach (var minutes in new[] { 10, 15, 20, 25, 30 })
        {
            var plan = (await At(minutes)).Select(step => new StudyPlanStep(step.ActivityType, Enum.Parse<PlanActivityType>(step.ActivityType),
                step.EstimatedMinutes, 0, false, IsExtra: step.Priority >= 100)).ToList();
            foreach (var extra in plan.Where(step => step.IsExtra))
            {
                if (StudyBoardRules.Upgrade(plan, extra, minutes, LearnerProfileOptions.SessionMinutes) is not { } offer)
                    continue;
                (await At(offer.Minutes)).Should().Contain(step => step.ActivityType == extra.Id && step.Priority < 100
                        && (extra.Activity != PlanActivityType.VocabularyReview || step.EstimatedMinutes >= extra.EstimatedMinutes),
                    $"{extra.Id} was offered at {offer.Minutes} from {minutes} minutes");
            }
        }
    }

    [Fact]
    public void ExtraStepsAreInNoTotal_AndTheShortestLongerTimeThatPlansOneIsOffered()
    {
        StudyPlanStep[] steps =
        [
            new("a", PlanActivityType.DailyReview, 13, 13, true), new("b", PlanActivityType.Reading, 8, 8, true),
            new("c", PlanActivityType.Writing, 10, 0, false, IsExtra: true),
        ];
        StudyBoardRules.StepCount(steps).Should().Be((2, 2));
        StudyBoardRules.RemainingMinutes(steps).Should().Be(0);
        var mark = StudyBoardRules.Marks(steps)["writing"];
        (mark.IsExtra, mark.IsNext, mark.Number).Should().Be((true, false, 3));
        StudyBoardRules.Upgrade(steps, 20, [5, 10, 15, 20, 25, 30, 45]).Should().Be((steps[2], 45));
        StudyBoardRules.Upgrade(steps, 20, [20, 25, 30]).Should().BeNull("no time offered holds it");
        StudyBoardRules.Upgrade(steps, 45, [20, 45]).Should().BeNull();
        StudyBoardRules.Upgrade(steps[..2], 20, [30]).Should().BeNull();
        StudyBoardRules.Upgrade(steps, steps[2], 20, [20, 30, 45]).Should().Be((steps[2], 45));
        StudyBoardRules.Upgrade(steps, steps[2], 20, [20, 30]).Should().BeNull("a time that does not fit it is no offer");
        StudyBoardRules.Upgrade(steps, steps[1], 20, [45]).Should().BeNull("the plan holds it already");
        var quiz = new StudyPlanStep("d", PlanActivityType.VocabularyReview, 12, 0, false, IsExtra: true);
        StudyBoardRules.Upgrade([.. steps, quiz], 20, [20, 30, 45]).Should().Be((quiz, 30), "the quiz takes what is left");
    }

    [Fact]
    public void AnExtraStepTheLearnerDidDoesNotPushTheNextPlanPastTheStudyTime()
    {
        PlanSnapshotItem Item(string id, int priority, int spent = 0) => new() { PlanItemId = id, ActivityType = "Reading", Priority = priority, EstimatedMinutes = 10, MinutesSpent = spent };
        var day = new DateOnly(2030, 3, 10);
        var merged = PlanRevisionPreview.Merge(
            PlanSnapshot.FromItems(day, [Item("done", 1, spent: 10), Item("extra", 100, spent: 2)]),
            PlanSnapshot.FromItems(day, [Item("new", 1), Item("new-extra", 100)]));

        merged.Items.ToDictionary(item => item.PlanItemId, item => item.Priority).Should()
            .BeEquivalentTo(new Dictionary<string, int> { ["done"] = 1, ["extra"] = 100, ["new"] = 2, ["new-extra"] = 100 });
        merged.TotalEstimatedMinutes.Should().Be(20);
    }
}
