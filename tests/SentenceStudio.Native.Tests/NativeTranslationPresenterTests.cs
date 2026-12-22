using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Data;
using SentenceStudio.Services.Progress;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Tests;

/// <summary>
/// Translation source contract (activities.md 1.1-1.4 and 5) on the shared
/// activity foundation, against real SQLite and shared progress services.
/// </summary>
public sealed class NativeTranslationPresenterTests
{
    private const string Route = NativeActivityCatalog.Translation;
    private const string SkillId = "translation-skill";
    private const string SkillDescription =
        "- Use -고 싶다 to express wants\n* Polite -아요/어요 endings\n\nExamples:\n- 가고 싶어요";

    [Fact]
    public void Catalog_RegistersTranslationForItsPlanTypeWithTheSkillOnTheTimer()
    {
        var definition = NativeActivityCatalog.ForRoute(Route);
        Assert.NotNull(definition);
        Assert.Equal(PlanActivityType.Translation, definition.TimerType);
        Assert.True(definition.TimerRecordsSkill);
        Assert.True(NativeActivityCatalog.IsImplemented(PlanActivityType.Translation));
        Assert.False(NativeActivityCatalog.IsVocabularyDriven(PlanActivityType.Translation));
        Assert.Contains(NativeDashboardPresenter.ChooseOwnActivities, tile => tile.Route == Route);
    }

    [Fact]
    public void GrammarBullets_FollowTheSourceParser()
    {
        var bullets = NativeTranslationPresenter.ParseGrammarBullets(SkillDescription);
        Assert.Equal(["Use -고 싶다 to express wants", "Polite -아요/어요 endings"], bullets.ToArray());
        Assert.Empty(NativeTranslationPresenter.ParseGrammarBullets(null));
        Assert.Equal(8, NativeTranslationPresenter.ParseGrammarBullets(
            string.Join('\n', Enumerable.Range(1, 12).Select(i => $"- rule {i}"))).Length);
        Assert.Equal(NativeScoreTone.Success, NativeTranslationFeedback.Tone(80));
        Assert.Equal(NativeScoreTone.Warning, NativeTranslationFeedback.Tone(50));
        Assert.Equal(NativeScoreTone.Danger, NativeTranslationFeedback.Tone(49.9));
    }

    [Fact]
    public async Task PlanCard_IntroSentenceBlocksGradeSummaryContinueAndExit()
    {
        using var fixture = new NativeSliceFixture();
        var ai = new ScratchTranslationAi(NativeSliceFixture.UserA);
        var (card, dashboard) = await PlanCardAsync(fixture, NativeSliceFixture.UserA);
        var launch = await fixture.Provider.GetRequiredService<NativeActivityLaunchService>()
            .FromPlanCardAsync(card.Id);
        Assert.NotNull(launch);
        Assert.Equal(Route, launch.Route);
        // Translation is resource-driven: the plan resource and skill travel with the launch.
        Assert.Equal([fixture.ResourceId(NativeSliceFixture.UserA)], launch.ResourceIds.ToArray());
        Assert.Equal(SkillId, launch.SkillId);
        Assert.False(launch.DueOnly);
        using var translation = Presenter(fixture, ai);

        var state = await translation.OpenAsync(launch);

        Assert.Equal(NativePhase.Ready, state.Phase);
        Assert.True(state.ShowIntro);
        Assert.Equal("Synthetic vocabulary", state.IntroResourceTitle);
        Assert.Equal(["Use -고 싶다 to express wants", "Polite -아요/어요 endings"],
            state.IntroGrammar.ToArray());
        // Focus words come first in the intro vocabulary, capped at 12.
        Assert.Equal($"target-{NativeSliceFixture.UserA}-0", state.IntroVocabulary[0].Target);
        Assert.True(state.IntroVocabulary.Length <= NativeTranslationPresenter.MaxIntroVocabulary);
        var generation = Assert.Single(ai.GeneratePrompts);
        Assert.Contains("REQUIRED FOCUS VOCABULARY", generation);
        Assert.Contains($"target-{NativeSliceFixture.UserA}-0 = native-{NativeSliceFixture.UserA}-0", generation);
        Assert.Contains("Use -고 싶다", generation);
        Assert.Contains("Generate 5 short, natural Korean sentences", generation);
        Assert.Equal(NativeSliceFixture.UserA, ai.LastOwner);

        // Commands other than Start are ignored on the intro.
        Assert.Equal(state, await translation.NextAsync());
        state = await translation.StartAsync();
        Assert.False(state.ShowIntro);
        Assert.Equal(0, state.Index);
        Assert.Equal(5, state.Count);
        Assert.Equal("I want sentence 0.", state.Prompt);
        Assert.Equal("Korean", state.TargetLanguage);
        Assert.False(state.BlocksMode);
        Assert.False(state.CanGoPrevious);
        Assert.False(state.CanGrade);

        state = await translation.ToggleInputModeAsync();
        Assert.True(state.ShowsBlocks);
        Assert.Equal(["0", "sentence", "target"], state.Blocks.Order(StringComparer.Ordinal));
        state = await translation.UseBlockAsync(0);
        state = await translation.UseBlockAsync(1);
        Assert.Equal($"{state.Blocks[0]} {state.Blocks[1]}", state.Input);

        translation.SetInput("가고 싶어요");
        state = await translation.GradeAsync();

        Assert.False(state.IsGrading);
        var feedback = Assert.IsType<NativeTranslationFeedback>(state.Feedback);
        Assert.Equal("가고 싶어요", feedback.SubmittedInput);
        Assert.Equal(85, feedback.Accuracy);
        Assert.Equal(70, feedback.Fluency);
        // The suggestion falls back to GrammarNotes.RecommendedTranslation.
        Assert.Equal("가고 싶어요.", feedback.RecommendedTranslation);
        Assert.True(feedback.HasDetails);
        Assert.Equal(NativeMessageKind.Success, state.Notice?.Kind);
        Assert.Equal(NativeTranslationText.GradedAccuracy, state.Notice?.Key);
        Assert.Equal("85", state.Notice?.Argument);
        Assert.True(state.Notice?.IsToast);
        var grade = Assert.Single(ai.GradePrompts);
        Assert.Contains("Given this sentence: \\\"I want sentence 0.\\\"", grade);
        Assert.Contains("this translation: \\\"target sentence 0\\\"", grade);
        Assert.Contains("I translated it as: \\\"가고 싶어요\\\"", grade);
        state = await translation.ToggleDetailsAsync();
        Assert.True(state.DetailsExpanded);

        using (var scope = fixture.Scope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var activity = Assert.Single(await db.UserActivities.AsNoTracking().ToListAsync());
            Assert.Equal(NativeSliceFixture.UserA, activity.UserProfileId);
            Assert.Equal(nameof(Activity.Translation), activity.Activity);
            Assert.Equal("가고 싶어요", activity.Input);
            Assert.Equal(85, activity.Accuracy);
            Assert.Equal(70, activity.Fluency);
            var contexts = await db.VocabularyLearningContexts.AsNoTracking()
                .Where(context => context.Activity == NativeTranslationPresenter.AttemptActivity)
                .Join(db.VocabularyProgresses, context => context.VocabularyProgressId,
                    progress => progress.Id, (context, progress) => new { context, progress })
                .ToListAsync();
            // Two owned challenge words scored; the AI-only word is never recorded.
            Assert.Equal(2, contexts.Count);
            Assert.All(contexts, row =>
            {
                Assert.Equal(NativeSliceFixture.UserA, row.progress.UserId);
                Assert.Equal("Text", row.context.InputMode);
                Assert.Equal("Application", row.context.ContextType);
            });
            Assert.Single(contexts, row => !row.context.WasCorrect
                && row.progress.VocabularyWordId == fixture.WordId(NativeSliceFixture.UserA, 1));
            Assert.All(await db.VocabularyProgresses.Select(progress => progress.VocabularyWordId)
                .ToListAsync(), id => Assert.StartsWith($"word-{NativeSliceFixture.UserA}-", id));
        }

        // Navigation resets the sentence: Type mode, empty input, no feedback.
        state = await translation.NextAsync();
        Assert.Equal(1, state.Index);
        Assert.Null(state.Feedback);
        Assert.Equal(string.Empty, state.Input);
        Assert.False(state.BlocksMode);
        state = await translation.PreviousAsync();
        Assert.Equal(0, state.Index);
        Assert.Null(state.Feedback);
        for (var i = 0; i < 5; i++)
            state = await translation.NextAsync();

        Assert.Equal(NativePhase.Summary, state.Phase);
        Assert.Equal(1, state.GradedCount);
        Assert.Equal(85, state.AverageAccuracy);
        Assert.Equal(70, state.AverageFluency);

        state = await translation.ContinueAsync();
        Assert.Equal(NativePhase.Ready, state.Phase);
        Assert.Equal(2, ai.GeneratePrompts.Count);
        Assert.Equal(0, state.GradedCount);

        var exit = await translation.ExitAsync();
        Assert.Equal(NativeDestination.TodaysPlan, exit.Destination);
        Assert.True(exit.HasPendingSync);
        // Commands after exit change nothing.
        Assert.Equal(NativeDestination.TodaysPlan, (await translation.NextAsync()).Destination);
        Assert.Equal(NativeDestination.TodaysPlan, (await translation.GradeAsync()).Destination);
        var reloaded = await dashboard.LoadAsync();
        Assert.Contains(reloaded.Cards, item => item.Id == card.Id);
    }

    [Fact]
    public async Task Summary_RepeatReturnsToTheFirstOfTheSameSentencesWithZeroedCounts()
    {
        // Issue 892: the summary offers Repeat beside Get fresh sentences and Done.
        using var fixture = new NativeSliceFixture();
        var ai = new ScratchTranslationAi(NativeSliceFixture.UserA);
        var (card, _) = await PlanCardAsync(fixture, NativeSliceFixture.UserA);
        var launch = await fixture.Provider.GetRequiredService<NativeActivityLaunchService>()
            .FromPlanCardAsync(card.Id);
        Assert.NotNull(launch);
        using var translation = Presenter(fixture, ai);
        await translation.OpenAsync(launch);
        var state = await translation.StartAsync();
        var prompts = new List<string> { state.Prompt };

        // Repeat does nothing before the summary.
        Assert.Equal(state, await translation.RepeatAsync());

        translation.SetInput("가고 싶어요");
        state = await translation.GradeAsync();
        Assert.NotNull(state.Feedback);
        for (var i = 0; i < 5; i++)
        {
            state = await translation.NextAsync();
            if (state.Phase == NativePhase.Ready)
                prompts.Add(state.Prompt);
        }
        Assert.Equal(NativePhase.Summary, state.Phase);
        Assert.Equal(1, state.GradedCount);
        Assert.Equal(5, prompts.Count);

        state = await translation.RepeatAsync();

        Assert.Equal(NativePhase.Ready, state.Phase);
        Assert.False(state.ShowIntro);
        Assert.Equal(0, state.Index);
        Assert.Equal(5, state.Count);
        Assert.Equal(prompts[0], state.Prompt);
        Assert.Equal(string.Empty, state.Input);
        Assert.Null(state.Feedback);
        Assert.False(state.IsGrading);
        Assert.False(state.CanGoPrevious);
        // The same sentences: nothing was generated again.
        Assert.Single(ai.GeneratePrompts);
        var again = new List<string> { state.Prompt };
        for (var i = 0; i < 4; i++)
            again.Add((await translation.NextAsync()).Prompt);
        Assert.Equal(prompts, again);
        state = await translation.NextAsync();
        Assert.Equal(NativePhase.Summary, state.Phase);
        Assert.Equal(0, state.GradedCount);
        Assert.Equal(0, state.AverageAccuracy);
        Assert.Equal(0, state.AverageFluency);

        // Get fresh sentences still loads a new set.
        state = await translation.ContinueAsync();
        Assert.Equal(NativePhase.Ready, state.Phase);
        Assert.Equal(2, ai.GeneratePrompts.Count);
    }

    [Fact]
    public async Task IntroVocabulary_ATermStoredWithWhiteSpace_IsShownWithoutIt()
    {
        // Issue 356: the intro lists the focus words first; one stored with a space before and
        // a line break after is listed by its words alone, and stays as stored.
        using var fixture = new NativeSliceFixture();
        var ai = new ScratchTranslationAi(NativeSliceFixture.UserA);
        var (card, _) = await PlanCardAsync(fixture, NativeSliceFixture.UserA);
        var launch = await fixture.Provider.GetRequiredService<NativeActivityLaunchService>()
            .FromPlanCardAsync(card.Id);
        Assert.NotNull(launch);
        var wordId = launch.FocusVocabularyIds[0];
        using (var scope = fixture.Scope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var word = await db.VocabularyWords.SingleAsync(item => item.Id == wordId);
            Assert.Equal(NativeSliceFixture.UserA, word.UserProfileId);
            // The white space is written past SaveChanges, which trims a term it writes
            // (issue 357): this is a row from before that.
            await NativeSliceFixture.StoreTermsPastTheSaveAsync(db, wordId, " 죽다\n", "  to die\n");
        }
        using var translation = Presenter(fixture, ai);

        var state = await translation.OpenAsync(launch);

        Assert.Equal(NativePhase.Ready, state.Phase);
        Assert.True(state.ShowIntro);
        Assert.Equal(new NativeTranslationIntroWord("죽다", "to die"), state.IntroVocabulary[0]);
        Assert.All(state.IntroVocabulary, word =>
        {
            Assert.Equal(word.Target.Trim(), word.Target);
            Assert.Equal(word.Native.Trim(), word.Native);
        });

        using var after = fixture.Scope();
        var stored = await after.ServiceProvider.GetRequiredService<ApplicationDbContext>()
            .VocabularyWords.AsNoTracking().SingleAsync(item => item.Id == wordId);
        Assert.Equal(" 죽다\n", stored.TargetLanguageTerm);
        Assert.Equal("  to die\n", stored.NativeLanguageTerm);
    }

    [Fact]
    public async Task PlanCard_BlocksAreTheSentenceWords_NotThePlanFocusWords()
    {
        // Issue 233: a plan launch showed the plan's focus words as the blocks, and no word of
        // the sentence that was not also a saved word, so the sentence could not be assembled.
        using var fixture = new NativeSliceFixture();
        var first = $"target-{NativeSliceFixture.UserA}-0";
        var ai = new ScratchTranslationAi(NativeSliceFixture.UserA)
        {
            Sentence = i => $"{first} 시장에 사람이 {i}번 더 많았어요."
        };
        var (card, _) = await PlanCardAsync(fixture, NativeSliceFixture.UserA);
        var launch = await fixture.Provider.GetRequiredService<NativeActivityLaunchService>()
            .FromPlanCardAsync(card.Id);
        Assert.NotNull(launch);
        Assert.True(launch.FocusVocabularyIds.Length > 1);
        using var translation = Presenter(fixture, ai);
        await translation.OpenAsync(launch);
        await translation.StartAsync();

        var state = await translation.ToggleInputModeAsync();

        string[] words = [first, "시장에", "사람이", "0번", "더", "많았어요"];
        Assert.True(state.ShowsBlocks);
        Assert.Equal(words.Order(StringComparer.Ordinal), state.Blocks.Order(StringComparer.Ordinal));
        // Tapping the blocks in the sentence's order writes the sentence.
        foreach (var word in words)
            state = await translation.UseBlockAsync(state.Blocks.IndexOf(word));
        Assert.Equal($"{first} 시장에 사람이 0번 더 많았어요", state.Input);

        // Each sentence has its own blocks.
        translation.SetInput(string.Empty);
        await translation.NextAsync();
        state = await translation.ToggleInputModeAsync();
        Assert.Contains("1번", state.Blocks);
        Assert.DoesNotContain("0번", state.Blocks);
    }

    [Theory]
    [InlineData("Unknown", "Korean")]
    [InlineData("", "Korean")]
    [InlineData(null, "Korean")]
    [InlineData("Japanese", "Japanese")]
    public async Task TargetLanguage_IsTheResourcesOrTheProfilesWhenTheResourceHasNone(
        string? resourceLanguage, string expected)
    {
        // Found with issue 233: the field read "Translate to Unknown..." and the sentence
        // prompt asked for "Unknown" sentences.
        using var fixture = new NativeSliceFixture();
        var ai = new ScratchTranslationAi(NativeSliceFixture.UserA);
        await SeedSkillAsync(fixture, NativeSliceFixture.UserA, wordCount: 3);
        using (var scope = fixture.Scope())
        {
            var resourceId = fixture.ResourceId(NativeSliceFixture.UserA);
            await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().LearningResources
                .Where(resource => resource.Id == resourceId)
                .ExecuteUpdateAsync(resource => resource.SetProperty(r => r.Language, resourceLanguage));
        }
        await SignInAsync(fixture, NativeSliceFixture.EmailA);
        using var translation = Presenter(fixture, ai);

        await translation.OpenAsync(Launch(fixture, NativeSliceFixture.UserA));
        var state = await translation.StartAsync();

        Assert.Equal(expected, state.TargetLanguage);
        Assert.Contains($"Generate 5 short, natural {expected} sentences", Assert.Single(ai.GeneratePrompts));
    }

    [Fact]
    public async Task ChooseOwn_WithoutSkillOrFocusShowsNoSentencesWithoutCallingAi()
    {
        using var fixture = new NativeSliceFixture();
        var ai = new ScratchTranslationAi(NativeSliceFixture.UserA);
        await fixture.SeedAsync(NativeSliceFixture.UserA, wordCount: 3);
        await SignInAsync(fixture, NativeSliceFixture.EmailA);
        using var translation = Presenter(fixture, ai);

        var state = await translation.OpenAsync(Launch(fixture, NativeSliceFixture.UserA, skillId: null));

        Assert.Equal(NativePhase.Empty, state.Phase);
        Assert.Equal(NativeTranslationText.NoSentences, state.ErrorKey);
        Assert.Equal(NativeTranslationText.NoSentencesReturned, state.Notice?.Key);
        Assert.Empty(ai.GeneratePrompts);
        Assert.Equal(NativeDestination.TodaysPlan, (await translation.ExitAsync()).Destination);

        using var scope = fixture.Scope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var adHoc = Assert.Single(await db.DailyPlanCompletions.AsNoTracking()
            .Where(row => row.PlanItemId.StartsWith("adhoc-")).ToListAsync());
        Assert.Equal(NativeSliceFixture.UserA, adHoc.UserProfileId);
        Assert.Equal(nameof(PlanActivityType.Translation), adHoc.ActivityType);
    }

    [Fact]
    public async Task GenerationFailureAndEmptyReplyAreDistinctStates()
    {
        using var fixture = new NativeSliceFixture();
        await SeedSkillAsync(fixture, NativeSliceFixture.UserA, wordCount: 3);
        await SignInAsync(fixture, NativeSliceFixture.EmailA);

        var failing = new ScratchTranslationAi(NativeSliceFixture.UserA) { GenerateFails = true };
        using (var translation = Presenter(fixture, failing))
        {
            var state = await translation.OpenAsync(Launch(fixture, NativeSliceFixture.UserA));
            Assert.Equal(NativePhase.Error, state.Phase);
            Assert.Equal(NativeTranslationText.LoadFailed, state.ErrorKey);
            await translation.ExitAsync();
        }

        var empty = new ScratchTranslationAi(NativeSliceFixture.UserA) { SentenceTotal = 0 };
        using (var translation = Presenter(fixture, empty))
        {
            var state = await translation.OpenAsync(Launch(fixture, NativeSliceFixture.UserA));
            Assert.Equal(NativePhase.Empty, state.Phase);
            Assert.Single(empty.GeneratePrompts);
            await translation.ExitAsync();
        }
    }

    [Fact]
    public async Task GradeFailureOrNoVerdictIsReportedAndRecordsNothing()
    {
        using var fixture = new NativeSliceFixture();
        await SeedSkillAsync(fixture, NativeSliceFixture.UserA, wordCount: 3);
        await SignInAsync(fixture, NativeSliceFixture.EmailA);
        var ai = new ScratchTranslationAi(NativeSliceFixture.UserA) { GradeFails = true };
        using var translation = Presenter(fixture, ai);
        await translation.OpenAsync(Launch(fixture, NativeSliceFixture.UserA));
        await translation.StartAsync();

        // Blank input is not graded (source GradeMe guard).
        translation.SetInput("   ");
        Assert.Empty((await translation.GradeAsync()).Notice?.Key ?? string.Empty);
        Assert.Empty(ai.GradePrompts);

        translation.SetInput("오늘 가요");
        var failed = await translation.GradeAsync();
        Assert.False(failed.IsGrading);
        Assert.Null(failed.Feedback);
        Assert.Equal(NativeMessageKind.Error, failed.Notice?.Kind);
        Assert.Equal(NativeTranslationText.GradeFailed, failed.Notice?.Key);
        Assert.Null(failed.Notice?.Argument);
        Assert.True(failed.Notice?.IsBanner);
        Assert.Equal("오늘 가요", failed.Input);

        ai.GradeFails = false;
        ai.GradeReturnsNull = true;
        var none = await translation.GradeAsync();
        Assert.Equal(NativeTranslationText.GradeFailed, none.Notice?.Key);
        // The error banner stays until the learner's next action, then clears.
        Assert.Same(none.Notice, translation.State.Notice);
        Assert.Null((await translation.ToggleInputModeAsync()).Notice);

        using var scope = fixture.Scope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.False(await db.UserActivities.AnyAsync());
        Assert.Equal(0, await fixture.AttemptCountAsync(NativeSliceFixture.UserA));
    }

    [Fact]
    public async Task AbsentForeignOrChangedOwner_FailsClosedWithoutRows()
    {
        using var fixture = new NativeSliceFixture();
        await SeedSkillAsync(fixture, NativeSliceFixture.UserA, wordCount: 3);
        await SeedSkillAsync(fixture, NativeSliceFixture.UserB, wordCount: 3);
        await SignInAsync(fixture, NativeSliceFixture.EmailA);
        var ai = new ScratchTranslationAi(NativeSliceFixture.UserA);

        using (var foreign = Presenter(fixture, ai))
        {
            var state = await foreign.OpenAsync(Launch(fixture, NativeSliceFixture.UserB));
            Assert.Equal(NativePhase.Blocked, state.Phase);
            Assert.Empty(ai.GeneratePrompts);
        }

        // The owner changes while the grade is in flight: nothing is recorded.
        ai.GradeGate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var translation = Presenter(fixture, ai);
        await translation.OpenAsync(Launch(fixture, NativeSliceFixture.UserA));
        await translation.StartAsync();
        translation.SetInput("가요");
        var pending = translation.GradeAsync();
        Assert.True(translation.State.IsGrading);
        Assert.False(translation.State.CanGrade);
        Assert.Equal(0, (await translation.NextAsync()).Index);
        fixture.LoseOwner();
        ai.GradeGate.SetResult(true);
        var blocked = await pending;

        Assert.Equal(NativePhase.Blocked, blocked.Phase);
        Assert.Equal(NativePhase.Blocked, translation.State.Phase);
        using var scope = fixture.Scope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.False(await db.UserActivities.AnyAsync());
        Assert.Equal(0, await fixture.AttemptCountAsync(NativeSliceFixture.UserA));
        Assert.False(await db.DailyPlanCompletions.AnyAsync(row =>
            row.UserProfileId == NativeSliceFixture.UserB));
    }

    [Fact]
    public async Task ExitDuringGrading_CancelsTheGradeAndRecordsNothing()
    {
        using var fixture = new NativeSliceFixture();
        await SeedSkillAsync(fixture, NativeSliceFixture.UserA, wordCount: 3);
        await SignInAsync(fixture, NativeSliceFixture.EmailA);
        var ai = new ScratchTranslationAi(NativeSliceFixture.UserA)
        {
            GradeGate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously)
        };
        using var translation = Presenter(fixture, ai);
        await translation.OpenAsync(Launch(fixture, NativeSliceFixture.UserA));
        await translation.StartAsync();
        translation.SetInput("가요");
        var pending = translation.GradeAsync();

        var exit = await translation.ExitAsync();
        await pending;

        Assert.Equal(NativeDestination.TodaysPlan, exit.Destination);
        Assert.Equal(NativeDestination.TodaysPlan, translation.State.Destination);
        using var scope = fixture.Scope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.False(await db.UserActivities.AnyAsync());
        Assert.Equal(0, await fixture.AttemptCountAsync(NativeSliceFixture.UserA));
    }

    [Fact]
    public async Task ExitDuringAHungSentenceLoad_ReturnsAtOnceAndSavesTheTimerRow()
    {
        using var fixture = new NativeSliceFixture();
        await SeedSkillAsync(fixture, NativeSliceFixture.UserA, wordCount: 3);
        await SignInAsync(fixture, NativeSliceFixture.EmailA);
        var hang = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var ai = new ScratchTranslationAi(NativeSliceFixture.UserA) { GenerateHang = hang };
        using var translation = Presenter(fixture, ai);

        var open = translation.OpenAsync(Launch(fixture, NativeSliceFixture.UserA));
        for (var i = 0; i < 500 && ai.GeneratePrompts.Count == 0; i++)
            await Task.Delay(10);
        Assert.Single(ai.GeneratePrompts);
        Assert.Equal(NativePhase.Loading, translation.State.Phase);

        var exit = await translation.ExitAsync().WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(NativeDestination.TodaysPlan, exit.Destination);
        Assert.Null(exit.ErrorKey);
        // The abandoned load never reopens the activity.
        hang.SetResult(true);
        await open;
        Assert.Equal(NativeDestination.TodaysPlan, translation.State.Destination);

        using var scope = fixture.Scope();
        var row = await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
            .DailyPlanCompletions.AsNoTracking()
            .SingleAsync(item => item.UserProfileId == NativeSliceFixture.UserA);
        Assert.StartsWith("adhoc-", row.PlanItemId);
        Assert.Equal(nameof(PlanActivityType.Translation), row.ActivityType);
    }

    [Fact]
    public async Task Back_ReturnsItsDestinationToTheLoadAndGrade_EvenWhenTheyResumeFirst()
    {
        using var fixture = new NativeSliceFixture();
        await SeedSkillAsync(fixture, NativeSliceFixture.UserA, wordCount: 3);
        await SignInAsync(fixture, NativeSliceFixture.EmailA);
        var hang = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var ai = new ScratchTranslationAi(NativeSliceFixture.UserA) { GenerateHang = hang };
        using (var loading = Presenter(fixture, ai))
        {
            var published = new List<NativeTranslationState>();
            loading.StateChanged += published.Add;
            var open = loading.OpenAsync(Launch(fixture, NativeSliceFixture.UserA));
            for (var i = 0; i < 500 && ai.GeneratePrompts.Count == 0; i++)
                await Task.Delay(10);
            ExitRace.HoldExitUntil(loading.ExitFence, () =>
            {
                hang.SetResult(true);
                return open;
            });
            Assert.Equal(NativeDestination.TodaysPlan,
                (await loading.ExitAsync().WaitAsync(TimeSpan.FromSeconds(10))).Destination);
            Assert.Equal(NativeDestination.TodaysPlan,
                (await open.WaitAsync(TimeSpan.FromSeconds(10))).Destination);
            Assert.Equal(NativeDestination.TodaysPlan, published[^1].Destination);
        }

        ai.GenerateHang = null;
        ai.GradeGate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var translation = Presenter(fixture, ai);
        await translation.OpenAsync(Launch(fixture, NativeSliceFixture.UserA));
        await translation.StartAsync();
        translation.SetInput("가요");
        var pending = translation.GradeAsync();
        Assert.True(translation.State.IsGrading);
        ExitRace.HoldExitUntil(translation.ExitFence, () => pending);
        Assert.Equal(NativeDestination.TodaysPlan,
            (await translation.ExitAsync().WaitAsync(TimeSpan.FromSeconds(10))).Destination);
        var late = await pending.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(NativeDestination.TodaysPlan, late.Destination);
        Assert.False(late.IsGrading);
        using var scope = fixture.Scope();
        Assert.False(await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
            .UserActivities.AnyAsync());
    }

    [Fact]
    public async Task Grade_CreditsTheSavedWordsWhoseStoredTermsCarryWhiteSpace()
    {
        // Issue 483: a word saved before issue 357 can hold a line break after its term or a
        // space before it. The generator and the grader name the clean term. The sentence must
        // still link to the saved word, or its use is graded and never recorded.
        using var fixture = new NativeSliceFixture();
        await SeedSkillAsync(fixture, NativeSliceFixture.UserA, wordCount: 3);
        var wordIds = new[] { fixture.WordId(NativeSliceFixture.UserA, 0), fixture.WordId(NativeSliceFixture.UserA, 1) };
        var storedTerms = new[] { $"target-{NativeSliceFixture.UserA}-0\n", $" target-{NativeSliceFixture.UserA}-1" };
        using (var scope = fixture.Scope())
        {
            // Written past the save hook, which trims since issue 357.
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            for (var i = 0; i < wordIds.Length; i++)
                await db.Database.ExecuteSqlInterpolatedAsync(
                    $"UPDATE VocabularyWord SET TargetLanguageTerm = {storedTerms[i]} WHERE Id = {wordIds[i]}");
        }
        await SignInAsync(fixture, NativeSliceFixture.EmailA);
        var ai = new ScratchTranslationAi(NativeSliceFixture.UserA);
        using var translation = Presenter(fixture, ai);
        await translation.OpenAsync(Launch(fixture, NativeSliceFixture.UserA));
        await translation.StartAsync();

        translation.SetInput("가고 싶어요");
        var state = await translation.GradeAsync();

        Assert.IsType<NativeTranslationFeedback>(state.Feedback);
        using (var scope = fixture.Scope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var attempts = await db.VocabularyLearningContexts.AsNoTracking()
                .Where(context => context.Activity == NativeTranslationPresenter.AttemptActivity)
                .Join(db.VocabularyProgresses, context => context.VocabularyProgressId,
                    progress => progress.Id, (context, progress) => new { context, progress })
                .ToListAsync();
            for (var i = 0; i < wordIds.Length; i++)
            {
                // Exactly one attempt, on the original word, whose stored term is as it was.
                var attempt = Assert.Single(attempts, row => row.progress.VocabularyWordId == wordIds[i]);
                Assert.Equal(NativeSliceFixture.UserA, attempt.progress.UserId);
                Assert.Equal(1, attempt.progress.TotalAttempts);
                Assert.Equal(storedTerms[i], await db.VocabularyWords.AsNoTracking()
                    .Where(word => word.Id == wordIds[i]).Select(word => word.TargetLanguageTerm).SingleAsync());
            }
            Assert.Equal(2, attempts.Count);
        }
    }

    [Fact]
    public async Task SaveToWords_AddsOneExampleSentenceToEachOwnedWordAndNeverTwice()
    {
        using var fixture = new NativeSliceFixture();
        await SeedSkillAsync(fixture, NativeSliceFixture.UserA, wordCount: 3);
        await SignInAsync(fixture, NativeSliceFixture.EmailA);
        var ai = new ScratchTranslationAi(NativeSliceFixture.UserA);
        using var translation = Presenter(fixture, ai);
        await translation.OpenAsync(Launch(fixture, NativeSliceFixture.UserA));
        await translation.StartAsync();

        // Nothing to save before a grade.
        Assert.Equal(NativeTranslationSave.Available, (await translation.SaveToWordsAsync()).Save);
        translation.SetInput("가고 싶어요");
        var state = await translation.GradeAsync();
        // Two of the sentence's three words are the learner's; the AI-only word is not.
        Assert.True(state.CanSaveToWords);
        Assert.Equal(2, state.SaveableWordCount);

        state = await translation.SaveToWordsAsync();
        Assert.True(state.IsSavedToWords, $"{state.Save} {state.Notice?.Key}");
        Assert.False(state.CanSaveToWords);
        // A second tap, and a second grade of the same sentence, add nothing.
        await translation.SaveToWordsAsync();
        translation.SetInput("가고 싶어요");
        await translation.GradeAsync();
        state = await translation.SaveToWordsAsync();
        Assert.True(state.IsSavedToWords);

        using var scope = fixture.Scope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var saved = await db.ExampleSentences.AsNoTracking().ToListAsync();
        Assert.Equal(2, saved.Count);
        Assert.Equal(
            new[] { fixture.WordId(NativeSliceFixture.UserA, 0), fixture.WordId(NativeSliceFixture.UserA, 1) }.Order(),
            saved.Select(sentence => sentence.VocabularyWordId).Order());
        Assert.All(saved, sentence =>
        {
            // Accuracy 85 is under the bar for keeping the learner's answer: the suggestion is saved.
            Assert.Equal("가고 싶어요.", sentence.TargetSentence);
            Assert.Equal("I want sentence 0.", sentence.NativeSentence);
            Assert.Equal(NativeSliceFixture.UserA, sentence.UserProfileId);
            Assert.Equal(ExampleSentenceStatus.Curated, sentence.Status);
        });
    }

    [Fact]
    public async Task SaveToWords_FailedSaveReturnsToAvailableWithItsNoticeAndTheRetrySaves()
    {
        using var fixture = new NativeSliceFixture();
        await SeedSkillAsync(fixture, NativeSliceFixture.UserA, wordCount: 3);
        await SignInAsync(fixture, NativeSliceFixture.EmailA);
        var ai = new ScratchTranslationAi(NativeSliceFixture.UserA);
        var scopes = new FlakyExampleSentenceScopes(fixture.Provider.GetRequiredService<IServiceScopeFactory>());
        using var translation = ActivatorUtilities.CreateInstance<NativeTranslationPresenter>(
            fixture.Provider, ai, scopes);
        await translation.OpenAsync(Launch(fixture, NativeSliceFixture.UserA));
        await translation.StartAsync();
        translation.SetInput("가고 싶어요");
        var graded = await translation.GradeAsync();
        Assert.True(graded.CanSaveToWords);

        var failed = await translation.SaveToWordsAsync();

        // The device store refused the write: the button is back, the notice says why, nothing saved.
        Assert.Equal(NativeTranslationSave.Available, failed.Save);
        Assert.True(failed.CanSaveToWords);
        Assert.False(failed.IsSavedToWords);
        Assert.Equal(NativeTranslationText.SaveToWordsFailed, failed.Notice?.Key);
        Assert.True(scopes.Attempts > 0);
        await AssertSavedSentencesAsync(fixture, 0);

        scopes.Fails = false;
        var retried = await translation.SaveToWordsAsync();

        Assert.True(retried.IsSavedToWords, $"{retried.Save} {retried.Notice?.Key}");
        Assert.False(retried.CanSaveToWords);
        Assert.Null(retried.Notice);
        await AssertSavedSentencesAsync(fixture, 2);
    }

    [Fact]
    public async Task SaveToWords_RetryAfterAPartialSaveAddsOnlyTheMissingSentence()
    {
        using var fixture = new NativeSliceFixture();
        await SeedSkillAsync(fixture, NativeSliceFixture.UserA, wordCount: 3);
        await SignInAsync(fixture, NativeSliceFixture.EmailA);
        var scopes = new FlakyExampleSentenceScopes(fixture.Provider.GetRequiredService<IServiceScopeFactory>())
        {
            SucceedFirst = 1
        };
        using var translation = ActivatorUtilities.CreateInstance<NativeTranslationPresenter>(
            fixture.Provider, new ScratchTranslationAi(NativeSliceFixture.UserA), scopes);
        await translation.OpenAsync(Launch(fixture, NativeSliceFixture.UserA));
        await translation.StartAsync();
        translation.SetInput("가고 싶어요");
        await translation.GradeAsync();

        var failed = await translation.SaveToWordsAsync();

        // The first word was written before the second failed; the button offers the save again.
        Assert.Equal(NativeTranslationSave.Available, failed.Save);
        Assert.Equal(NativeTranslationText.SaveToWordsFailed, failed.Notice?.Key);
        await AssertSavedSentencesAsync(fixture, 1);

        scopes.Fails = false;
        var retried = await translation.SaveToWordsAsync();

        Assert.True(retried.IsSavedToWords, $"{retried.Save} {retried.Notice?.Key}");
        await AssertSavedSentencesAsync(fixture, 2);
    }

    private static async Task AssertSavedSentencesAsync(NativeSliceFixture fixture, int expected)
    {
        using var scope = fixture.Scope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(expected, await db.ExampleSentences.AsNoTracking().CountAsync());
    }

    [Theory]
    [InlineData("가고 싶어요", 90, "가고 싶어요.", "target", "가고 싶어요", ExampleSentenceSource.UserAuthored)]
    [InlineData("가고 싶어요", 89.9, "가고 싶어요.", "target", "가고 싶어요.", ExampleSentenceSource.AiGenerated)]
    [InlineData("  ", 95, "가고 싶어요.", "target", "가고 싶어요.", ExampleSentenceSource.AiGenerated)]
    [InlineData("가고 싶어요", 50, " ", "target", "target", ExampleSentenceSource.AiGenerated)]
    public void SaveToWords_ChoosesTheLearnersAnswerOnlyWhenGradedAccurate(
        string answer, double accuracy, string suggested, string exercise, string expected,
        ExampleSentenceSource expectedSource)
    {
        var (sentence, source) = SentenceStudio.Services.TranslationExampleSentences.Choose(
            answer, accuracy, suggested, exercise);
        Assert.Equal(expected, sentence);
        Assert.Equal(expectedSource, source);
    }

    private static NativeTranslationPresenter Presenter(NativeSliceFixture fixture, INativeTranslationAi ai) =>
        ActivatorUtilities.CreateInstance<NativeTranslationPresenter>(fixture.Provider, ai);

    private static NativeActivityLaunch Launch(NativeSliceFixture fixture, string owner,
        string? skillId = SkillId) =>
        new(Route, owner, new DateOnly(2026, 9, 28), null,
            [fixture.ResourceId(owner)], skillId, [], false, fixture.ResourceId(owner),
            PlanActivityType.Translation);

    private static async Task SeedSkillAsync(NativeSliceFixture fixture, string owner, int wordCount)
    {
        await fixture.SeedAsync(owner, wordCount);
        using var scope = fixture.Scope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        db.SkillProfiles.Add(new SkillProfile
        {
            Id = owner == NativeSliceFixture.UserA ? SkillId : $"{SkillId}-{owner}",
            UserProfileId = owner,
            Title = "Wants",
            Description = SkillDescription,
            Language = "Korean"
        });
        await db.SaveChangesAsync();
    }

    private static async Task SignInAsync(NativeSliceFixture fixture, string email) =>
        Assert.Equal(NativePhase.Ready,
            (await fixture.Auth.SignInAsync(email, "fixture-password")).Phase);

    private static async Task<(NativePlanCard Card, NativeDashboardPresenter Dashboard)>
        PlanCardAsync(NativeSliceFixture fixture, string owner)
    {
        await SeedSkillAsync(fixture, owner, wordCount: 10);
        fixture.SetPlanActivities(owner,
            (nameof(PlanActivityType.VocabularyReview), null, null, 6, 1),
            (nameof(PlanActivityType.Translation), fixture.ResourceId(owner), SkillId, 10, 2));
        await SignInAsync(fixture, NativeSliceFixture.EmailA);
        var dashboard = fixture.Dashboard;
        var plan = await dashboard.GenerateAsync();
        Assert.Equal(NativePhase.Ready, plan.Phase);
        return (plan.Cards.Single(card => card.Activity == PlanActivityType.Translation), dashboard);
    }
}

/// <summary>Scopes whose example-sentence store refuses to create a sentence while <see cref="Fails"/> is set.</summary>
internal sealed class FlakyExampleSentenceScopes(IServiceScopeFactory inner) : IServiceScopeFactory
{
    public bool Fails { get; set; } = true;
    /// <summary>Creates before this many have been tried succeed; the rest fail while <see cref="Fails"/> is set.</summary>
    public int SucceedFirst { get; set; }
    public int Attempts { get; private set; }

    public IServiceScope CreateScope() => new Scope(this, inner.CreateScope());

    private sealed class Scope(FlakyExampleSentenceScopes owner, IServiceScope real) : IServiceScope, IServiceProvider
    {
        public IServiceProvider ServiceProvider => this;

        public object? GetService(Type serviceType) => serviceType == typeof(SentenceStudio.Data.Stores.IExampleSentenceStore)
            ? new Store(owner, real.ServiceProvider.GetRequiredService<SentenceStudio.Data.Stores.IExampleSentenceStore>())
            : real.ServiceProvider.GetService(serviceType);

        public void Dispose() => real.Dispose();
    }

    private sealed class Store(FlakyExampleSentenceScopes owner, SentenceStudio.Data.Stores.IExampleSentenceStore real)
        : SentenceStudio.Data.Stores.IExampleSentenceStore
    {
        public Task<List<ExampleSentence>> GetByVocabularyWordIdAsync(string vocabularyWordId) =>
            real.GetByVocabularyWordIdAsync(vocabularyWordId);

        public Task<ExampleSentence> CreateAsync(ExampleSentence sentence)
        {
            return owner.Attempts++ >= owner.SucceedFirst && owner.Fails
                ? throw new IOException("Synthetic device store failure.")
                : real.CreateAsync(sentence);
        }

        public Task<ExampleSentence> UpdateAsync(ExampleSentence sentence) => real.UpdateAsync(sentence);
        public Task<ExampleSentence> SetCoreAsync(string id, bool isCore) => real.SetCoreAsync(id, isCore);
        public Task DeleteAsync(string id) => real.DeleteAsync(id);

        public Task<IReadOnlyList<VocabQuizSentenceHint>> GetQuizHintsForWordsAsync(string userId,
            IEnumerable<string>? vocabularyWordIds, string? targetCefrLevel, int maxHintsPerWord = 3,
            CancellationToken ct = default) =>
            real.GetQuizHintsForWordsAsync(userId, vocabularyWordIds, targetCefrLevel, maxHintsPerWord, ct);

        public Task<VocabQuizSentenceHint?> SaveGeneratedQuizHintAsync(string userId, ExampleSentence suggestion,
            CancellationToken ct = default) => real.SaveGeneratedQuizHintAsync(userId, suggestion, ct);
    }
}

/// <summary>Deterministic Translation AI: sentences use the owner's first words plus one AI-only term.</summary>
internal sealed class ScratchTranslationAi(string owner) : INativeTranslationAi
{
    public List<string> GeneratePrompts { get; } = [];
    public List<string> GradePrompts { get; } = [];
    public string? LastOwner { get; private set; }
    public int SentenceTotal { get; set; } = 5;
    public bool GenerateFails { get; set; }
    public bool GradeFails { get; set; }
    public bool GradeReturnsNull { get; set; }
    public TaskCompletionSource<bool>? GradeGate { get; set; }
    /// <summary>A hung gateway: generation waits for it and ignores cancellation.</summary>
    public TaskCompletionSource<bool>? GenerateHang { get; set; }

    /// <summary>The target sentence of each generated challenge.</summary>
    public Func<int, string> Sentence { get; set; } = i => $"target sentence {i}";

    private string Term(int index) => $"target-{owner}-{index}";

    public async Task<TranslationResponse?> GenerateAsync(
        string userId, string renderedPrompt, CancellationToken cancellationToken)
    {
        LastOwner = userId;
        GeneratePrompts.Add(renderedPrompt);
        if (GenerateHang is { } hang)
            await hang.Task;
        if (GenerateFails)
            throw new HttpRequestException("Synthetic generation offline.");
        return new TranslationResponse
        {
            Sentences = Enumerable.Range(0, SentenceTotal).Select(i => new TranslationDto
            {
                SentenceText = Sentence(i),
                RecommendedTranslation = $"I want sentence {i}.",
                TranslationVocabulary = [Term(0), Term(1), "싶다"]
            }).ToList()
        };
    }

    public async Task<GradeResponse?> GradeAsync(
        string userId, string renderedPrompt, CancellationToken cancellationToken)
    {
        LastOwner = userId;
        GradePrompts.Add(renderedPrompt);
        if (GradeGate is not null)
            await GradeGate.Task.WaitAsync(cancellationToken);
        if (GradeFails)
            throw new HttpRequestException("Synthetic grader offline.");
        if (GradeReturnsNull)
            return null;
        return new GradeResponse
        {
            Accuracy = 85,
            Fluency = 70,
            AccuracyExplanation = "Close.",
            FluencyExplanation = "Natural.",
            GrammarNotes = new GrammarNotes
            {
                RecommendedTranslation = "가고 싶어요.",
                Explanation = "Use -고 싶다."
            },
            VocabularyAnalysis =
            [
                new() { UsedForm = Term(0), DictionaryForm = Term(0), UsageCorrect = true },
                new() { UsedForm = Term(1), DictionaryForm = Term(1), UsageCorrect = false },
                new() { UsedForm = "싶어요", DictionaryForm = "싶다", UsageCorrect = true },
            ]
        };
    }
}
