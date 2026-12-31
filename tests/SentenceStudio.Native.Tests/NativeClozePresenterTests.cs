using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Data;
using SentenceStudio.Services.Progress;
using SentenceStudio.Shared.Models;
using SentenceStudio.Shared.Services;

namespace SentenceStudio.Native.Tests;

/// <summary>
/// Cloze source contract (activities.md 1.1-1.4 and 4) on the shared
/// activity foundation, against real SQLite and shared services with an
/// isolated AI gateway.
/// </summary>
public sealed class NativeClozePresenterTests
{
    private const string Cloze = NativeActivityCatalog.Cloze;

    [Fact]
    public void Catalog_RegistersClozeForThePlanTypeAndTheChooseOwnTile()
    {
        Assert.True(NativeActivityCatalog.IsImplemented(Cloze));
        Assert.True(NativeActivityCatalog.IsImplemented(PlanActivityType.Cloze));
        Assert.Equal(PlanActivityType.Cloze, NativeActivityCatalog.ForRoute(Cloze)!.TimerType);
        Assert.True(NativeActivityCatalog.IsVocabularyDriven(PlanActivityType.Cloze));
        Assert.Contains(NativeDashboardPresenter.ChooseOwnActivities, tile => tile.Route == Cloze);
    }

    [Fact]
    public async Task PlanCard_TypedAndChoiceAnswersRecordOwnedSideEffectsAndReachTheSummary()
    {
        using var fixture = new NativeSliceFixture(resourceAiEnabled: true);
        var owner = NativeSliceFixture.UserA;
        fixture.ResourceAi.ClozeResponder = prompt => Reply(owner, prompt.Contains(
            $"target-{owner}-0", StringComparison.Ordinal) ? 8 : 0);
        var (cards, dashboard) = await SignInWithPlanAsync(fixture, owner);
        var card = cards.Single(item => item.Activity == PlanActivityType.Cloze);
        var launch = await fixture.Provider.GetRequiredService<NativeActivityLaunchService>()
            .FromPlanCardAsync(card.Id);
        Assert.NotNull(launch);
        Assert.Equal(Cloze, launch.Route);
        Assert.Empty(launch.ResourceIds);
        Assert.True(launch.DueOnly);
        using var cloze = Presenter(fixture);
        var startedUtc = DateTime.UtcNow.AddSeconds(-5);

        var state = await cloze.OpenAsync(launch);

        Assert.Equal(NativePhase.Ready, state.Phase);
        Assert.Equal(8, state.Total);
        Assert.Equal(0, state.Index);
        Assert.Equal(NativeClozeInputMode.Text, state.InputMode);
        Assert.Contains(NativeClozeChallenge.BlankMarker, state.DisplaySentence);
        Assert.DoesNotContain(Answer(owner, 0), state.DisplaySentence);
        Assert.Equal("I like word 0.", state.Translation);
        // Required-first focus words reach the source prompt.
        Assert.Contains("REQUIRED focus vocabulary", fixture.ResourceAi.LastPrompt);
        Assert.Equal(owner, fixture.ResourceAi.LastOwner);

        // Nothing goes on, and nothing is given away, before an answer.
        Assert.Equal(0, (await cloze.NextAsync()).Index);
        Assert.Null(state.Answered);

        // A wrong typed answer is typed again before going on; only the first one counts.
        cloze.SetTypedAnswer("nope");
        state = await cloze.SubmitAsync();
        Assert.Equal((false, "nope", true), (state.Answered!.IsRight, state.Answered.Answer, state.MustRetype));
        Assert.Equal(Answer(owner, 0), state.Answered.Sentence.Word);
        Assert.Contains(Answer(owner, 0), state.DisplaySentence);
        Assert.Equal(string.Empty, state.TypedAnswer);
        Assert.Equal(0, (await cloze.NextAsync()).Index);
        Assert.Equal(NativeClozeInputMode.Text, (await cloze.ToggleModeAsync()).InputMode);
        cloze.SetTypedAnswer("nope again");
        state = await cloze.SubmitAsync();
        Assert.Equal((true, true), (state.MustRetype, state.IsWrongAgain));
        cloze.SetTypedAnswer(Answer(owner, 0));
        state = await cloze.SubmitAsync();
        Assert.Equal(1, state.Index);
        Assert.False(state.IsGraded);
        Assert.Equal(string.Empty, state.TypedAnswer);
        Assert.False(Assert.Single(state.Results).IsRight);

        // A particle-less typed answer is accepted, and goes on by itself.
        cloze.SetTypedAnswer($"  target-{owner}-1 ");
        state = await cloze.SubmitAsync();
        Assert.Equal(2, state.Index);
        Assert.Equal([VocabQuizMark.Wrong, VocabQuizMark.Right, VocabQuizMark.Current], state.Marks.Take(3));

        // Choices mode: five target-language options including the answer.
        state = await cloze.ToggleModeAsync();
        Assert.Equal(NativeClozeInputMode.MultipleChoice, state.InputMode);
        Assert.Equal(5, state.Options.Length);
        Assert.Contains(Answer(owner, 2), state.Options);
        var wrongChoice = state.Options.First(option => option != Answer(owner, 2));
        state = await cloze.ChooseAsync(wrongChoice);
        // A wrong choice waits for Next, and another choice is ignored.
        Assert.Equal((2, false, wrongChoice, false), (state.Index, state.Answered!.IsRight, state.Answered.Answer, state.MustRetype));
        Assert.Null(state.FeedbackStartedAt);
        state = await cloze.ChooseAsync(Answer(owner, 2));
        Assert.Equal(3, state.Results.Length);
        state = await cloze.NextAsync();
        Assert.Equal(3, state.Index);
        for (var i = 3; i < 8; i++)
            state = await cloze.ChooseAsync(Answer(owner, i));
        Assert.Equal(NativePhase.Summary, state.Phase);
        Assert.Equal((8, 6), (state.Results.Length, state.Results.Count(result => result.IsRight)));

        using (var scope = fixture.Scope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var activity = await db.UserActivities.AsNoTracking()
                .Where(row => row.Activity == nameof(Activity.Clozure)).ToListAsync();
            Assert.Equal(8, activity.Count);
            Assert.All(activity, row => Assert.Equal(owner, row.UserProfileId));
            // UTC instants (ComputeStreak), not the device-local wall clock.
            Assert.All(activity, row => Assert.InRange(row.CreatedAt, startedUtc, DateTime.UtcNow.AddSeconds(5)));
            Assert.Equal(6, activity.Count(row => row.Accuracy == 100));
            var contexts = await db.VocabularyLearningContexts.AsNoTracking()
                .Where(row => row.Activity == NativeClozePresenter.AttemptActivity)
                .Join(db.VocabularyProgresses, context => context.VocabularyProgressId,
                    progress => progress.Id, (context, progress) => new { context, progress })
                .ToListAsync();
            Assert.Equal(8, contexts.Count);
            Assert.All(contexts, row =>
            {
                Assert.Equal(owner, row.progress.UserId);
                Assert.Equal("Sentence", row.context.ContextType);
            });
            Assert.Equal(2, contexts.Count(row => row.context.InputMode == NativeClozeInputMode.Text));
            Assert.Equal(6, contexts.Count(row =>
                row.context.InputMode == NativeClozeInputMode.MultipleChoice));
            Assert.Equal(6, contexts.Count(row => row.context.WasCorrect));
            // The word that was missed and typed again has one attempt, a wrong one.
            Assert.False(Assert.Single(contexts, row => row.progress.VocabularyWordId == fixture.WordId(owner, 0)).context.WasCorrect);
            Assert.Contains(contexts, row => row.context.WasCorrect
                && row.progress.VocabularyWordId == fixture.WordId(owner, 1));
        }

        var exit = await cloze.ExitAsync();
        Assert.Equal(NativeDestination.TodaysPlan, exit.Destination);
        Assert.True(exit.HasPendingSync);
        var reloaded = await dashboard.LoadAsync();
        Assert.Contains(reloaded.Cards, item => item.Id == card.Id);
        Assert.Equal(0, await fixture.AttemptCountAsync(NativeSliceFixture.UserB));
    }

    [Fact]
    public async Task ContinuePractice_ResetsCountersAndLoadsEightNewSentences()
    {
        using var fixture = new NativeSliceFixture(resourceAiEnabled: true);
        var owner = NativeSliceFixture.UserA;
        var calls = 0;
        fixture.ResourceAi.ClozeResponder = _ => { calls++; return Reply(owner, 8); };
        await fixture.SeedAsync(owner, wordCount: 10);
        await SignInAsync(fixture, NativeSliceFixture.EmailA);
        using var cloze = Presenter(fixture);
        var state = await cloze.OpenAsync(ChooseOwnLaunch(fixture, owner));
        for (var i = 0; state.Phase == NativePhase.Ready; i++)
        {
            cloze.SetTypedAnswer(Answer(owner, i));
            state = await cloze.SubmitAsync();
        }
        Assert.Equal(NativePhase.Summary, state.Phase);
        Assert.Equal(8, state.Results.Length);

        state = await cloze.ContinuePracticeAsync();

        Assert.Equal(NativePhase.Ready, state.Phase);
        Assert.Equal(0, state.Index);
        Assert.Equal(8, state.Total);
        Assert.Empty(state.Results);
        Assert.Equal(2, calls);
        // The Choose My Own resource path sends no required focus block.
        Assert.DoesNotContain("REQUIRED focus vocabulary", fixture.ResourceAi.LastPrompt);
    }

    [Fact]
    public async Task AiFailureOrNoUsableReply_IsAnHonestErrorAndRecordsNothing()
    {
        foreach (var setup in new Action<ScratchResourceAiGateway>[]
        {
            ai => ai.ClozeFailure = new HttpRequestException("gateway down"),
            ai => ai.ClozeResponder = _ => null,
            ai => ai.ClozeResponder = _ => new ClozureResponse(),
        })
        {
            using var fixture = new NativeSliceFixture(resourceAiEnabled: true);
            setup(fixture.ResourceAi);
            await fixture.SeedAsync(NativeSliceFixture.UserA, wordCount: 4);
            await SignInAsync(fixture, NativeSliceFixture.EmailA);
            using var cloze = Presenter(fixture);

            var state = await cloze.OpenAsync(ChooseOwnLaunch(fixture, NativeSliceFixture.UserA));

            Assert.Equal(NativePhase.Error, state.Phase);
            Assert.Equal(NativeClozeText.GenerationFailed, state.ErrorKey);
            Assert.Equal(0, await fixture.AttemptCountAsync(NativeSliceFixture.UserA));
            Assert.Equal(NativeDestination.TodaysPlan, (await cloze.ExitAsync()).Destination);
        }
    }

    [Fact]
    public async Task NoVocabulary_ShowsTheEmptyStateWithoutCallingTheAi()
    {
        using var fixture = new NativeSliceFixture(resourceAiEnabled: true);
        var called = false;
        fixture.ResourceAi.ClozeResponder = _ => { called = true; return Reply(NativeSliceFixture.UserA, 8); };
        await fixture.SeedAsync(NativeSliceFixture.UserA, wordCount: 0);
        await SignInAsync(fixture, NativeSliceFixture.EmailA);
        using var cloze = Presenter(fixture);

        var state = await cloze.OpenAsync(ChooseOwnLaunch(fixture, NativeSliceFixture.UserA));

        Assert.Equal(NativePhase.Empty, state.Phase);
        Assert.Equal(NativeClozeText.NoSentences, state.ErrorKey);
        Assert.False(called);
    }

    [Fact]
    public async Task SelfHealing_RepairsTheBlankAndGuessesAndDropsAnUnblankableSentence()
    {
        using var fixture = new NativeSliceFixture(resourceAiEnabled: true);
        var owner = NativeSliceFixture.UserA;
        var word = $"target-{owner}-0";
        fixture.ResourceAi.ClozeResponder = _ => new ClozureResponse
        {
            Sentences =
            [
                // As-used carries a particle the sentence does not have; guesses miss the answer.
                new ClozureDto
                {
                    SentenceText = $"나는 {word} 좋아해요.", RecommendedTranslation = "I like it.",
                    VocabularyWord = word, VocabularyWordAsUsed = $"{word}을",
                    VocabularyWordGuesses = ["가방을", "책을", "물을", "빵을", "차를"]
                },
                // Neither form appears: the answer would be visible, so it is dropped.
                new ClozureDto
                {
                    SentenceText = "아무것도 없어요.", RecommendedTranslation = "Nothing.",
                    VocabularyWord = word, VocabularyWordAsUsed = "없는말",
                    VocabularyWordGuesses = ["없는말", "a", "b", "c", "d"]
                },
            ]
        };
        await fixture.SeedAsync(owner, wordCount: 2);
        await SignInAsync(fixture, NativeSliceFixture.EmailA);
        using var cloze = Presenter(fixture);

        var state = await cloze.OpenAsync(ChooseOwnLaunch(fixture, owner));

        Assert.Equal(NativePhase.Ready, state.Phase);
        Assert.Equal(1, state.Total);
        Assert.Equal($"나는 {NativeClozeChallenge.BlankMarker} 좋아해요.", state.DisplaySentence);
        Assert.Equal(5, state.Options.Length);
        Assert.Contains(word, state.Options);
        state = await cloze.ToggleModeAsync();
        state = await cloze.ChooseAsync(word);
        // Correct on the only sentence: the auto-advance opens the summary.
        Assert.Equal(NativePhase.Summary, state.Phase);
        Assert.True(Assert.Single(state.Results).IsRight);
        Assert.Equal(1, await fixture.AttemptCountAsync(owner));
    }

    [Theory]
    [InlineData("나는 사과를 좋아해요.", "사과를", "사과", "나는 ______ 좋아해요.")]
    [InlineData("나는 사과 좋아해요.", "사과를", "사과", "나는 ______ 좋아해요.")]
    [InlineData("나는 빵을 좋아해요.", "사과를", "사과", null)]
    // A whitespace answer must never blank every space in the sentence.
    [InlineData("나는 사과를 좋아해요.", " ", "사과", null)]
    [InlineData("나는 사과를 좋아해요.", "   ", "", null)]
    // An empty answer gives no blank even when the dictionary form is present.
    [InlineData("나는 사과를 좋아해요.", "", "사과", null)]
    public void BlankedSentence_UsesTheSharedClozeBlankRule(
        string sentence, string answer, string dictionaryForm, string? expected)
    {
        var challenge = new NativeClozeChallenge(sentence, "I like apples.", dictionaryForm,
            answer, [], null);

        Assert.Equal(expected, challenge.BlankedSentence);
        Assert.Equal(SentenceStudio.Shared.Services.ClozureAnswerHelper.TryBlankSentence(
            sentence, answer, dictionaryForm), challenge.BlankedSentence);
        Assert.Equal(SentenceStudio.Shared.Services.ClozureAnswerHelper.BlankMarker,
            NativeClozeChallenge.BlankMarker);
    }

    [Fact]
    public async Task TypedAnswer_IsInTheStateTheFieldIsDrawnFrom_WithoutAPublishOnEachKey()
    {
        // Issue 769: the iOS page draws the field from State.TypedAnswer, so a redraw after
        // typing (the focus change) must not hand the field the empty answer it opened with.
        using var fixture = new NativeSliceFixture(resourceAiEnabled: true);
        var owner = NativeSliceFixture.UserA;
        fixture.ResourceAi.ClozeResponder = _ => Reply(owner, 8);
        await fixture.SeedAsync(owner, wordCount: 10);
        await SignInAsync(fixture, NativeSliceFixture.EmailA);
        using var cloze = fixture.Provider.GetRequiredService<NativeClozePresenter>();
        await cloze.OpenAsync(ChooseOwnLaunch(fixture, owner));
        var published = 0;
        cloze.StateChanged += _ => published++;

        cloze.SetTypedAnswer("먹");
        Assert.Equal("먹", cloze.State.TypedAnswer);
        cloze.SetTypedAnswer("먹어");

        Assert.Equal("먹어", cloze.State.TypedAnswer);
        Assert.Equal(NativePhase.Ready, cloze.State.Phase);
        // No publish per key: a redraw on each key would replace a Hangul composition.
        Assert.Equal(0, published);
        // Switching mode keeps the typed text.
        Assert.Equal("먹어", (await cloze.ToggleModeAsync()).TypedAnswer);
    }

    [Fact]
    public async Task ManualNavigationDuringTheAdvanceDelaySupersedesTheAutoAdvance()
    {
        using var fixture = new NativeSliceFixture(resourceAiEnabled: true);
        var owner = NativeSliceFixture.UserA;
        fixture.ResourceAi.ClozeResponder = _ => Reply(owner, 8);
        await fixture.SeedAsync(owner, wordCount: 10);
        await SignInAsync(fixture, NativeSliceFixture.EmailA);
        using var cloze = fixture.Provider.GetRequiredService<NativeClozePresenter>();
        // The delay is the quiz's, by the learner's own setting.
        fixture.QuizPreferences.AutoAdvanceDuration = 3000;
        Assert.Equal(TimeSpan.FromMilliseconds(3000), cloze.AdvanceDelay);
        cloze.AdvanceDelay = TimeSpan.FromMilliseconds(300);
        await cloze.OpenAsync(ChooseOwnLaunch(fixture, owner));

        cloze.SetTypedAnswer(Answer(owner, 0));
        var pending = cloze.SubmitAsync();
        await WaitForAsync(() => cloze.State.IsGraded);
        Assert.True(cloze.State.Answered!.IsRight);
        Assert.NotNull(cloze.State.FeedbackStartedAt);
        // Correct reveals the full sentence while waiting.
        Assert.Contains(Answer(owner, 0), cloze.State.DisplaySentence);
        Assert.Equal(1, (await cloze.NextAsync()).Index);
        await pending;

        Assert.Equal(1, cloze.State.Index);
    }

    [Fact]
    public async Task TheSentenceIsHeardOnlyOnceItIsAnswered_AndThenItStaysUntilNext()
    {
        using var fixture = new NativeSliceFixture(resourceAiEnabled: true);
        var owner = NativeSliceFixture.UserA;
        fixture.ResourceAi.ClozeResponder = _ => Reply(owner, 8);
        await fixture.SeedAsync(owner, wordCount: 10);
        await SignInAsync(fixture, NativeSliceFixture.EmailA);
        var speech = new ScratchShadowingSpeech();
        using var player = new ScratchShadowingPlayer();
        using var cloze = ActivatorUtilities.CreateInstance<NativeClozePresenter>(fixture.Provider, speech, player);
        cloze.AdvanceDelay = TimeSpan.FromMilliseconds(300);
        await cloze.OpenAsync(ChooseOwnLaunch(fixture, owner));

        Assert.Equal(NativeClozeSound.None, (await cloze.HearAsync()).Sound);
        Assert.Empty(speech.Requests);

        cloze.SetTypedAnswer(Answer(owner, 0));
        var pending = cloze.SubmitAsync();
        await WaitForAsync(() => cloze.State.IsGraded);
        var heard = await cloze.HearAsync();
        Assert.Equal(NativeClozeSound.Playing, heard.Sound);
        Assert.Null(heard.FeedbackStartedAt);
        await pending;
        Assert.Equal(0, cloze.State.Index);

        var next = await cloze.NextAsync();
        Assert.Equal((1, NativeClozeSound.None), (next.Index, next.Sound));

        // Typing a missed word again does not cut off what is being heard.
        cloze.SetTypedAnswer("nope");
        await cloze.SubmitAsync();
        await cloze.HearAsync();
        cloze.SetTypedAnswer(Answer(owner, 1));
        var retyped = await cloze.SubmitAsync();
        Assert.Equal((1, NativeClozeSound.Playing, false), (retyped.Index, retyped.Sound, retyped.MustRetype));
        Assert.Null(retyped.FeedbackStartedAt);
    }

    [Fact]
    public async Task LeavingDuringTheAdvanceDelay_StaysLeft_AndCheckPressedTwiceIsOneAnswer()
    {
        using var fixture = new NativeSliceFixture(resourceAiEnabled: true);
        var owner = NativeSliceFixture.UserA;
        fixture.ResourceAi.ClozeResponder = _ => Reply(owner, 8);
        await fixture.SeedAsync(owner, wordCount: 10);
        await SignInAsync(fixture, NativeSliceFixture.EmailA);
        using var cloze = fixture.Provider.GetRequiredService<NativeClozePresenter>();
        cloze.AdvanceDelay = TimeSpan.FromMilliseconds(300);
        await cloze.OpenAsync(ChooseOwnLaunch(fixture, owner));

        cloze.SetTypedAnswer(Answer(owner, 0));
        var first = cloze.SubmitAsync();
        var second = cloze.SubmitAsync();
        await WaitForAsync(() => cloze.State.IsGraded);
        var left = await cloze.ExitAsync();
        await Task.WhenAll(first, second);

        Assert.NotEqual(NativeDestination.Activity, left.Destination);
        Assert.Equal(0, cloze.State.Index);
        Assert.Equal(1, await fixture.AttemptCountAsync(owner));
    }

    [Fact]
    public async Task ExitDuringAHungSentenceLoad_ReturnsAtOnceAndSavesTheTimerRow()
    {
        using var fixture = new NativeSliceFixture(resourceAiEnabled: true);
        var owner = NativeSliceFixture.UserA;
        var hang = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.ResourceAi.ClozeHang = hang;
        fixture.ResourceAi.ClozeResponder = _ => Reply(owner, 8);
        await fixture.SeedAsync(owner, wordCount: 10);
        await SignInAsync(fixture, NativeSliceFixture.EmailA);
        using var cloze = Presenter(fixture);

        var open = cloze.OpenAsync(ChooseOwnLaunch(fixture, owner));
        await WaitForAsync(() => fixture.ResourceAi.LastPrompt is not null);
        Assert.Equal(NativePhase.Loading, cloze.State.Phase);

        var exit = await cloze.ExitAsync().WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(NativeDestination.TodaysPlan, exit.Destination);
        Assert.Null(exit.ErrorKey);
        // The abandoned load never reopens the round.
        hang.SetResult(true);
        await open;
        Assert.Equal(NativeDestination.TodaysPlan, cloze.State.Destination);
        Assert.Equal(0, cloze.State.Total);

        using var scope = fixture.Scope();
        var row = await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
            .DailyPlanCompletions.AsNoTracking().SingleAsync(item => item.UserProfileId == owner);
        Assert.StartsWith("adhoc-", row.PlanItemId);
        Assert.Equal(nameof(PlanActivityType.Cloze), row.ActivityType);
    }

    [Fact]
    public async Task Back_ReturnsItsDestinationToTheCancelledLoad_EvenWhenItResumesFirst()
    {
        using var fixture = new NativeSliceFixture(resourceAiEnabled: true);
        var owner = NativeSliceFixture.UserA;
        // The gateway waits on this gate with the load's token, so Back's cancel ends it.
        fixture.ResourceAi.ClozeGate = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.ResourceAi.ClozeResponder = _ => Reply(owner, 8);
        await fixture.SeedAsync(owner, wordCount: 10);
        await SignInAsync(fixture, NativeSliceFixture.EmailA);
        using var cloze = Presenter(fixture);
        var published = new List<NativeClozeState>();
        cloze.StateChanged += published.Add;

        var open = cloze.OpenAsync(ChooseOwnLaunch(fixture, owner));
        await WaitForAsync(() => fixture.ResourceAi.LastPrompt is not null);
        ExitRace.HoldExitUntil(cloze.ExitFence, () => open);
        var exit = await cloze.ExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
        var late = await open.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(NativeDestination.TodaysPlan, exit.Destination);
        Assert.Equal(NativeDestination.TodaysPlan, late.Destination);
        Assert.Equal(NativeDestination.TodaysPlan, published[^1].Destination);
    }

    [Fact]
    // docs/known-words-plan.md: trust but verify is retired. An old Familiar word is marked Known,
    // so Cloze does not test it: no probe, no notice, and its row and mark are untouched.
    public async Task OldFamiliarWord_IsKnown_SoItIsNotTestedOrProbed()
    {
        using var fixture = new NativeSliceFixture(resourceAiEnabled: true);
        var owner = NativeSliceFixture.UserA;
        fixture.ResourceAi.ClozeResponder = _ => Reply(owner, 2);
        await fixture.SeedAsync(owner, wordCount: 2);
        using (var scope = fixture.Scope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.VocabularyProgresses.Add(new VocabularyProgress
            {
                Id = "familiar-progress", UserId = owner,
                VocabularyWordId = fixture.WordId(owner, 0),
                IsUserDeclared = true, VerificationState = VerificationStatus.Pending,
                UserDeclaredAt = DateTime.UtcNow.AddDays(-30), TotalAttempts = 1,
                NextReviewDate = DateTime.UtcNow.AddDays(-1)
            });
            await db.SaveChangesAsync();
        }
        await SignInAsync(fixture, NativeSliceFixture.EmailA);
        using var cloze = Presenter(fixture);
        cloze.AdvanceDelay = TimeSpan.FromMilliseconds(200);
        await cloze.OpenAsync(ChooseOwnLaunch(fixture, owner));

        cloze.SetTypedAnswer(Answer(owner, 0));
        await cloze.SubmitAsync();

        using var check = fixture.Scope();
        var row = await check.ServiceProvider.GetRequiredService<ApplicationDbContext>()
            .VocabularyProgresses.AsNoTracking().SingleAsync(item => item.Id == "familiar-progress");
        Assert.Equal(VerificationStatus.Pending, row.VerificationState);
        Assert.True(row.IsUserDeclared);
        Assert.Equal(1, row.TotalAttempts);
    }

    [Fact]
    public async Task AbsentOrChangedOwner_FailsClosedWithoutRows()
    {
        using var fixture = new NativeSliceFixture(resourceAiEnabled: true);
        fixture.ResourceAi.ClozeResponder = _ => Reply(NativeSliceFixture.UserA, 8);
        await fixture.SeedAsync(NativeSliceFixture.UserA, wordCount: 10);
        await fixture.SeedAsync(NativeSliceFixture.UserB, wordCount: 3);
        await SignInAsync(fixture, NativeSliceFixture.EmailA);

        using (var foreign = Presenter(fixture))
        {
            var refused = await foreign.OpenAsync(ChooseOwnLaunch(fixture, NativeSliceFixture.UserB));
            Assert.Equal(NativePhase.Blocked, refused.Phase);
            Assert.Equal(NativeClozeText.Unavailable, refused.ErrorKey);
        }

        using var cloze = Presenter(fixture);
        Assert.Equal(NativePhase.Ready,
            (await cloze.OpenAsync(ChooseOwnLaunch(fixture, NativeSliceFixture.UserA))).Phase);
        fixture.LoseOwner();
        cloze.SetTypedAnswer(Answer(NativeSliceFixture.UserA, 0));
        var blocked = await cloze.SubmitAsync();

        Assert.Equal(NativePhase.Blocked, blocked.Phase);
        Assert.Equal(0, await fixture.AttemptCountAsync(NativeSliceFixture.UserA));
        using var scope = fixture.Scope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.False(await db.UserActivities.AnyAsync());
        Assert.False(await db.DailyPlanCompletions.AnyAsync(row =>
            row.UserProfileId == NativeSliceFixture.UserB));
        Assert.Equal(NativeDestination.TodaysPlan, (await cloze.ExitAsync()).Destination);
    }

    [Theory]
    [InlineData("Asia/Seoul")]
    [InlineData("Pacific/Honolulu")]
    [InlineData("UTC")]
    public async Task DueFallback_ComparesTheUtcReviewInstant_RegardlessOfTheDeviceTimeZone(string zoneId)
    {
        // NextReviewDate is stored as a UTC instant. Three hours either side of "now"
        // falls inside both the +09:00 and -10:00 offsets, so a device-local comparison
        // would make the future word due in Seoul and the past word not due in Honolulu.
        using var fixture = new NativeSliceFixture(resourceAiEnabled: true);
        var owner = NativeSliceFixture.UserA;
        var now = new DateTime(2026, 9, 28, 10, 0, 0, DateTimeKind.Utc);
        fixture.ResourceAi.ClozeResponder = _ => Reply(owner, 2);
        await fixture.SeedAsync(owner, wordCount: 3);
        using (var scope = fixture.Scope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.VocabularyProgresses.AddRange(
                new VocabularyProgress
                {
                    Id = "past-due", UserId = owner, VocabularyWordId = fixture.WordId(owner, 0),
                    TotalAttempts = 2, NextReviewDate = now.AddHours(-3)
                },
                new VocabularyProgress
                {
                    Id = "not-yet-due", UserId = owner, VocabularyWordId = fixture.WordId(owner, 1),
                    TotalAttempts = 2, NextReviewDate = now.AddHours(3)
                });
            await db.SaveChangesAsync();
        }
        await SignInAsync(fixture, NativeSliceFixture.EmailA);
        var source = ActivatorUtilities.CreateInstance<NativeClozeSentenceSource>(
            fixture.Provider, (TimeProvider)new ZonedClock(now, TimeZoneInfo.FindSystemTimeZoneById(zoneId)));

        await source.GetSentencesAsync(
            new NativeActivityLaunch(Cloze, owner, new DateOnly(2026, 9, 28), null,
                [], null, [], true, null),
            8, CancellationToken.None);

        var prompt = fixture.ResourceAi.LastPrompt;
        Assert.Contains($"target-{owner}-0", prompt);
        Assert.DoesNotContain($"target-{owner}-1", prompt);
        // Never attempted: always due.
        Assert.Contains($"target-{owner}-2", prompt);
    }

    private sealed class ZonedClock(DateTime utcNow, TimeZoneInfo zone) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(utcNow, TimeSpan.Zero);
        public override TimeZoneInfo LocalTimeZone => zone;
    }

    private static string Answer(string owner, int index) => $"target-{owner}-{index}을";

    private static ClozureResponse Reply(string owner, int count) => new()
    {
        Sentences = Enumerable.Range(0, count).Select(index => new ClozureDto
        {
            SentenceText = $"나는 {Answer(owner, index)} 좋아해요.",
            RecommendedTranslation = $"I like word {index}.",
            VocabularyWord = $"target-{owner}-{index}",
            VocabularyWordAsUsed = Answer(owner, index),
            VocabularyWordGuesses = [Answer(owner, index), "가방을", "책을", "물을", "빵을"]
        }).ToList()
    };

    private static async Task WaitForAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "Timed out waiting for the presenter.");
            await Task.Delay(10);
        }
    }

    private static NativeClozePresenter Presenter(NativeSliceFixture fixture)
    {
        var presenter = fixture.Provider.GetRequiredService<NativeClozePresenter>();
        presenter.AdvanceDelay = TimeSpan.Zero;
        return presenter;
    }

    private static NativeActivityLaunch ChooseOwnLaunch(NativeSliceFixture fixture, string owner) =>
        new(Cloze, owner, new DateOnly(2026, 9, 28), null,
            [fixture.ResourceId(owner)], null, [], false, fixture.ResourceId(owner));

    private static async Task SignInAsync(NativeSliceFixture fixture, string email) =>
        Assert.Equal(NativePhase.Ready,
            (await fixture.Auth.SignInAsync(email, "fixture-password")).Phase);

    private static async Task<(IReadOnlyList<NativePlanCard> Cards, NativeDashboardPresenter Dashboard)>
        SignInWithPlanAsync(NativeSliceFixture fixture, string owner)
    {
        await fixture.SeedAsync(owner, wordCount: 10);
        fixture.SetPlanActivities(owner,
            (nameof(PlanActivityType.VocabularyReview), null, null, 6, 1),
            (nameof(PlanActivityType.Cloze), fixture.ResourceId(owner), null, 10, 2));
        await SignInAsync(fixture, NativeSliceFixture.EmailA);
        var dashboard = fixture.Dashboard;
        var plan = await dashboard.GenerateAsync();
        Assert.Equal(NativePhase.Ready, plan.Phase);
        return (plan.Cards, dashboard);
    }
}
