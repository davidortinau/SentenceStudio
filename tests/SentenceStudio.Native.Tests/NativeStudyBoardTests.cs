using System.Collections.Immutable;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Data;
using SentenceStudio.Services.Progress;

namespace SentenceStudio.Native.Tests;

// The Study screen's rules (Study dashboard redesign, 2026-12-15).
public sealed class NativeStudyBoardTests
{
    private static NativePlanCard Card(string id, PlanActivityType activity, int minutes, int spent = 0,
        bool done = false, string? resource = null, string? skill = null, string? title = null) =>
        new(id, activity, activity.ToString(), string.Empty, minutes, spent, done, resource, skill, [],
            ResourceTitle: title);

    [Fact]
    public void TilesKeepOneFixedOrderOfFifteenWithNoPlanOnlyNames()
    {
        var routes = NativeStudyBoard.Tiles.Select(tile => tile.Route).ToArray();
        Assert.Equal(15, routes.Length);
        Assert.Equal(routes.Length, routes.Distinct().Count());
        Assert.Equal(
        [
            "vocab-quiz", "vocab-matching", "minimal-pairs", "reading", "video-watching", "cloze",
            "translation", "how-do-you-say", "word-association", "writing", "diary", "shadowing",
            "conversation", "scene", "numberdrill",
        ], routes);
        // Every tile but the quiz is an activity the catalogue knows.
        Assert.All(routes.Where(route => route != NativeStudyBoard.QuizRoute),
            route => Assert.NotNull(NativeActivityCatalog.ForRoute(route)));
    }

    [Theory]
    [InlineData(PlanActivityType.VocabularyReview, "vocab-quiz")]
    [InlineData(PlanActivityType.VocabularyGame, "vocab-matching")]
    [InlineData(PlanActivityType.Listening, "shadowing")]
    [InlineData(PlanActivityType.Shadowing, "shadowing")]
    [InlineData(PlanActivityType.VideoWatching, "video-watching")]
    [InlineData(PlanActivityType.SceneDescription, "scene")]
    public void PlanStepsMarkTheTileThatOpens(PlanActivityType activity, string route) =>
        Assert.Equal(route, NativeStudyBoard.TileRoute(activity));

    [Fact]
    public void MarksNumberStepsInPlanOrderAndNameTheFirstUnfinishedStepNext()
    {
        var cards = ImmutableArray.Create(
            Card("a", PlanActivityType.VocabularyReview, 10, done: true),
            Card("b", PlanActivityType.Reading, 10, spent: 4),
            Card("c", PlanActivityType.Writing, 15));

        var marks = NativeStudyBoard.Marks(cards);

        Assert.Equal(3, marks.Count);
        Assert.True(marks["vocab-quiz"] is { Step: 1, IsDone: true, IsNext: false, Fraction: 1 });
        var reading = marks["reading"];
        Assert.True(reading is { Step: 2, IsNext: true, IsResume: true, IsDone: false });
        Assert.Equal(0.4, reading.Fraction, 3);
        Assert.True(marks["writing"] is { Step: 3, IsNext: false, Fraction: 0 });
        Assert.Equal(25, NativeStudyBoard.RemainingMinutes(cards));
        Assert.Equal((1, 3), NativeStudyBoard.StepCount(cards));
    }

    [Fact]
    public void AStepNotYetDoneNeverReadsAsWhole()
    {
        Assert.Equal(0.99, NativeStudyBoard.Fraction(Card("a", PlanActivityType.Reading, 10, spent: 25)), 3);
        Assert.Equal(0, NativeStudyBoard.Fraction(Card("b", PlanActivityType.Reading, 0, spent: 5)));
    }

    [Fact]
    public void ACompletePlanHasNoNextStepAndNoTimeLeft()
    {
        var cards = ImmutableArray.Create(
            Card("a", PlanActivityType.VocabularyReview, 10, done: true),
            Card("b", PlanActivityType.Reading, 10, done: true));
        Assert.DoesNotContain(NativeStudyBoard.Marks(cards).Values, mark => mark.IsNext);
        Assert.Equal(0, NativeStudyBoard.RemainingMinutes(cards));
    }

    [Fact]
    public void FiltersHideTilesWithoutReorderingThem()
    {
        var marks = NativeStudyBoard.Marks([
            Card("a", PlanActivityType.Writing, 10),
            Card("b", PlanActivityType.VocabularyReview, 10)]);

        var plan = NativeStudyBoard.Visible(NativeStudyFilter.TodaysPlan, NativeDashboardMode.TodaysPlan, marks);
        // Fixed tile order, not the plan's order.
        Assert.Equal(["vocab-quiz", "writing"], plan.Select(tile => tile.Route));
        Assert.Equal(["cloze", "translation", "how-do-you-say", "word-association"],
            NativeStudyBoard.Visible(NativeStudyFilter.Build, NativeDashboardMode.TodaysPlan, marks).Select(tile => tile.Route));
        // Today's plan is not a filter in Self study: it reads as All there.
        Assert.DoesNotContain(NativeStudyFilter.TodaysPlan, NativeStudyBoard.Filters(NativeDashboardMode.ChooseOwn));
        Assert.Equal(15, NativeStudyBoard.Visible(NativeStudyFilter.TodaysPlan, NativeDashboardMode.ChooseOwn, marks).Length);
    }

    [Fact]
    public void SelfStudyWithNothingChosenLeavesOnlyOpenPracticeTilesOn()
    {
        var nothing = new NativeChooseOwnState([], [], [], null);
        var skillOnly = nothing with { SelectedSkillId = "skill" };
        var resourceOnly = nothing with { SelectedResourceIds = ["r"] };
        foreach (var tile in NativeStudyBoard.Tiles)
        {
            Assert.Equal(!tile.UsesFocusContent,
                NativeStudyBoard.IsAvailable(tile, NativeDashboardMode.ChooseOwn, nothing));
            Assert.True(NativeStudyBoard.IsAvailable(tile, NativeDashboardMode.ChooseOwn, skillOnly));
            Assert.True(NativeStudyBoard.IsAvailable(tile, NativeDashboardMode.ChooseOwn, resourceOnly));
            Assert.True(NativeStudyBoard.IsAvailable(tile, NativeDashboardMode.TodaysPlan, nothing));
        }
        Assert.Equal(3, NativeStudyBoard.Tiles.Count(tile => !tile.UsesFocusContent));
    }

    [Fact]
    public void GuidedContentIsThePlansResourcesInOrderAndItsFirstSkill()
    {
        var content = NativeStudyBoard.GuidedContent([
            Card("a", PlanActivityType.VocabularyReview, 10, skill: "skill-1"),
            Card("b", PlanActivityType.Reading, 10, resource: "r1", title: "First"),
            Card("c", PlanActivityType.Writing, 10, resource: "r2", skill: "skill-2", title: "Second"),
            Card("d", PlanActivityType.Shadowing, 10, resource: "r1", title: "First")]);
        Assert.Equal(["r1", "r2"], content.ResourceIds.ToArray());
        Assert.Equal(["First", "Second"], content.ResourceTitles.ToArray());
        Assert.Equal("skill-1", content.SkillId);
        Assert.True(NativeStudyBoard.GuidedContent([]).IsEmpty);
    }

    [Theory]
    [InlineData("ChooseOwn@2026-09-28", NativeDashboardMode.ChooseOwn)]
    [InlineData("ChooseOwn@2026-09-27", NativeDashboardMode.TodaysPlan)]
    [InlineData("ChooseOwn", NativeDashboardMode.TodaysPlan)]
    [InlineData("TodaysPlan", NativeDashboardMode.TodaysPlan)]
    [InlineData("ChooseOwn@not-a-date", NativeDashboardMode.TodaysPlan)]
    public void EachNewDayOpensOnGuided(string saved, NativeDashboardMode expected) =>
        Assert.Equal(expected, NativeStudyBoard.FocusOnOpen(saved, new DateOnly(2026, 9, 28)));

    [Fact]
    public async Task ResourceWordStatsCountOnlyTheOwnersWordsAndResources()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA, wordCount: 4, known: true);
        await fixture.SeedAsync(NativeSliceFixture.UserB, wordCount: 3);
        var repository = fixture.Provider.GetRequiredService<VocabularyProgressRepository>();
        var a = fixture.ResourceId(NativeSliceFixture.UserA);
        var b = fixture.ResourceId(NativeSliceFixture.UserB);

        var stats = await repository.GetResourceWordStatsAsync(NativeSliceFixture.UserA, [a, b]);

        // B's resource is not A's: it is left out, not counted.
        var only = Assert.Single(stats);
        Assert.Equal(a, only.Key);
        Assert.Equal(4, only.Value.Words);
        Assert.Equal(4, only.Value.Known);
        Assert.Equal(100, only.Value.MasteryPercent);
        var bStats = await repository.GetResourceWordStatsAsync(NativeSliceFixture.UserB, [a, b]);
        Assert.True(Assert.Single(bStats).Value is { Words: 3, Known: 0, MasteryPercent: 0 });
        Assert.Empty(await repository.GetResourceWordStatsAsync(string.Empty, [a]));
    }

    [Fact]
    public async Task TheStudyScreenCarriesCountsForThePlansAndTheChosenResources()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA, wordCount: 4, known: true);
        fixture.Activate(NativeSliceFixture.UserA);
        var resource = fixture.ResourceId(NativeSliceFixture.UserA);
        fixture.SetPlanActivities(NativeSliceFixture.UserA,
            (nameof(PlanActivityType.Reading), resource, null, 10, 1));

        var state = await fixture.Dashboard.LoadAsync();

        Assert.Equal(NativePhase.Ready, state.Phase);
        Assert.True(state.ResourceStats.TryGetValue(resource, out var stats));
        Assert.Equal(4, stats.Words);
        Assert.Equal("Korean", state.TargetLanguage);
        Assert.NotNull(state.ChooseOwn);
    }

    [Fact]
    public async Task GuidedLaunchOutsideThePlanTakesThePlansContentAndNoStep()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA);
        fixture.Activate(NativeSliceFixture.UserA);
        var resource = fixture.ResourceId(NativeSliceFixture.UserA);
        fixture.SetPlanActivities(NativeSliceFixture.UserA,
            (nameof(PlanActivityType.Reading), resource, null, 10, 1));
        var dashboard = fixture.Dashboard;
        Assert.Equal(NativePhase.Ready, (await dashboard.LoadAsync()).Phase);

        var launch = await dashboard.SelectGuidedLaunchAsync();

        Assert.NotNull(launch);
        Assert.Equal(NativeSliceFixture.UserA, launch.UserId);
        Assert.Equal([resource], launch.ResourceIds.ToArray());
        Assert.Equal(string.Empty, launch.PlanItemId);
    }

    [Fact]
    public async Task GuidedLaunchRefusesAPlanWhoseContentIsNoLongerTheOwners()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA);
        await fixture.SeedAsync(NativeSliceFixture.UserB);
        fixture.Activate(NativeSliceFixture.UserA);
        // A plan that names someone else's resource and no skill offers nothing to launch with.
        fixture.SetPlanActivities(NativeSliceFixture.UserA,
            (nameof(PlanActivityType.Reading), fixture.ResourceId(NativeSliceFixture.UserB), null, 10, 1));
        var dashboard = fixture.Dashboard;
        await dashboard.LoadAsync();

        Assert.Null(await dashboard.SelectGuidedLaunchAsync());
    }
}
