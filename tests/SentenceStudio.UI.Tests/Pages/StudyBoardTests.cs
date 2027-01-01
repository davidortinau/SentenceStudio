using System.Collections.Immutable;
using Microsoft.AspNetCore.Components;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Services.Progress;
using SentenceStudio.Shared.Models;
using SentenceStudio.UI.Tests.Activities;
using SentenceStudio.WebUI.Services;
using SentenceStudio.WebUI.Shared;
using IndexPage = SentenceStudio.WebUI.Pages.Index;

namespace SentenceStudio.UI.Tests.Pages;

/// <summary>
/// The Study page's board on the web and MAUI apps (parity plan step 5, after the iOS redesign):
/// the header, the Guided and Self study focus cards, Recent, and one Activities card; the shared
/// rules every client reads (StudyBoardRules, StudyDayData, ActivityResources) on scratch SQLite with
/// two learners. Only the first learner is signed in.
/// </summary>
public sealed class StudyBoardTests
{
    private const string Owner = ActivityPageFixture.OwnerA;
    private const string Other = ActivityPageFixture.OwnerB;
    private static readonly BlazorLocalizationService Text = new();

    // ---- The shared rules ----------------------------------------------------------------------

    [Fact]
    public void Rules_SeventeenTilesInOneOrder_WithVideoWatching()
    {
        StudyBoardRules.Tiles.Select(tile => tile.Route).Should().Equal(
            "daily-review", "vocab-quiz", "vocab-matching", "minimal-pairs", "reading", "video-watching", "conjugation", "cloze",
            "translation", "how-do-you-say", "word-association", "writing", "diary", "shadowing",
            "conversation", "scene", "numberdrill");
        // Every plan step's tile is one the web can open.
        foreach (var activity in Enum.GetValues<PlanActivityType>())
            StudyBoardRules.TileRoute(activity).Should().Be(PlanActivityPresentation.Route(activity));
    }

    [Fact]
    public void Rules_MarkEachStepOnItsTile_TheFirstNotDoneIsNext_AndTheFilterKeepsThePlan()
    {
        StudyPlanStep[] steps =
        [
            new("s1", PlanActivityType.VocabularyReview, 10, 10, true),
            new("s2", PlanActivityType.Listening, 10, 4, false, "r1", "Story"),
            new("s3", PlanActivityType.Shadowing, 5, 0, false),
            new("s4", PlanActivityType.Reading, 8, 0, false, "r1", "Story", "k1"),
        ];

        var marks = StudyBoardRules.Marks(steps);

        marks.Keys.Should().BeEquivalentTo(["vocab-quiz", "shadowing", "reading"]);
        marks["vocab-quiz"].IsDone.Should().BeTrue();
        marks["shadowing"].Number.Should().Be(2, "Listening and Shadowing open one tile, which carries the first not done");
        marks["shadowing"].IsNext.Should().BeTrue();
        marks["shadowing"].IsResume.Should().BeTrue("minutes are spent on it");
        marks["shadowing"].Fraction.Should().BeApproximately(0.4, 0.001);
        StudyBoardRules.RemainingMinutes(steps).Should().Be(23);
        StudyBoardRules.StepCount(steps).Should().Be((1, 4));
        StudyBoardRules.GuidedContent(steps).Should().BeEquivalentTo(new StudyGuidedContent(["r1"], ["Story"], "k1"));
        StudyBoardRules.Visible(StudyActivityFilter.TodaysPlan, StudyFocus.Guided, marks.Keys, "Korean")
            .Select(tile => tile.Route).Should().Equal("vocab-quiz", "reading", "shadowing");
        StudyBoardRules.Visible(StudyActivityFilter.TodaysPlan, StudyFocus.SelfStudy, marks.Keys, "Korean")
            .Should().HaveCount(17, "Today's plan means nothing in Self study");
        StudyBoardRules.Filters(StudyFocus.SelfStudy).Should().NotContain(StudyActivityFilter.TodaysPlan);
    }

    [Fact]
    public void Rules_SelfStudyIsKeptOnlyForTheDayItWasChosen()
    {
        var today = new DateOnly(2026, 12, 18);
        var saved = StudyBoardRules.FocusValue(StudyFocus.SelfStudy, today);

        StudyBoardRules.FocusOnOpen(saved, today).Should().Be(StudyFocus.SelfStudy);
        StudyBoardRules.FocusOnOpen(saved, today.AddDays(1)).Should().Be(StudyFocus.Guided);
        StudyBoardRules.FocusOnOpen("ChooseOwn", today).Should().Be(StudyFocus.Guided, "the old undated mode is not kept");
        StudyBoardRules.FocusOnOpen(null, today).Should().Be(StudyFocus.Guided);
    }

    [Fact]
    public async Task Recent_ACombination_IsOneRowOfItsOwner_LastUsedFirst_InTheTargetLanguage()
    {
        await using var fixture = await CreateAsync();
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var t0 = new DateTime(2026, 12, 17, 9, 0, 0, DateTimeKind.Utc);

        var first = await StudyDayQueries.RecordSelfStudyAsync(db, Owner, ["r2", "r1"], "k1", t0);
        await StudyDayQueries.RecordSelfStudyAsync(db, Owner, ["r3"], null, t0.AddMinutes(5));
        var again = await StudyDayQueries.RecordSelfStudyAsync(db, Owner, ["r1", "r2", " r1 "], "k1", t0.AddMinutes(10));
        await StudyDayQueries.RecordSelfStudyAsync(db, Other, ["theirs"], null, t0.AddMinutes(20));

        again!.Value.Entry.Id.Should().Be(first!.Value.Entry.Id, "the same combination in any order is one row");
        again.Value.Entry.Id.Should().Be(SyncIds.SelfStudyRecent(Owner, "Korean", ["r1", "r2"], "k1"));
        var mine = await StudyDayQueries.ReadRecentInTargetLanguageAsync(db, Owner, 10);
        mine.Select(row => (string.Join(",", row.ResourceIds), row.SkillId)).Should().Equal(("r1,r2", "k1"), ("r3", (string?)null));
        mine[0].LastStudiedAt.Should().Be(t0.AddMinutes(10));
        (await db.SelfStudyRecents.AsNoTracking().Where(row => row.UserProfileId == Owner).CountAsync()).Should().Be(2);
        (await StudyDayQueries.ReadRecentInTargetLanguageAsync(db, Other, 10)).Should().ContainSingle()
            .Which.ResourceIds.Should().Equal("theirs");
        (await StudyDayQueries.ReadRecentAsync(db, Owner, "Spanish", 10)).Should().BeEmpty("Recent is per language");
    }

    [Fact]
    public async Task Recent_NothingChosen_OrNoTargetLanguage_RecordsNothing()
    {
        await using var fixture = await CreateAsync();
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await db.UserProfiles.Where(profile => profile.Id == Other)
            .ExecuteUpdateAsync(set => set.SetProperty(profile => profile.TargetLanguage, string.Empty));

        (await StudyDayQueries.RecordSelfStudyAsync(db, Owner, [], "  ", DateTime.UtcNow)).Should().BeNull();
        (await StudyDayQueries.RecordSelfStudyAsync(db, Other, ["r1"], null, DateTime.UtcNow)).Should().BeNull();
        (await StudyDayQueries.RecordSelfStudyAsync(db, "nobody", ["r1"], null, DateTime.UtcNow)).Should().BeNull();
        (await db.SelfStudyRecents.CountAsync()).Should().Be(0);
        var absent = () => StudyDayQueries.RecordSelfStudyAsync(db, "", ["r1"], null, DateTime.UtcNow);
        await absent.Should().ThrowAsync<ArgumentException>("an absent owner is never written for");
    }

    [Fact]
    public async Task Today_CountsTheOwnersWordsInTheTargetLanguage_ByWhereTheDayTookThem()
    {
        await using var fixture = await CreateAsync();
        var (_, mine) = await fixture.SeedResourceAsync(Owner, ("물", "water"), ("밥", "rice"), ("집", "house"));
        var (_, theirs) = await fixture.SeedResourceAsync(Other, ("사람", "person"));
        var dayStart = new DateTime(2026, 12, 18, 6, 0, 0, DateTimeKind.Utc);
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        void Change(string owner, string word, VocabularyStage from, VocabularyStage to, DateTime at) =>
            db.VocabularyStageChanges.Add(new VocabularyStageChange
            {
                Id = Guid.NewGuid().ToString(), UserProfileId = owner, VocabularyWordId = word,
                FromStage = from, ToStage = to, ChangedAt = at,
            });
        // Water: New to Known today. Rice: Learning to Known and back to Learning, so no move.
        // House: Known yesterday, which is not today's.
        Change(Owner, mine[0].Id, VocabularyStage.New, VocabularyStage.Learning, dayStart.AddHours(1));
        Change(Owner, mine[0].Id, VocabularyStage.Learning, VocabularyStage.Known, dayStart.AddHours(2));
        Change(Owner, mine[1].Id, VocabularyStage.Learning, VocabularyStage.Known, dayStart.AddHours(1));
        Change(Owner, mine[1].Id, VocabularyStage.Known, VocabularyStage.Learning, dayStart.AddHours(3));
        Change(Owner, mine[2].Id, VocabularyStage.Learning, VocabularyStage.Known, dayStart.AddHours(-1));
        Change(Other, theirs[0].Id, VocabularyStage.New, VocabularyStage.Known, dayStart.AddHours(1));
        await db.SaveChangesAsync();

        (await StudyDayQueries.ReadTodayAsync(db, Owner, dayStart)).Should().Be(new StudyDayCounts(1, 1));
        (await StudyDayQueries.ReadTodayAsync(db, Other, dayStart)).Should().Be(new StudyDayCounts(1, 1));
        await db.UserProfiles.Where(profile => profile.Id == Owner)
            .ExecuteUpdateAsync(set => set.SetProperty(profile => profile.TargetLanguage, "Spanish"));
        (await StudyDayQueries.ReadTodayAsync(db, Owner, dayStart)).HasStudied.Should().BeFalse("the Korean words are not Spanish's");
    }

    [Fact]
    public void Shown_LeavesOutTheCurrentChoice_AndWhatIsGone_UpToThree()
    {
        var at = new DateTime(2026, 12, 18, 0, 0, 0, DateTimeKind.Utc);
        SelfStudyRecentEntry Row(string id, int minutes, string? skill, params string[] resources) =>
            new(id, [.. resources], skill, at.AddMinutes(minutes));
        SelfStudyRecentEntry[] rows =
        [
            Row("current", 9, "k1", "r2", "r1"), Row("gone", 8, "k-gone", "r-gone"), Row("a", 7, null, "r1", "r-gone"),
            Row("b", 6, "k1"), Row("c", 5, null, "r2"), Row("d", 4, null, "r3"),
        ];

        var shown = StudyDayData.Shown(rows, ["r1", "r2"], "k1",
            new HashSet<string> { "r1", "r2", "r3" }, new HashSet<string> { "k1" }, 3);

        shown.Select(row => row.Id).Should().Equal("a", "b", "c");
        shown[0].ResourceIds.Should().Equal("r1");
    }

    [Fact]
    public async Task TheGuidedCard_ExplainsThePlan_InAPanelOpenedByAButton()
    {
        await using var fixture = await CreateAsync();
        var (id, _) = await fixture.Renderer.RenderAsync<IndexPage>();

        Has(fixture, id, "study-guided-explain").Should().BeTrue("the plan carries a narrative and a rationale");
        Has(fixture, id, "study-guided-explain-panel").Should().BeFalse("it opens on a click");
        Attribute(fixture, id, "study-guided-explain", "aria-label").Should().Be(Text["Dashboard_ExplainPlan"]);

        await fixture.Renderer.ClickElementAsync(id, "data-testid", "study-guided-explain");

        Has(fixture, id, "study-guided-explain-panel").Should().BeTrue();
        var text = fixture.Renderer.RenderedText(id);
        text.Should().Contain("A rationale for today").And.Contain("story").And.Contain("focus")
            .And.Contain(Text["Dashboard_PlanFocusAreas"]);

        await fixture.Renderer.ClickElementAsync(id, "data-testid", "study-guided-explain-close");

        Has(fixture, id, "study-guided-explain-panel").Should().BeFalse();
    }

    [Fact]
    public async Task TheGuidedCard_StaysClosed_WhenThePlanComesBackAfterTheExplanationWentAway()
    {
        await using var fixture = await CreateAsync();
        var (id, page) = await fixture.Renderer.RenderAsync<IndexPage>();
        var plan = fixture.Services.GetRequiredService<IProgressService>();
        var progress = (PlanProgress)(object)plan;

        await fixture.Renderer.ClickElementAsync(id, "data-testid", "study-guided-explain");
        Has(fixture, id, "study-guided-explain-panel").Should().BeTrue();

        var explained = progress.Plan;
        progress.Plan = null;
        await fixture.Renderer.InvokeAsync(page, "GeneratePlanAsync");
        Has(fixture, id, "study-guided-explain").Should().BeFalse("no plan is loaded");
        Has(fixture, id, "study-guided-explain-panel").Should().BeFalse();

        progress.Plan = explained;
        await fixture.Renderer.InvokeAsync(page, "GeneratePlanAsync");

        Has(fixture, id, "study-guided-explain").Should().BeTrue();
        Has(fixture, id, "study-guided-explain-panel").Should().BeFalse("the learner did not open it again");
        Attribute(fixture, id, "study-guided-explain", "aria-expanded").Should().Be("false");
    }

    [Fact]
    public async Task Generate_ThatMakesNoSteps_SaysSo()
    {
        await using var fixture = await CreateAsync();
        var (id, page) = await fixture.Renderer.RenderAsync<IndexPage>();
        var plan = fixture.Services.GetRequiredService<IProgressService>();
        var progress = (PlanProgress)(object)plan;
        progress.Plan = progress.Plan! with { Items = [], TotalCount = 0 };

        await fixture.Renderer.InvokeAsync(page, "GeneratePlanAsync");

        Has(fixture, id, "study-guided-error").Should().BeTrue();
        Has(fixture, id, "study-guided-retry").Should().BeTrue();
    }

    [Fact]
    public async Task Guided_TheSkillRow_OpensTheSkillsDetails_AndNavigatesNowhere()
    {
        await using var fixture = await CreateAsync();
        var (id, _) = await fixture.Renderer.RenderAsync<IndexPage>();

        Attribute(fixture, id, "study-guided-skill-link", "aria-label").Should().StartWith(Text["Study_Skill"]);
        Has(fixture, id, "study-guided-skill-panel").Should().BeFalse("it opens on a click");

        await fixture.Renderer.ClickElementAsync(id, "data-testid", "study-guided-skill-link");

        Has(fixture, id, "study-guided-skill-panel").Should().BeTrue();
        Has(fixture, id, "study-guided-explain-panel").Should().BeFalse("the skill row shows the skill, not why this plan");
        fixture.Renderer.RenderedText(id).Should().Contain("Skill A").And.Contain("Ordering at a cafe and asking for the bill.");
        Attribute(fixture, id, "study-guided-skill-link", "aria-expanded").Should().Be("true");
        fixture.Navigation.Visited.Should().BeEmpty("the skill row does not open the skill's editor");

        await fixture.Renderer.ClickElementAsync(id, "data-testid", "study-guided-explain");
        Has(fixture, id, "study-guided-explain-panel").Should().BeTrue();
        Has(fixture, id, "study-guided-skill-panel").Should().BeFalse("one panel at a time");

        await fixture.Renderer.ClickElementAsync(id, "data-testid", "study-guided-skill-link");
        await fixture.Renderer.ClickElementAsync(id, "data-testid", "study-guided-skill-close");
        Has(fixture, id, "study-guided-skill-panel").Should().BeFalse();
    }

    [Fact]
    public async Task Guided_ASkillWithNoDescription_SaysSo()
    {
        await using var fixture = await CreateAsync(explained: false);
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            (await db.SkillProfiles.SingleAsync(skill => skill.Id == "skill-a")).Description = null;
            await db.SaveChangesAsync();
        }
        var (id, _) = await fixture.Renderer.RenderAsync<IndexPage>();

        await fixture.Renderer.ClickElementAsync(id, "data-testid", "study-guided-skill-link");

        Has(fixture, id, "study-guided-skill-empty").Should().BeTrue("a plan with no explanation still shows its skill");
        fixture.Renderer.RenderedText(id).Should().Contain(Text["Study_SkillNoDescription"]);
    }

    [Fact]
    public async Task Guided_ASkillTheLearnerDeleted_StaysPlainText()
    {
        await using var fixture = await CreateAsync();
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.SkillProfiles.Remove(await db.SkillProfiles.SingleAsync(skill => skill.Id == "skill-a"));
            await db.SaveChangesAsync();
        }
        var (id, _) = await fixture.Renderer.RenderAsync<IndexPage>();

        Has(fixture, id, "study-guided-skill-link").Should().BeFalse("a deleted skill has no details to show");
    }

    [Fact]
    public async Task Guided_TheHeaderIcons_AreTouchTargetsWithRoomBetweenThem()
    {
        await using var fixture = await CreateAsync();
        var (id, _) = await fixture.Renderer.RenderAsync<IndexPage>();

        Attribute(fixture, id, "study-guided-explain", "class").Should().Contain("study-icon-button");
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !Directory.Exists(Path.Combine(root.FullName, "src")))
            root = root.Parent;
        var css = File.ReadAllText(Path.Combine(root!.FullName, "src", "SentenceStudio.UI", "wwwroot", "css", "app.css"));
        css.Should().MatchRegex(@"\.study-icon-button \{[^}]*min-width: 44px;[^}]*min-height: 44px;");
        css.Should().MatchRegex(@"\.study-guided-actions \{[^}]*gap: 0\.5rem;");
    }

    [Fact]
    public async Task TheGuidedCard_HasNoExplainButton_WhenThePlanCarriesNoRationaleOrNarrative()
    {
        await using var fixture = await CreateAsync(explained: false);
        var (id, _) = await fixture.Renderer.RenderAsync<IndexPage>();

        Has(fixture, id, "study-focus-guided").Should().BeTrue();
        Has(fixture, id, "study-guided-explain").Should().BeFalse();
    }

    // ---- The page ------------------------------------------------------------------------------

    [Fact]
    public async Task ThePage_IsTheHeaderTheFocusCardsAndOneActivitiesCard_WithoutTheOldSections()
    {
        await using var fixture = await CreateAsync();
        var (id, page) = await fixture.Renderer.RenderAsync<IndexPage>();

        foreach (var section in new[] { "study-header", "study-summary", "study-today", "study-streak",
                     "study-focus-guided", "study-focus-self-collapsed", "study-activities" })
            Has(fixture, id, section).Should().BeTrue(section);
        var text = fixture.Renderer.RenderedText(id);
        text.Should().Contain(string.Format(Text["Study_SummarySpoken"], "2", "0") + ", " + string.Format(Text["Study_Accuracy"], 50),
            "the whole line is one sentence for a screen reader");
        text.Should().Contain(string.Format(Text["Study_PreviewCounts"], 3, 4));
        text.Should().Contain("3 new words and 4 in review today", "the Guided card counts as the pill does");
        text.Should().Contain(string.Format(Text["Dashboard_DayStreak"], 5));
        foreach (var removed in new[] { "Dashboard_TodaysInsight", "Dashboard_StrugglingWith", "Dashboard_FocusAreas",
                     "Dashboard_TotalWordsLabel", "Dashboard_WeeklyAccuracyLabel", "Dashboard_TodaysPlan", "Dashboard_ChooseMyOwn", "Dashboard_TodaysProgress" })
            text.Should().NotContain(Text[removed], removed + " is gone, as on iOS");
        text.Should().NotContain("Numbers");
        Has(fixture, id, "study-refresh").Should().BeFalse("Study has no Refresh; Sync now is in Settings");
        Members.Get<StudyFocus>(page, "focus").Should().Be(StudyFocus.Guided);
    }

    [Fact]
    public async Task TheSmallMountain_HasTheWordsOfTheFocusInUse_AndNoneWithNothingChosen()
    {
        await using var fixture = await CreateAsync();
        var (id, page) = await fixture.Renderer.RenderAsync<IndexPage>();
        TodaysWords? Words() => Members.Get<TodaysWords?>(page, "todaysWords");

        Words()!.Words.Should().HaveCount(2, "the plan names no focus words, so they are its resource's");
        Members.Get<TodaysSet?>(page, "todaysSet")!.ResourceIds.Should().Equal(fixture.ResourceOf(Owner));

        await fixture.Renderer.ClickElementAsync(id, "data-testid", "study-focus-self-collapsed");
        Words().Should().BeNull("nothing is chosen in Self study");
        await fixture.Renderer.ClickElementAsync(id, "data-testid", "study-focus-guided-collapsed");
        Words()!.Words.Should().HaveCount(2);
    }

    [Fact]
    public async Task TheDay_OpensOnGuided_AndSelfStudyIsKeptForThatDayOnly_ForTheLearnerWhoChoseIt()
    {
        await using var fixture = await CreateAsync();
        var (id, page) = await fixture.Renderer.RenderAsync<IndexPage>();

        await fixture.Renderer.ClickElementAsync(id, "data-testid", "study-focus-self-collapsed");

        Members.Get<StudyFocus>(page, "focus").Should().Be(StudyFocus.SelfStudy);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        fixture.Preferences.Get("StudyFocus:" + Owner, string.Empty).Should().Be("ChooseOwn@" + today.ToString("yyyy-MM-dd"));
        fixture.Preferences.Get("StudyFocus:" + Other, "unset").Should().Be("unset");
        Has(fixture, id, "study-focus-guided-collapsed").Should().BeTrue("the Guided card collapses to a row");
        Attribute(fixture, id, "study-focus-self", "hidden").Should().BeNull("Self study's card is in use");

        // The same day it opens on Self study; another learner, and a later day, open on Guided.
        var (_, again) = await fixture.Renderer.RenderAsync<IndexPage>();
        Members.Get<StudyFocus>(again, "focus").Should().Be(StudyFocus.SelfStudy);
        fixture.Preferences.Set("StudyFocus:" + Owner, "ChooseOwn@" + today.AddDays(-1).ToString("yyyy-MM-dd"));
        var (_, tomorrow) = await fixture.Renderer.RenderAsync<IndexPage>();
        Members.Get<StudyFocus>(tomorrow, "focus").Should().Be(StudyFocus.Guided);
        fixture.Preferences.Set("StudyFocus:" + Owner, "ChooseOwn@" + today.ToString("yyyy-MM-dd"));
        fixture.Preferences.ActiveId = Other;
        var (_, theirs) = await fixture.Renderer.RenderAsync<IndexPage>();
        Members.Get<StudyFocus>(theirs, "focus").Should().Be(StudyFocus.Guided);
    }

    [Fact]
    public async Task Guided_NumbersThePlansTiles_AndANumberedTileOpensItsStep()
    {
        await using var fixture = await CreateAsync();
        var (id, _) = await fixture.Renderer.RenderAsync<IndexPage>();

        Attribute(fixture, id, "study-tile-vocab-quiz-ring", "data-fraction").Should().Be("1");
        Attribute(fixture, id, "study-tile-reading", "aria-label").Should().Be(string.Join(", ", Text["Activity_Reading"],
            string.Format(Text["Study_StepState"], 2, 2, 0), Text["Study_Next"]));
        fixture.Renderer.RenderedText(id).Should().Contain(string.Format(Text["Study_MinutesToGo"], 8));
        Has(fixture, id, "study-tile-video-watching").Should().BeTrue();

        await fixture.Renderer.ClickElementAsync(id, "data-testid", "study-tile-reading");

        fixture.Navigation.Visited.Should().ContainSingle().Which.Should()
            .Be($"/reading?resourceId={fixture.ResourceOf(Owner)}&skillId=skill-a&planItemId=step-2");
        (await fixture.RowsAsync<SelfStudyRecent>()).Should().BeEmpty("a plan step is not Self study");
    }

    [Fact]
    public async Task Guided_ATileOutsideThePlan_TakesThePlansResources_WithNoStep()
    {
        await using var fixture = await CreateAsync();
        var (id, _) = await fixture.Renderer.RenderAsync<IndexPage>();

        await fixture.Renderer.ClickElementAsync(id, "data-testid", "study-tile-writing");

        fixture.Navigation.Visited.Should().ContainSingle()
            .Which.Should().Be($"/writing?resourceId={fixture.ResourceOf(Owner)}&skillId=skill-a");
    }

    [Fact]
    public async Task TheFilter_KeepsAGroup_AndOffersTodaysPlanOnlyUnderGuided()
    {
        await using var fixture = await CreateAsync();
        var (id, page) = await fixture.Renderer.RenderAsync<IndexPage>();

        await fixture.Renderer.ClickElementAsync(id, "data-testid", "study-filter-option-todaysplan");
        Tiles(fixture, id).Should().Equal("vocab-quiz", "reading");
        await fixture.Renderer.ClickElementAsync(id, "data-testid", "study-filter-option-recognize");
        Tiles(fixture, id).Should().Equal("vocab-quiz", "vocab-matching", "minimal-pairs");
        Attribute(fixture, id, "study-filter", "aria-label").Should()
            .Be($"{Text["Study_Filter"]}, {Text["Study_GroupRecognize"]}");

        await fixture.Renderer.ClickElementAsync(id, "data-testid", "study-filter-option-todaysplan");
        await fixture.Renderer.ClickElementAsync(id, "data-testid", "study-focus-self-collapsed");
        Members.Get<StudyActivityFilter>(page, "studyFilter").Should().Be(StudyActivityFilter.All);
        Has(fixture, id, "study-filter-option-todaysplan").Should().BeFalse();
        Tiles(fixture, id).Should().HaveCount(17);
    }

    [Fact]
    public async Task SelfStudy_WithNothingChosen_LeavesTheContentTilesOff_AndOpenPracticeStarts()
    {
        await using var fixture = await CreateAsync();
        var (id, page) = await fixture.Renderer.RenderAsync<IndexPage>();
        await fixture.Renderer.ClickElementAsync(id, "data-testid", "study-focus-self-collapsed");

        Attribute(fixture, id, "study-tile-cloze", "disabled").Should().Be("True");
        Attribute(fixture, id, "study-tile-cloze", "aria-label").Should().EndWith(Text["Study_Unavailable"]);
        Attribute(fixture, id, "study-tile-conversation", "disabled").Should().BeNull("a false disabled is not drawn");
        fixture.Renderer.RenderedText(id).Should().Contain(Text["Study_ChooseResources"]);

        await fixture.Renderer.ClickElementAsync(id, "data-testid", "study-tile-conversation");

        fixture.Navigation.Visited.Should().Equal("/conversation");
    }

    [Fact]
    public async Task SelfStudy_WithNothingChosen_ReadingAsksWhatToRead()
    {
        await using var fixture = await CreateAsync();
        var (id, page) = await fixture.Renderer.RenderAsync<IndexPage>();
        await fixture.Renderer.ClickElementAsync(id, "data-testid", "study-focus-self-collapsed");

        await fixture.Renderer.ClickElementAsync(id, "data-testid", "study-tile-reading");

        var picker = Members.Get<(string Route, ImmutableArray<ActivityResourceOption> Offered, ActivityMaterialOffer? Material)?>(page, "resourcePicker");
        picker!.Value.Route.Should().Be("reading");
        fixture.Navigation.Visited.Should().BeEmpty();
        fixture.Renderer.RenderedText(id).Should().Contain(Text["Material_TextTitle"], "nothing of theirs can be read");

        await fixture.Renderer.TypeIntoAsync(id, "material-written", "오늘은 날씨가 좋아요. 공원에 갔어요.");
        await fixture.Renderer.ClickElementAsync(id, "data-testid", "material-add");

        var made = (await fixture.RowsAsync<LearningResource>()).Single(row => row.Transcript is not null);
        made.UserProfileId.Should().Be(Owner);
        fixture.Navigation.Visited.Should().Equal($"/reading?resourceId={made.Id}");
    }

    [Fact]
    public async Task ClosingTheDialogWhileSomethingIsAdded_OpensNothing()
    {
        await using var fixture = await CreateAsync();
        var youTube = fixture.Services.GetRequiredService<FakeYouTube>();
        youTube.Hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var (id, _) = await fixture.Renderer.RenderAsync<IndexPage>();
        await fixture.Renderer.ClickElementAsync(id, "data-testid", "study-tile-video-watching");
        await fixture.Renderer.TypeIntoAsync(id, "material-link", "https://youtu.be/dQw4w9WgXcQ");
        var adding = fixture.Renderer.ChangeElementAsync(id, "material-link-form", null, "onsubmit");

        await fixture.Renderer.ClickElementAsync(id, "data-testid", "study-resource-cancel");
        youTube.Hold.SetResult();
        await adding;

        fixture.Navigation.Visited.Should().BeEmpty();
        Has(fixture, id, "material").Should().BeFalse();
    }

    [Fact]
    public async Task SelfStudy_AStudiedCombination_IsRecorded_AndShowsUnderRecentOnceAnotherIsChosen()
    {
        await using var fixture = await CreateAsync();
        var resource = fixture.ResourceOf(Owner);
        var (id, page) = await fixture.Renderer.RenderAsync<IndexPage>();
        await fixture.Renderer.ClickElementAsync(id, "data-testid", "study-focus-self-collapsed");
        await fixture.Renderer.InvokeAsync(page, "OnResourceSelectionChanged", (object)new[] { resource });
        await fixture.Renderer.InvokeAsync(page, "OnSkillSelectionChanged", (object)new[] { "skill-a" });

        fixture.Renderer.RenderedText(id).Should().Contain(string.Format(Text["Study_ResourceStats"], 0, 2));
        await fixture.Renderer.ClickElementAsync(id, "data-testid", "study-tile-vocab-quiz");

        fixture.Navigation.Visited.Should().ContainSingle()
            .Which.Should().Be($"/vocab-quiz?resourceIds={resource}&skillId=skill-a");
        var row = (await fixture.RowsAsync<SelfStudyRecent>()).Should().ContainSingle().Subject;
        row.UserProfileId.Should().Be(Owner);
        row.Id.Should().Be(SyncIds.SelfStudyRecent(Owner, "Korean", [resource], "skill-a"));

        // Read again, Recent leaves out the choice in use; with another choice it is there.
        var (again, next) = await fixture.Renderer.RenderAsync<IndexPage>();
        Has(fixture, again, "study-recent").Should().BeFalse("the current choice is not repeated under Recent");
        await fixture.Renderer.InvokeAsync(next, "OnSkillSelectionChanged", (object)Array.Empty<string>());
        Has(fixture, again, $"study-recent-row-{StudyBoardKey(row.Id)}").Should().BeTrue();
        Attribute(fixture, again, $"study-recent-row-{StudyBoardKey(row.Id)}", "aria-label").Should()
            .Be($"Fixture resource, Skill A, {Text["Study_UsedToday"]}");
    }

    [Fact]
    public async Task Recent_ShowsTheLearnersRowsFromAnyDevice_AndChoosingOneMakesItTheSelfStudyChoice()
    {
        await using var fixture = await CreateAsync();
        var resource = fixture.ResourceOf(Owner);
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            // Written by another client (an iOS device, through sync): the same table and rule.
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await StudyDayQueries.RecordSelfStudyAsync(db, Owner, [resource], null, DateTime.UtcNow.AddDays(-1));
            await StudyDayQueries.RecordSelfStudyAsync(db, Other, [fixture.ResourceOf(Other)], null, DateTime.UtcNow);
        }
        var key = StudyBoardKey(SyncIds.SelfStudyRecent(Owner, "Korean", [resource], null));
        var (id, page) = await fixture.Renderer.RenderAsync<IndexPage>();

        Has(fixture, id, $"study-recent-row-{key}").Should().BeTrue();
        Has(fixture, id, $"study-recent-row-{StudyBoardKey(SyncIds.SelfStudyRecent(Other, "Korean", [fixture.ResourceOf(Other)], null))}")
            .Should().BeFalse("another learner's Recent is theirs");
        Attribute(fixture, id, $"study-recent-row-{key}", "aria-label").Should().Contain(Text["Study_UsedYesterday"]);

        await fixture.Renderer.ClickElementAsync(id, "data-testid", $"study-recent-row-{key}");

        Members.Get<StudyFocus>(page, "focus").Should().Be(StudyFocus.SelfStudy);
        Members.Get<List<string>>(page, "selectedResourceIds").Should().Equal(resource);
        Members.Get<string?>(page, "selectedSkillId").Should().BeNull();
        Has(fixture, id, $"study-recent-row-{key}").Should().BeFalse("it is the choice in use now");
    }

    [Fact]
    public async Task Video_WithNoVideoInTheFocus_OffersTheLearnersOwnVideos_AndOpensTheOnePicked()
    {
        await using var fixture = await CreateAsync();
        var mine = await SeedVideoAsync(fixture, Owner, "My video");
        await SeedVideoAsync(fixture, Other, "Their video");
        var (id, page) = await fixture.Renderer.RenderAsync<IndexPage>();

        await fixture.Renderer.ClickElementAsync(id, "data-testid", "study-tile-video-watching");

        var offered = Members.Get<(string Route, ImmutableArray<ActivityResourceOption> Offered, ActivityMaterialOffer? Material)?>(page, "resourcePicker");
        offered!.Value.Offered.Should().ContainSingle().Which.ResourceId.Should().Be(mine);
        fixture.Navigation.Visited.Should().BeEmpty();

        await fixture.Renderer.ClickElementAsync(id, "data-testid", $"study-resource-option-{StudyBoardKey(mine)}");

        fixture.Navigation.Visited.Should().Equal($"/video-watching?resourceId={mine}");
    }

    [Fact]
    public async Task VideoPicker_DatesEachVideoOnTheLearnersDay_NotTheServers()
    {
        await using var fixture = await CreateAsync();
        // 3:05 AM UTC on the 15th is the evening of the 14th for a learner in St. Louis.
        var added = new DateTime(2026, 12, 15, 3, 5, 0, DateTimeKind.Utc);
        var learnerDay = new DateOnly(2026, 12, 14);
        var (id, _) = await fixture.Renderer.RenderAsync<ActivityResourcePicker>(ParameterView.FromDictionary(
            new Dictionary<string, object?>
            {
                ["Route"] = "video-watching",
                ["Options"] = ImmutableArray.Create(new ActivityResourceOption("video-1", "Clip", added)),
                ["LocalDay"] = (Func<DateTime, DateOnly>)(utc => utc == added ? learnerDay : default),
            }));

        var culture = fixture.Services.GetRequiredService<BlazorLocalizationService>().Culture;
        fixture.Renderer.RenderedText(id).Should().Contain(
            string.Format(Text["Study_VideoAdded"], learnerDay.ToString("d", culture)));
    }

    [Fact]
    public async Task Video_WithAVideoChosenInSelfStudy_OpensIt()
    {
        await using var fixture = await CreateAsync();
        var video = await SeedVideoAsync(fixture, Owner, "My video");
        var (id, page) = await fixture.Renderer.RenderAsync<IndexPage>();
        await fixture.Renderer.ClickElementAsync(id, "data-testid", "study-focus-self-collapsed");
        await fixture.Renderer.InvokeAsync(page, "OnResourceSelectionChanged", (object)new[] { fixture.ResourceOf(Owner), video });

        await fixture.Renderer.ClickElementAsync(id, "data-testid", "study-tile-video-watching");

        fixture.Navigation.Visited.Should().Equal($"/video-watching?resourceId={video}");
    }

    [Fact]
    public async Task StudyThis_ChoosesTheOfferedResourcesInSelfStudy_KeepsTheSkill_AndLeavesTheAddress()
    {
        await using var fixture = await CreateAsync();
        var mine = fixture.ResourceOf(Owner);
        var (id, page) = await fixture.Renderer.RenderAsync<IndexPage>();
        await fixture.Renderer.InvokeAsync(page, "OnSkillSelectionChanged", (object)new[] { "skill-a" });
        fixture.Navigation.Visited.Clear();

        // As the address /?study=... gives it: a Library row's resource, another learner's, and one gone.
        Members.Set(page, "StudyThisFromUrl", $"{mine},{fixture.ResourceOf(Other)},missing");
        await fixture.Renderer.InvokeAsync(page, "StateHasChanged");

        Members.Get<StudyFocus>(page, "focus").Should().Be(StudyFocus.SelfStudy);
        Members.Get<List<string>>(page, "selectedResourceIds").Should().Equal(mine);
        Members.Get<string?>(page, "selectedSkillId").Should().Be("skill-a");
        Members.Get<string?>(page, "StudyThisFromUrl").Should().BeNull("it is read once");
        fixture.Navigation.Visited.Should().Equal("/");
        fixture.Preferences.Get("StudyFocus:" + Other, "unset").Should().Be("unset");
        fixture.Renderer.RenderedText(id).Should().Contain(string.Format(Text["Study_ResourceStats"], 0, 2));
    }

    [Fact]
    public async Task StudyThis_WithNothingOffered_KeepsTheChoiceAndFocus_AndSaysWhy()
    {
        await using var fixture = await CreateAsync();
        var (id, page) = await fixture.Renderer.RenderAsync<IndexPage>();
        await fixture.Renderer.InvokeAsync(page, "OnResourceSelectionChanged", (object)new[] { fixture.ResourceOf(Owner) });
        var focusBefore = Members.Get<StudyFocus>(page, "focus");

        // Self study offers none of them (as for a resource in another language).
        Members.Set(page, "StudyThisFromUrl", $"{fixture.ResourceOf(Other)},missing");
        await fixture.Renderer.InvokeAsync(page, "StateHasChanged");

        Members.Get<List<string>>(page, "selectedResourceIds").Should().Equal(fixture.ResourceOf(Owner));
        Members.Get<StudyFocus>(page, "focus").Should().Be(focusBefore);
        Members.Get<string?>(page, "StudyThisFromUrl").Should().BeNull("it is read once");
        ChooseOwnSelectionPreferences.Load(fixture.Preferences, Owner).ResourceIds
            .Should().Equal(fixture.ResourceOf(Owner));
        fixture.Renderer.RenderedText(id).Should().Contain(Text["Study_StudyThisNotOffered"]);
    }

    [Fact]
    public async Task History_IsOnTheToolbar_AndOpensTheActivityLog()
    {
        await using var fixture = await CreateAsync();
        var (id, _) = await fixture.Renderer.RenderAsync<IndexPage>();

        Attribute(fixture, id, "study-history", "aria-label").Should().Be(Text["Nav_History"]);
        await fixture.Renderer.ClickElementAsync(id, "data-testid", "study-history");

        fixture.Navigation.Visited.Should().Equal("/activity-log");
    }

    // ---- Daily Review and the steps past the study time ----------------------------------------

    [Fact]
    public async Task DailyReview_IsAStepWithItsOwnTile_AndItsLinesSayHowMany_NeverWhich()
    {
        await using var fixture = await CreateAsync();
        await SeedReviewAsync(fixture, planFinished: false);
        var progress = Progress(fixture);
        progress.Plan = progress.Plan! with { Items = [Step("step-dr", PlanActivityType.DailyReview, 8), .. progress.Plan!.Items] };
        var (id, _) = await fixture.Renderer.RenderAsync<IndexPage>();

        var line = string.Format(Text["DailyReview_TileReturning"], 1);
        Attribute(fixture, id, "study-tile-daily-review", "aria-label").Should().Be(string.Join(", ", Text["Activity_DailyReview"],
            string.Format(Text["Study_StepState"], 1, 3, 0), Text["Study_Next"], line));
        Has(fixture, id, "study-tile-daily-review-line").Should().BeTrue();
        fixture.Renderer.ElementTexts(id, "div", "data-testid", value => value == "study-guided-daily-review")
            .Should().Equal(Text["DailyReview_GuidedReturningOne"]);
        fixture.Renderer.Everything(id).Should().NotContain("물", "the returning word is not named before it is recalled");
        Has(fixture, id, "study-quick-pass").Should().BeFalse("the plan is not done");

        await fixture.Renderer.ClickElementAsync(id, "data-testid", "study-tile-daily-review");

        fixture.Navigation.Visited.Should().Equal("/daily-review?skillId=skill-a&planItemId=step-dr");
    }

    [Fact]
    public async Task DailyReviewAndConjugation_OutsideThePlan_OpenOnTheirOwn()
    {
        await using var fixture = await CreateAsync();
        var (id, _) = await fixture.Renderer.RenderAsync<IndexPage>();

        await fixture.Renderer.ClickElementAsync(id, "data-testid", "study-tile-daily-review");
        await fixture.Renderer.ClickElementAsync(id, "data-testid", "study-focus-self-collapsed");
        await fixture.Renderer.ClickElementAsync(id, "data-testid", "study-tile-conjugation");

        fixture.Navigation.Visited.Should().Equal("/daily-review", "/conjugation");
    }

    [Fact]
    public async Task ThePlanIsDone_AQuickPassIsOffered_UntilNotToday()
    {
        await using var fixture = await CreateAsync();
        await SeedReviewAsync(fixture, planFinished: true);
        var (id, _) = await fixture.Renderer.RenderAsync<IndexPage>();

        fixture.Renderer.RenderedText(id).Should().Contain(Text["DailyReview_QuickTitleOne"])
            .And.Contain(Text["DailyReview_GuidedTomorrowOne"]);
        await fixture.Renderer.ClickElementAsync(id, "data-testid", "study-quick-pass-start");
        fixture.Navigation.Visited.Should().Equal("/daily-review?quick=true");

        await fixture.Renderer.ClickElementAsync(id, "data-testid", "study-quick-pass-not-today");

        Has(fixture, id, "study-quick-pass").Should().BeFalse();
        fixture.Toasts.Should().BeEmpty();
        (await fixture.RowsAsync<ActivitySession>()).Should().ContainSingle().Which.UserId.Should().Be(Owner);
        var (again, _) = await fixture.Renderer.RenderAsync<IndexPage>();
        Has(fixture, again, "study-quick-pass").Should().BeFalse("not again today");
    }

    // ---- A step past the study time, and the longer time offered after practicing it --------------

    [Fact]
    public async Task AStepPastTheStudyTime_IsInNoTotal_AndStudyOffersNothingBeforeItIsPracticed()
    {
        await using var fixture = await CreateAsync();
        AddExtraStep(fixture);
        var (id, _) = await fixture.Renderer.RenderAsync<IndexPage>();
        var dialog = await OfferDialogAsync(fixture);

        fixture.Renderer.RenderedText(id).Should().Contain(string.Format(Text["Study_MinutesToGo"], 8));
        Attribute(fixture, id, "study-tile-writing", "aria-label").Should().Be(
            $"{Text["Activity_Writing"]}, {string.Format(Text["Study_ExtraStepSpoken"], 3)}");
        Attribute(fixture, id, "study-tile-writing-ring", "class").Should().Contain("study-ring-muted");
        Attribute(fixture, id, "study-tile-reading", "aria-label").Should().Contain(string.Format(Text["Study_StepState"], 2, 2, 0));
        fixture.Renderer.Everything(id).Should().NotContain("study-upgrade");
        Has(fixture, dialog, "study-time-offer").Should().BeFalse();

        await fixture.Renderer.ClickElementAsync(id, "data-testid", "study-tile-writing");
        fixture.Navigation.Visited.Should().Equal("/writing?skillId=skill-a&planItemId=step-3");
        await fixture.Renderer.RenderAsync<IndexPage>();

        Has(fixture, dialog, "study-time-offer").Should().BeFalse("it was left without an answer");
        fixture.Preferences.Get(StudyTimeOffer.Key(Owner, "Korean"), "none").Should().Be("none", "an offer not made uses up nothing");
    }

    [Fact]
    public async Task LeftAfterAnAnswer_TheLongerTimeIsOfferedOnStudy_AndAccepted_PlansTheStep_KeepingWhatIsDone()
    {
        await using var fixture = await CreateAsync();
        AddExtraStep(fixture);
        var dialog = await OfferDialogAsync(fixture);
        var visit = await PracticeExtraStepAsync(fixture);
        visit.Offer.Should().BeNull("the learner is still in the activity");

        var (id, _) = await fixture.Renderer.RenderAsync<IndexPage>();

        var text = fixture.Renderer.RenderedText(dialog);
        text.Should().Contain(string.Format(Text["Study_TimeOfferTitle"], Text["Activity_Writing"]))
            .And.Contain(string.Format(Text["Study_TimeOfferBody"], 20, 10, 30)).And.Contain(string.Format(Text["Study_TimeOfferKeep"], 20));
        await fixture.Renderer.ClickElementAsync(dialog, "data-testid", "study-time-offer-accept");
        await UntilAsync(() => fixture.Renderer.RenderedText(id).Contains(string.Format(Text["Study_MinutesToGo"], 18)));

        visit.Offer.Should().BeNull();
        Attribute(fixture, id, "study-tile-vocab-quiz-ring", "data-fraction").Should().Be("1", "what is done stays done");
        var profiles = fixture.Services.GetRequiredService<SentenceStudio.Data.Stores.IUserProfileAppStore>();
        var settings = await profiles.GetLanguageSettingsAsync(Owner);
        (settings!.For("Korean").SessionMinutes, settings.For("Spanish").SessionMinutes).Should().Be((30, 20));
        (await profiles.GetLanguageSettingsAsync(Other))!.For("Korean").SessionMinutes.Should().Be(20);
        fixture.Toasts.Should().BeEmpty();
    }

    [Fact]
    public async Task AcceptedOverTheSummary_TheTimeIsSavedAtOnce_AndThePlanMadeAgainOnStudy()
    {
        await using var fixture = await CreateAsync();
        AddExtraStep(fixture);
        var dialog = await OfferDialogAsync(fixture);
        var visit = await PracticeExtraStepAsync(fixture);

        visit.RoundOver("step-3");
        await UntilAsync(() => Has(fixture, dialog, "study-time-offer"));
        await fixture.Renderer.ClickElementAsync(dialog, "data-testid", "study-time-offer-accept");

        (await fixture.Services.GetRequiredService<SentenceStudio.Data.Stores.IUserProfileAppStore>().GetLanguageSettingsAsync(Owner))!
            .For("Korean").SessionMinutes.Should().Be(30);
        Progress(fixture).RemadeCount.Should().Be(0, "the step on screen is not replaced under the learner");
        var (id, _) = await fixture.Renderer.RenderAsync<IndexPage>();
        Progress(fixture).RemadeCount.Should().Be(1);
        fixture.Renderer.RenderedText(id).Should().Contain(string.Format(Text["Study_MinutesToGo"], 18));
        visit.Offer.Should().BeNull("one visit leads to one offer");
    }

    [Fact]
    public async Task WhenThePlanCannotBeMadeAgain_TheEarlierTimeIsPutBack_AndSaid()
    {
        await using var fixture = await CreateAsync();
        AddExtraStep(fixture);
        Progress(fixture).Remade = null;
        var visit = await PracticeExtraStepAsync(fixture);
        visit.RoundOver("step-3");
        await visit.AcceptAsync();

        await fixture.Renderer.RenderAsync<IndexPage>();

        fixture.Toasts.Should().ContainSingle().Which.Text.Should().Be(Text["Dashboard_UnableToGeneratePlanLater"]);
        (await fixture.Services.GetRequiredService<SentenceStudio.Data.Stores.IUserProfileAppStore>().GetLanguageSettingsAsync(Owner))!
            .For("Korean").SessionMinutes.Should().Be(20);
    }

    [Fact]
    public async Task TheOffer_ComesOnceADay_AndNotForTwoWeeksAfterKeepingTheTime_ForThatLearnerOnly()
    {
        await using var fixture = await CreateAsync();
        AddExtraStep(fixture);
        var key = StudyTimeOffer.Key(Owner, "Korean");
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        async Task<bool> OfferedAsync(StudyTimeOffer kept)
        {
            fixture.Preferences.Set(key, kept.ToString());
            var visit = await PracticeExtraStepAsync(fixture);
            visit.RoundOver("step-3");
            return visit.Offer is not null;
        }

        (await OfferedAsync(new(ShownOn: today))).Should().BeFalse("once a day");
        (await OfferedAsync(new(today.AddDays(-13), today.AddDays(-13)))).Should().BeFalse("kept less than two weeks ago");
        (await OfferedAsync(new(today.AddDays(-14), today.AddDays(-14)))).Should().BeTrue();
        StudyTimeOffer.Read(fixture.Preferences.Get(key, string.Empty)).Should().Be(new StudyTimeOffer(today, today.AddDays(-14)));

        // Escape and the backdrop close it as Keep does.
        var dialog = await OfferDialogAsync(fixture);
        var shown = (SentenceStudio.WebUI.Shared.CoachDialog)fixture.Renderer.FindComponent(dialog, component => component is SentenceStudio.WebUI.Shared.CoachDialog)!;
        await fixture.Renderer.Dispatcher.InvokeAsync(shown.OnCoachModalHidden);

        fixture.Services.GetRequiredService<StudyTimeVisit>().Offer.Should().BeNull();
        StudyTimeOffer.Read(fixture.Preferences.Get(key, string.Empty)).Should().Be(new StudyTimeOffer(today, today));
        fixture.Preferences.Get(StudyTimeOffer.Key(Other, "Korean"), "none").Should().Be("none");
    }

    [Fact]
    public async Task OnlyTheStepThatWasOpened_LeadsToTheOffer_AndOnlyForItsLearner()
    {
        await using var fixture = await CreateAsync();
        AddExtraStep(fixture);
        var visit = fixture.Services.GetRequiredService<StudyTimeVisit>();
        var (id, _) = await fixture.Renderer.RenderAsync<IndexPage>();
        await fixture.Renderer.ClickElementAsync(id, "data-testid", "study-tile-reading");
        visit.Practiced("step-2");
        visit.RoundOver("step-2");
        visit.Offer.Should().BeNull("a step in the plan has its time");

        await fixture.Renderer.ClickElementAsync(id, "data-testid", "study-tile-writing");
        visit.Practiced(null);
        visit.RoundOver("step-3");
        visit.Offer.Should().BeNull("something else was practiced");

        visit.Practiced("step-3");
        fixture.Preferences.ActiveId = Other;
        visit.RoundOver("step-3");
        visit.Offer.Should().BeNull();
    }

    [Fact]
    public async Task AcceptedWhileThePageIsBusy_ThePlanIsMadeAgainWhenItIsNot()
    {
        await using var fixture = await CreateAsync();
        AddExtraStep(fixture);
        var visit = await PracticeExtraStepAsync(fixture);
        var (id, _) = await fixture.Renderer.RenderAsync<IndexPage>();
        visit.Offer.Should().NotBeNull();
        var letGo = new TaskCompletionSource();
        Progress(fixture).Hold = letGo.Task;
        var again = fixture.Renderer.ClickElementAsync(id, "data-testid", "study-regenerate");

        await visit.AcceptAsync();
        await Task.Delay(100);
        Progress(fixture).RemadeCount.Should().Be(0, "the plan is being read");
        letGo.SetResult();
        await again;

        await UntilAsync(() => Progress(fixture).RemadeCount == 1);
        fixture.Renderer.RenderedText(id).Should().Contain(string.Format(Text["Study_MinutesToGo"], 18));
    }

    [Fact]
    public async Task AnOfferOnScreen_IsNotShownToTheNextLearner()
    {
        await using var fixture = await CreateAsync();
        AddExtraStep(fixture);
        var visit = await PracticeExtraStepAsync(fixture);
        visit.RoundOver("step-3");
        visit.Offer.Should().NotBeNull();

        fixture.Preferences.ActiveId = Other;
        var dialog = await OfferDialogAsync(fixture);

        Has(fixture, dialog, "study-time-offer").Should().BeFalse();
        visit.Offer.Should().BeNull();
    }

    private static void AddExtraStep(ActivityPageFixture fixture)
    {
        var progress = Progress(fixture);
        var plan = progress.Plan!;
        var extra = Step("step-3", PlanActivityType.Writing, 10) with { Priority = SentenceStudio.Services.Plans.PlanStepTypes.FirstExtraPriority };
        progress.Plan = plan with { Items = [.. plan.Items, extra] };
        progress.Remade = plan with { Items = [.. plan.Items, extra with { Priority = 3 }] };
    }

    /// <summary>Opens the extra step from Study and answers something in it.</summary>
    private static async Task<StudyTimeVisit> PracticeExtraStepAsync(ActivityPageFixture fixture)
    {
        var (id, _) = await fixture.Renderer.RenderAsync<IndexPage>();
        await fixture.Renderer.ClickElementAsync(id, "data-testid", "study-tile-writing");
        fixture.Navigation.Visited[^1].Should().Contain("planItemId=step-3");
        await fixture.Renderer.RemoveAsync(id);
        var visit = fixture.Services.GetRequiredService<StudyTimeVisit>();
        visit.Practiced("step-3");
        return visit;
    }

    private static async Task<int> OfferDialogAsync(ActivityPageFixture fixture) =>
        (await fixture.Renderer.RenderAsync<SentenceStudio.WebUI.Shared.StudyTimeOfferDialog>()).Id;

    private static async Task UntilAsync(Func<bool> holds)
    {
        for (var i = 0; i < 200 && !holds(); i++)
            await Task.Delay(25);
        holds().Should().BeTrue("the page gets there");
    }

    private static PlanProgress Progress(ActivityPageFixture fixture) =>
        (PlanProgress)(object)fixture.Services.GetRequiredService<IProgressService>();

    /// <summary>The first word (물) comes back today; the second (밥) was missed today.</summary>
    private static async Task SeedReviewAsync(ActivityPageFixture fixture, bool planFinished)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var words = await db.VocabularyWords.Where(word => word.UserProfileId == Owner).ToDictionaryAsync(word => word.TargetLanguageTerm!, word => word.Id);
        var now = DateTime.UtcNow;
        string Day(int days) => DateOnly.FromDateTime(now).AddDays(days).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        db.DailyReviewWords.Add(new DailyReviewWord
        {
            Id = "due", UserProfileId = Owner, VocabularyWordId = words["물"], Language = "Korean", SourceDay = Day(-2), PickedOn = Day(-1),
            NextVisitOn = Day(0), CreatedAt = now.AddDays(-1), UpdatedAt = now.AddDays(-1),
        });
        db.DailyPlanCompletions.Add(new DailyPlanCompletion
        {
            Id = "today", UserProfileId = Owner, Language = "Korean", Date = now.Date, PlanItemId = "step-1",
            ActivityType = nameof(PlanActivityType.VocabularyReview), IsCompleted = planFinished, CreatedAt = now, UpdatedAt = now,
        });
        db.VocabularyProgresses.Add(new VocabularyProgress { Id = "p", UserId = Owner, VocabularyWordId = words["밥"] });
        db.VocabularyLearningContexts.Add(new VocabularyLearningContext { VocabularyProgressId = "p", Activity = "VocabularyQuiz", WasCorrect = false, LearnedAt = now });
        await db.SaveChangesAsync();
    }

    // ---- Fixture ------------------------------------------------------------------------------

    private static string StudyBoardKey(string id) => SentenceStudio.WebUI.Shared.StudyBoardText.Key(id);

    private static async Task<ActivityPageFixture> CreateAsync(bool explained = true)
    {
        var progress = DispatchProxy.Create<IProgressService, PlanProgress>();
        var fixture = await ActivityPageFixture.CreateAsync(services =>
        {
            ActivityPageFixture.WithLearnerScope(services);
            services.AddSingleton(progress);
            services.AddSingleton<IAppState, AppState>();
            services.AddSingleton<ISearchQueryParser, SearchQueryParser>();
        });
        await fixture.SeedResourceAsync(Owner, ("물", "water"), ("밥", "rice"));
        await fixture.SeedResourceAsync(Other, ("집", "house"));
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.SkillProfiles.AddRange(
                new SkillProfile { Id = "skill-a", Title = "Skill A", Description = "Ordering at a cafe and asking for the bill.", Language = "Korean", UserProfileId = Owner },
                new SkillProfile { Id = "skill-b", Title = "Skill B", Language = "Korean", UserProfileId = Other });
            await db.SaveChangesAsync();
        }
        var resource = fixture.ResourceOf(Owner);
        ((PlanProgress)(object)progress).Plan = new TodaysPlan(
            DateTime.UtcNow.Date,
            [
                Step("step-1", PlanActivityType.VocabularyReview, 10, done: true, minutes: 10),
                Step("step-2", PlanActivityType.Reading, 8, resource: resource),
            ],
            18, 1, 2, 50, new StreakInfo(5, 5, DateTime.UtcNow),
            Narrative: new PlanNarrative([], new VocabInsight(7, 4, 3, 0.5f, [], [], null), explained ? "story" : " ", explained ? ["focus"] : []),
            Rationale: explained ? "A rationale for today" : null);
        return fixture;
    }

    private static DailyPlanItem Step(string id, PlanActivityType activity, int estimate, bool done = false,
        int minutes = 0, string? resource = null) =>
        new(id, "Activity_" + activity, string.Empty, activity, estimate, 1, done, null,
            PlanActivityPresentation.Route(activity), null, resource, resource is null ? null : "Fixture resource",
            "skill-a", "Skill A", null, null, minutes);

    private static async Task<string> SeedVideoAsync(ActivityPageFixture fixture, string owner, string title)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var id = Guid.NewGuid().ToString();
        db.LearningResources.Add(new LearningResource
        {
            Id = id, Title = title, MediaType = "Video", Language = "Korean", UserProfileId = owner,
            MediaUrl = "https://www.youtube.com/watch?v=dQw4w9WgXcQ", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();
        return id;
    }

    private static List<string> Tiles(ActivityPageFixture fixture, int id) =>
        [.. StudyBoardRules.Tiles.Select(tile => tile.Route).Where(route => Has(fixture, id, $"study-tile-{route}"))];

    private static bool Has(ActivityPageFixture fixture, int id, string testId) =>
        fixture.Renderer.TryGetAttribute(id, "data-testid", testId, "data-testid", out _);

    private static string? Attribute(ActivityPageFixture fixture, int id, string testId, string attribute)
    {
        fixture.Renderer.TryGetAttribute(id, "data-testid", testId, attribute, out var found)
            .Should().BeTrue($"the page has {testId}");
        return found;
    }

    /// <summary>Today's plan and the word counts, as the progress service hands them to the page.</summary>
    public class PlanProgress : DispatchProxy
    {
        public TodaysPlan? Plan { get; set; }
        public int RemadeCount { get; private set; }

        /// <summary>Keeps a plan being generated until it is let go.</summary>
        public Task Hold { get; set; } = Task.CompletedTask;

        private async Task<TodaysPlan?> GenerateAsync()
        {
            await Hold;
            return Plan;
        }

        private TodaysPlan Remake()
        {
            RemadeCount++;
            return Plan = Remade ?? throw new InvalidOperationException("no plan");
        }
        /// <summary>What making the plan again gives; null fails it.</summary>
        public TodaysPlan? Remade { get; set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => targetMethod!.Name switch
        {
            nameof(IProgressService.GetCachedPlanAsync) => Task.FromResult(Plan),
            nameof(IProgressService.GenerateTodaysPlanAsync) => GenerateAsync(),
            nameof(IProgressService.ClearCachedPlanAsync) => Task.CompletedTask,
            nameof(IProgressService.RemakeTodaysPlanAsync) => Task.FromResult(Remake()),
            nameof(IProgressService.GetVocabSummaryAsync) => Task.FromResult(new VocabProgressSummary(1, 1, 0, 0, 0, 0.5)),
            nameof(IProgressService.InvalidateCachedPlan) => null,
            _ => throw new NotSupportedException(targetMethod.Name),
        };
    }
}

internal static class StudyBoardFixtureExtensions
{
    /// <summary>The first resource seeded for <paramref name="owner"/>.</summary>
    public static string ResourceOf(this ActivityPageFixture fixture, string owner)
    {
        using var scope = fixture.Services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().LearningResources.AsNoTracking()
            .Where(resource => resource.UserProfileId == owner && resource.MediaType != "Video")
            .OrderBy(resource => resource.CreatedAt).Select(resource => resource.Id).First();
    }
}
