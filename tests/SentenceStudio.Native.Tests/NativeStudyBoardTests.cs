using System.Collections.Immutable;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using SentenceStudio.Data;
using SentenceStudio.Services.Progress;

namespace SentenceStudio.Native.Tests;

// The Study screen's rules (Study dashboard redesign, 2026-12-15).
public sealed class NativeStudyBoardTests
{
    // The iOS Study screen's presenter: both focuses on screen.
    private static NativeDashboardPresenter Board(NativeSliceFixture fixture)
    {
        var dashboard = fixture.Dashboard;
        dashboard.ShowsBothFocuses = true;
        return dashboard;
    }

    private static NativePlanCard Card(string id, PlanActivityType activity, int minutes, int spent = 0,
        bool done = false, string? resource = null, string? skill = null, string? title = null) =>
        new(id, activity, activity.ToString(), string.Empty, minutes, spent, done, resource, skill, [],
            ResourceTitle: title);

    [Fact]
    public void TilesKeepOneFixedOrderOfSeventeenWithNoPlanOnlyNames()
    {
        var routes = NativeStudyBoard.Tiles.Select(tile => tile.Route).ToArray();
        Assert.Equal(17, routes.Length);
        Assert.Equal(routes.Length, routes.Distinct().Count());
        Assert.Equal(
        [
            "daily-review", "vocab-quiz", "vocab-matching", "minimal-pairs", "reading", "video-watching", "conjugation", "cloze",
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
    public void TwoStepsOnOneTileAreReachedInTurn()
    {
        // The plan builder can make Listening and Shadowing in one plan; both open Shadowing.
        var listening = Card("a", PlanActivityType.Listening, 10);
        var shadowing = Card("b", PlanActivityType.Shadowing, 10);
        var first = NativeStudyBoard.Marks([listening, shadowing])["shadowing"];
        Assert.True(first is { Step: 1, IsNext: true });
        Assert.Equal("a", first.Card.Id);

        var second = NativeStudyBoard.Marks([listening with { IsCompleted = true }, shadowing])["shadowing"];
        Assert.True(second is { Step: 2, IsNext: true, IsDone: false });
        Assert.Equal("b", second.Card.Id);

        var both = NativeStudyBoard.Marks([listening with { IsCompleted = true }, shadowing with { IsCompleted = true }])["shadowing"];
        Assert.True(both is { Step: 2, IsDone: true });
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

        var plan = NativeStudyBoard.Visible(NativeStudyFilter.TodaysPlan, NativeDashboardMode.TodaysPlan, marks, "Korean");
        // Fixed tile order, not the plan's order.
        Assert.Equal(["vocab-quiz", "writing"], plan.Select(tile => tile.Route));
        Assert.Equal(["conjugation", "cloze", "translation", "how-do-you-say", "word-association"],
            NativeStudyBoard.Visible(NativeStudyFilter.Build, NativeDashboardMode.TodaysPlan, marks, "Korean").Select(tile => tile.Route));
        // Today's plan is not a filter in Self study: it reads as All there.
        Assert.DoesNotContain(NativeStudyFilter.TodaysPlan, NativeStudyBoard.Filters(NativeDashboardMode.ChooseOwn));
        Assert.Equal(17, NativeStudyBoard.Visible(NativeStudyFilter.TodaysPlan, NativeDashboardMode.ChooseOwn, marks, "Korean").Length);
        // Only Korean has the rules Conjugation asks about; an unknown language hides nothing.
        var german = NativeStudyBoard.Visible(NativeStudyFilter.All, NativeDashboardMode.ChooseOwn, marks, "German");
        Assert.Equal(16, german.Length);
        Assert.DoesNotContain(german, tile => tile.Route == "conjugation");
        Assert.Equal(17, NativeStudyBoard.Visible(NativeStudyFilter.All, NativeDashboardMode.ChooseOwn, marks, null).Length);
    }

    [Fact]
    public void SelfStudyWithNothingChosenLeavesOnTilesThatChooseTheirOwnWordsOrAskForAResource()
    {
        var nothing = new NativeChooseOwnState([], [], [], null);
        var skillOnly = nothing with { SelectedSkillId = "skill" };
        var resourceOnly = nothing with { SelectedResourceIds = ["r"] };
        foreach (var tile in NativeStudyBoard.Tiles)
        {
            Assert.Equal(!tile.UsesFocusContent || tile.Route is "reading" or "video-watching",
                NativeStudyBoard.IsAvailable(tile, NativeDashboardMode.ChooseOwn, nothing));
            Assert.True(NativeStudyBoard.IsAvailable(tile, NativeDashboardMode.ChooseOwn, skillOnly));
            Assert.True(NativeStudyBoard.IsAvailable(tile, NativeDashboardMode.ChooseOwn, resourceOnly));
        }
        Assert.Equal(5, NativeStudyBoard.Tiles.Count(tile => !tile.UsesFocusContent));
    }

    [Fact]
    public void UnderGuidedAContentTileNeedsAPlanStepOrThePlansContent()
    {
        var cloze = NativeStudyBoard.Tiles.Single(tile => tile.Route == "cloze");
        var reading = NativeStudyBoard.Tiles.Single(tile => tile.Route == "reading");
        var conversation = NativeStudyBoard.Tiles.Single(tile => tile.Route == "conversation");
        var marks = NativeStudyBoard.Marks([Card("a", PlanActivityType.Cloze, 10)]);
        var content = new NativeGuidedContent(["r"], ["Title"], null);

        // No plan (loading, empty, failed): only open practice starts.
        Assert.False(NativeStudyBoard.IsAvailable(cloze, NativeDashboardMode.TodaysPlan, null));
        Assert.True(NativeStudyBoard.IsAvailable(conversation, NativeDashboardMode.TodaysPlan, null));
        // Reading asks what to read.
        Assert.True(NativeStudyBoard.IsAvailable(reading, NativeDashboardMode.TodaysPlan, null));
        // A plan step, or a plan with content to lend.
        Assert.True(NativeStudyBoard.IsAvailable(cloze, NativeDashboardMode.TodaysPlan, null, marks));
        Assert.True(NativeStudyBoard.IsAvailable(cloze, NativeDashboardMode.TodaysPlan, null, guided: content));
        Assert.False(NativeStudyBoard.IsAvailable(cloze, NativeDashboardMode.TodaysPlan, null,
            NativeStudyBoard.Marks([]), NativeGuidedContent.None));
    }

    [Fact]
    public void ThePlanExplanationIsTheRationaleStoryFocusAreasAndResourceReasons_AndNullWhenThePlanSaysNothing()
    {
        var ready = new NativeDashboardState(NativePhase.Ready);
        Assert.Null(NativeStudyBoard.Explanation(ready));
        Assert.Null(NativeStudyBoard.Explanation(ready with { Rationale = "  " }));

        var narrative = new SentenceStudio.Contracts.Plans.PlanNarrativeDto
        {
            Story = "A story",
            FocusAreas = ["Verbs"],
            Resources = [new() { Id = "r", Title = "Book", MediaType = "Story", SelectionReason = "Due words" }],
        };
        var explanation = NativeStudyBoard.Explanation(ready with { Rationale = "Why", Narrative = narrative });

        Assert.NotNull(explanation);
        Assert.Equal("Why", explanation.Rationale);
        Assert.Equal("A story", explanation.Story);
        Assert.Equal("Verbs", Assert.Single(explanation.FocusAreas));
        Assert.Equal(new StudyResourceReason("Book", "Due words"), Assert.Single(explanation.Resources));
        Assert.Null(NativeStudyBoard.Explanation(new NativeDashboardState(NativePhase.Loading) with { Rationale = "Why" }));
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

        var state = await Board(fixture).LoadAsync();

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
        var dashboard = Board(fixture);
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
        var dashboard = Board(fixture);
        await dashboard.LoadAsync();

        Assert.Null(await dashboard.SelectGuidedLaunchAsync());
    }

    [Fact]
    public async Task GuidedLaunchNeedsThisOwnersLoadedPlan()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA);
        await fixture.SeedAsync(NativeSliceFixture.UserB);
        fixture.Activate(NativeSliceFixture.UserA);
        fixture.SetPlanActivities(NativeSliceFixture.UserA,
            (nameof(PlanActivityType.Reading), fixture.ResourceId(NativeSliceFixture.UserA), null, 10, 1));
        var dashboard = Board(fixture);
        // Nothing loaded yet: no plan to lend content.
        Assert.Null(await dashboard.SelectGuidedLaunchAsync());
        Assert.Equal(NativePhase.Ready, (await dashboard.LoadAsync()).Phase);
        Assert.NotNull(await dashboard.SelectGuidedLaunchAsync());

        // Another owner is now active: A's plan is not lent to B.
        fixture.Activate(NativeSliceFixture.UserB);
        Assert.Null(await dashboard.SelectGuidedLaunchAsync());
    }

    [Fact]
    public async Task OpenPracticeStartsWithNothingChosen()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA);
        fixture.Activate(NativeSliceFixture.UserA);
        var selection = Board(fixture).SelectOpenPracticeLaunch();
        Assert.NotNull(selection);
        Assert.Empty(selection.ResourceIds);
        Assert.Null(selection.SkillId);
        var launcher = fixture.Provider.GetRequiredService<NativeActivityLaunchService>();
        foreach (var route in NativeStudyBoard.Tiles.Where(tile => !tile.UsesFocusContent).Select(tile => tile.Route))
            Assert.NotNull(await launcher.FromChooseOwnAsync(selection, route));
    }

    [Fact]
    public async Task SelfStudyLoadStillReadsTodaysPlanForTheGuidedCard()
    {
        // With both focus cards on screen, the collapsed Guided card shows the plan's steps, so
        // the plan is read, or made, under Self study too. The two-mode dashboard (Android)
        // keeps its own rule: NativeDashboardProjectionTests.
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA);
        fixture.Activate(NativeSliceFixture.UserA);
        var dashboard = Board(fixture);
        dashboard.SetMode(NativeDashboardMode.ChooseOwn);

        var state = await dashboard.LoadAsync();
        Assert.Equal(NativeDashboardMode.ChooseOwn, state.Mode);
        Assert.NotNull(state.ChooseOwn);
        Assert.Equal(NativePhase.Ready, state.Phase);
        Assert.False(state.Cards.IsDefaultOrEmpty);
        using var verify = fixture.Scope();
        Assert.Single(await verify.ServiceProvider.GetRequiredService<ApplicationDbContext>()
            .DailyPlans.ToListAsync());
    }

    [Fact]
    public async Task SelfStudyIsKeptForTheDayItWasChosenAndEachNewDayOpensOnGuided()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA);
        await fixture.SeedAsync(NativeSliceFixture.UserB);
        fixture.Activate(NativeSliceFixture.UserA);
        var dashboard = Board(fixture);
        Assert.Equal(NativeDashboardMode.TodaysPlan, (await dashboard.LoadAsync()).Mode);
        Assert.Equal(NativeDashboardMode.ChooseOwn, dashboard.SetMode(NativeDashboardMode.ChooseOwn).Mode);
        var planDay = (await dashboard.LoadAsync()).PlanDate!.Value;
        static string Day(DateOnly day) => day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal("ChooseOwn@" + Day(planDay),
            fixture.Preferences.Get("DashboardMode:" + NativeSliceFixture.UserA, string.Empty));

        fixture.Restart();
        fixture.Activate(NativeSliceFixture.UserA);
        Assert.Equal(NativeDashboardMode.ChooseOwn, (await Board(fixture).LoadAsync()).Mode);
        fixture.Activate(NativeSliceFixture.UserB);
        Assert.Equal(NativeDashboardMode.TodaysPlan, (await Board(fixture).LoadAsync()).Mode);

        foreach (var saved in new[] { "ChooseOwn@" + Day(planDay.AddDays(-1)), "ChooseOwn" })
        {
            fixture.Preferences.Set("DashboardMode:" + NativeSliceFixture.UserA, saved);
            fixture.Restart();
            fixture.Activate(NativeSliceFixture.UserA);
            Assert.Equal(NativeDashboardMode.TodaysPlan, (await Board(fixture).LoadAsync()).Mode);
        }
    }

    [Fact]
    public async Task TheTwoModeDashboardReadsNoWordCounts()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA, known: true);
        fixture.Activate(NativeSliceFixture.UserA);
        fixture.SetPlanActivities(NativeSliceFixture.UserA,
            (nameof(PlanActivityType.Reading), fixture.ResourceId(NativeSliceFixture.UserA), null, 10, 1));
        Assert.Empty((await fixture.Dashboard.LoadAsync()).ResourceStats);
    }

    // The rules are StudyBoardRules in Shared, which the web and MAUI read; the native types map
    // onto them.
    [Fact]
    public void TheNativeRulesAreTheSharedRules()
    {
        Assert.Equal(Enum.GetNames<StudyActivityGroup>(), Enum.GetNames<NativeActivityGroup>());
        Assert.Equal(Enum.GetNames<StudyActivityFilter>(), Enum.GetNames<NativeStudyFilter>());
        foreach (var group in Enum.GetValues<StudyActivityGroup>())
            Assert.Equal(group.ToString(), ((NativeActivityGroup)group).ToString());
        foreach (var filter in Enum.GetValues<StudyActivityFilter>())
            Assert.Equal(filter.ToString(), ((NativeStudyFilter)filter).ToString());
        Assert.Equal(StudyBoardRules.Tiles.Select(tile => (tile.Route, tile.LabelKey, tile.Group.ToString())),
            NativeStudyBoard.Tiles.Select(tile => (tile.Route, tile.LabelKey, tile.Group.ToString())));
        // Every plan step marks the tile the catalogue opens for it.
        foreach (var activity in Enum.GetValues<PlanActivityType>())
            Assert.Equal(
                activity == PlanActivityType.VocabularyReview
                    ? NativeStudyBoard.QuizRoute
                    : NativeActivityCatalog.ForPlanType(activity)?.Route,
                StudyBoardRules.TileRoute(activity));
    }
}
