using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Data;
using SentenceStudio.Services.Progress;
using SentenceStudio.Shared.Models;
using SentenceStudio.Shared.Services;

namespace SentenceStudio.Native.Tests;

/// <summary>
/// Writing source contract (activities.md 1.1-1.4 and 6) on the shared
/// activity foundation, against real SQLite and shared services, with a fake
/// owner-bound AI port.
/// </summary>
public sealed class NativeWritingPresenterTests
{
    private const string Writing = NativeActivityCatalog.Writing;

    [Fact]
    public void Catalog_RegistersWritingForTheWritingPlanType()
    {
        Assert.True(NativeActivityCatalog.IsImplemented(Writing));
        Assert.True(NativeActivityCatalog.IsImplemented(PlanActivityType.Writing));
        var definition = NativeActivityCatalog.ForRoute(Writing)!;
        Assert.Equal(PlanActivityType.Writing, definition.TimerType);
        // Source Writing passes its skill to ActivityTimer.StartSession.
        Assert.True(definition.TimerRecordsSkill);
        Assert.False(NativeActivityCatalog.IsVocabularyDriven(PlanActivityType.Writing));
        Assert.Contains(NativeDashboardPresenter.ChooseOwnActivities, tile => tile.Route == Writing);
    }

    [Fact]
    public async Task PlanCard_LaunchKeepsTheResourceAndGradesOwnedSentences()
    {
        using var fixture = new NativeSliceFixture();
        await SeedWordsAsync(fixture, NativeSliceFixture.UserA, 6);
        fixture.SetPlanActivities(NativeSliceFixture.UserA,
            (nameof(PlanActivityType.VocabularyReview), null, null, 6, 1),
            (nameof(PlanActivityType.Writing), fixture.ResourceId(NativeSliceFixture.UserA), null, 10, 2));
        await SignInAsync(fixture, NativeSliceFixture.EmailA);
        var dashboard = fixture.Dashboard;
        var plan = await dashboard.GenerateAsync();
        var card = plan.Cards.Single(item => item.Activity == PlanActivityType.Writing);
        var launch = await fixture.Provider.GetRequiredService<NativeActivityLaunchService>()
            .FromPlanCardAsync(card.Id);
        Assert.NotNull(launch);
        Assert.Equal(Writing, launch.Route);
        Assert.Equal([fixture.ResourceId(NativeSliceFixture.UserA)], launch.ResourceIds.ToArray());
        Assert.False(launch.DueOnly);

        var ai = new FakeWritingAi();
        using var writing = Presenter(fixture, ai);
        var state = await writing.OpenAsync(launch);

        Assert.Equal(NativePhase.Ready, state.Phase);
        Assert.Equal(NativeWritingPresenter.BlockCount, state.Blocks.Length);
        Assert.Empty(state.Sentences);
        Assert.False(state.CanGrade);
        Assert.False(state.CanEndSession);

        // Tapping blocks appends target words separated by a space.
        state = await writing.UseBlockAsync(0);
        state = await writing.UseBlockAsync(1);
        Assert.Equal($"{state.Blocks[0].Text} {state.Blocks[1].Text}", state.Draft);
        Assert.True(state.CanGrade);

        var firstWord = WordFor(fixture, state.Blocks[0].Text);
        ai.Analysis = [new VocabularyAnalysis
        {
            DictionaryForm = state.Blocks[0].Text, UsedForm = state.Blocks[0].Text,
            UsageCorrect = true
        }];
        writing.SetDraft("나는 학교에 가요");
        state = await writing.GradeAsync();

        Assert.Equal(NativePhase.Ready, state.Phase);
        var sentence = Assert.Single(state.Sentences);
        Assert.Equal("나는 학교에 가요", sentence.Wrote);
        // The feedback has the screen; the line and the words wait behind it.
        Assert.Same(sentence, state.Feedback);
        Assert.Equal((1, false, false), (state.Number, state.IsWriting, state.CanGrade));
        Assert.Equal(82, sentence.Accuracy);
        Assert.Equal(64, sentence.Fluency);
        // A server that sends no correction: its recommendation is a suggestion with nothing marked.
        Assert.Equal((SentenceVerdict.Compare, "저는 학교에 가요", "Accuracy note"), (sentence.Verdict, sentence.Correction.Suggested, sentence.Reason));
        Assert.Equal(string.Empty, state.Draft);
        Assert.Empty(state.Notices);
        // What the field still reports is not the next sentence.
        writing.SetDraft("나는 학교에 가요");
        Assert.Equal(string.Empty, writing.State.Draft);
        state = await writing.WriteAnotherAsync();
        Assert.Equal((2, true, null), (state.Number, state.IsWriting, state.Feedback));
        Assert.Equal([VocabQuizMark.Right, VocabQuizMark.Current, VocabQuizMark.Ahead], state.Marks.AsEnumerable());
        // Source GradeSentence(userInput, ""): no meaning and no target word; profile languages.
        var prompt = Assert.Single(ai.Graded);
        Assert.Equal((NativeSliceFixture.UserA, "나는 학교에 가요", "Korean", "English"), prompt);

        using (var scope = fixture.Scope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var activity = await db.UserActivities.AsNoTracking().SingleAsync();
            Assert.Equal(nameof(Activity.Writer), activity.Activity);
            Assert.Equal(NativeSliceFixture.UserA, activity.UserProfileId);
            Assert.Equal("나는 학교에 가요", activity.Input);
            Assert.Equal(82, activity.Accuracy);
            var attempt = await db.VocabularyLearningContexts.AsNoTracking()
                .Where(context => context.Activity == NativeWritingPresenter.ScoringActivity)
                .Join(db.VocabularyProgresses, context => context.VocabularyProgressId,
                    progress => progress.Id, (context, progress) => new { context, progress })
                .SingleAsync();
            Assert.Equal(NativeSliceFixture.UserA, attempt.progress.UserId);
            Assert.Equal(firstWord, attempt.progress.VocabularyWordId);
            Assert.Equal("Text", attempt.context.InputMode);
            Assert.True(attempt.context.WasCorrect);
        }

        // Three graded sentences unlock End session; the summary averages them.
        ai.Analysis = null;
        foreach (var (text, accuracy, fluency) in new[] { ("둘", 70, 50), ("셋", 64, 72) })
        {
            ai.Accuracy = accuracy;
            ai.Fluency = fluency;
            await writing.WriteAnotherAsync();
            writing.SetDraft(text);
            state = await writing.GradeAsync();
        }
        Assert.Equal(3, state.Sentences.Length);
        Assert.True(state.CanEndSession);
        state = await writing.EndSessionAsync();
        Assert.Equal(NativePhase.Summary, state.Phase);
        Assert.Equal(3, state.GradedCount);
        Assert.Null(state.Feedback);
        Assert.Equal([82, 70, 64], state.Sentences.Select(written => written.Accuracy));

        state = await writing.ContinueAsync();
        Assert.Equal(NativePhase.Ready, state.Phase);
        Assert.Empty(state.Sentences);
        Assert.Equal(0, state.GradedCount);
        Assert.Equal(4, state.Blocks.Length);

        var exit = await writing.ExitAsync();
        Assert.Equal(NativeDestination.TodaysPlan, exit.Destination);
        Assert.Null(exit.ErrorKey);
        Assert.True(exit.HasPendingSync);
        // Commands after exit are ignored.
        writing.SetDraft("late");
        Assert.Equal(NativeDestination.TodaysPlan, (await writing.GradeAsync()).Destination);
        Assert.Equal(3, ai.Graded.Count);
        Assert.Equal(3, await CountUserActivitiesAsync(fixture, NativeSliceFixture.UserA));
    }

    [Fact]
    public async Task ChooseOwn_UsesFirstResourceOnlyWordsAndCreatesAnAdHocRow()
    {
        using var fixture = new NativeSliceFixture();
        await SeedWordsAsync(fixture, NativeSliceFixture.UserA, 6, phrases: 2);
        await SignInAsync(fixture, NativeSliceFixture.EmailA);
        using var writing = Presenter(fixture, new FakeWritingAi());

        var state = await writing.OpenAsync(ChooseOwnLaunch(fixture, NativeSliceFixture.UserA));

        Assert.Equal(NativePhase.Ready, state.Phase);
        Assert.Equal(4, state.Blocks.Length);
        // Phrases are filtered out (WritingActivityVocabularyFilter).
        Assert.DoesNotContain(state.Blocks, block => block.Text.StartsWith("phrase", StringComparison.Ordinal));
        for (var i = 0; i < 10; i++)
        {
            state = await writing.ShuffleAsync();
            Assert.Equal(4, state.Blocks.Length);
            Assert.Equal(4, state.Blocks.Select(block => block.WordId).Distinct().Count());
        }
        await writing.ExitAsync();

        using var scope = fixture.Scope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var row = await db.DailyPlanCompletions.AsNoTracking()
            .SingleAsync(item => item.PlanItemId.StartsWith("adhoc-"));
        Assert.Equal(NativeSliceFixture.UserA, row.UserProfileId);
        Assert.Equal(nameof(PlanActivityType.Writing), row.ActivityType);
        Assert.Equal(fixture.ResourceId(NativeSliceFixture.UserA), row.ResourceId);
    }

    [Fact]
    public async Task EndSessionDuringGrading_KeepsTheSummaryAndCountsTheLateGrade()
    {
        using var fixture = new NativeSliceFixture();
        var owner = NativeSliceFixture.UserA;
        await SeedWordsAsync(fixture, owner, 6);
        await SignInAsync(fixture, NativeSliceFixture.EmailA);
        var ai = new FakeWritingAi();
        using var writing = Presenter(fixture, ai);
        await writing.OpenAsync(ChooseOwnLaunch(fixture, owner));
        for (var i = 0; i < 3; i++)
        {
            writing.SetDraft($"sentence {i}");
            await writing.GradeAsync();
            await writing.WriteAnotherAsync();
        }
        Assert.True(writing.State.CanEndSession);

        var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        ai.GradeGate = gate;
        writing.SetDraft("sentence 3");
        var pending = writing.GradeAsync();
        Assert.True(writing.State.IsGrading);
        // Source keeps End session available while grading.
        Assert.True(writing.State.CanEndSession);
        var summary = await writing.EndSessionAsync();
        Assert.Equal(NativePhase.Summary, summary.Phase);
        Assert.True(summary.IsGrading);
        Assert.False(summary.CanContinue);
        // Continue waits for the in-flight grade.
        Assert.Equal(NativePhase.Summary, (await writing.ContinueAsync()).Phase);

        gate.SetResult(true);
        var landed = await pending;

        // The late grade updates the summary instead of reopening the input.
        Assert.Equal(NativePhase.Summary, landed.Phase);
        Assert.Equal(NativePhase.Summary, writing.State.Phase);
        Assert.False(landed.IsGrading);
        Assert.True(landed.CanContinue);
        Assert.Equal(4, landed.GradedCount);
        using (var scope = fixture.Scope())
        {
            var rows = await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
                .UserActivities.AsNoTracking()
                .Where(row => row.UserProfileId == owner && row.Activity == nameof(Activity.Writer))
                .Select(row => row.Input).ToListAsync();
            Assert.Equal(4, rows.Count);
            Assert.Contains("sentence 3", rows);
        }

        var next = await writing.ContinueAsync();
        Assert.Equal(NativePhase.Ready, next.Phase);
        Assert.False(next.IsGrading);
        Assert.Equal(0, next.GradedCount);
        Assert.Empty(next.Sentences);
        Assert.Equal(NativeDestination.TodaysPlan, (await writing.ExitAsync()).Destination);
    }

    [Fact]
    public async Task ExitDuringGrading_RecordsNothingAndStopsTheTimer()
    {
        using var fixture = new NativeSliceFixture();
        var owner = NativeSliceFixture.UserA;
        await SeedWordsAsync(fixture, owner, 6);
        await SignInAsync(fixture, NativeSliceFixture.EmailA);
        var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var ai = new FakeWritingAi { GradeGate = gate };
        using var writing = Presenter(fixture, ai);
        await writing.OpenAsync(ChooseOwnLaunch(fixture, owner));
        writing.SetDraft("sentence");
        var pending = writing.GradeAsync();

        var exit = await writing.ExitAsync();
        gate.SetResult(true);
        await pending;

        Assert.Equal(NativeDestination.TodaysPlan, exit.Destination);
        Assert.Null(exit.ErrorKey);
        Assert.Equal(NativeDestination.TodaysPlan, writing.State.Destination);
        using var scope = fixture.Scope();
        Assert.False(await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
            .UserActivities.AnyAsync(row => row.UserProfileId == owner));
    }

    [Fact]
    public async Task DraftTypedDuringGrading_IsClearedAsTheSourceDoes()
    {
        using var fixture = new NativeSliceFixture();
        await SeedWordsAsync(fixture, NativeSliceFixture.UserA, 6);
        await SignInAsync(fixture, NativeSliceFixture.EmailA);
        var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var ai = new FakeWritingAi { GradeGate = gate };
        using var writing = Presenter(fixture, ai);
        await writing.OpenAsync(ChooseOwnLaunch(fixture, NativeSliceFixture.UserA));
        writing.SetDraft("first sentence");
        var pending = writing.GradeAsync();
        // Source Writing.razor leaves the field enabled while grading and its
        // GradeMe sets userInput = "" after the grade, whatever was typed since.
        writing.SetDraft("typed while grading");
        gate.SetResult(true);
        var state = await pending;

        Assert.Equal(string.Empty, state.Draft);
        Assert.False(state.CanGrade);
        Assert.Equal("first sentence", Assert.Single(state.Sentences).Wrote);
        Assert.Equal("first sentence", Assert.Single(ai.Graded).Sentence);
    }

    /// <summary>
    /// Issue 433: in plan mode the shuffle returned the same first four words, so the button
    /// did nothing. It walks the plan's focus words in order instead, and wraps.
    /// </summary>
    [Fact]
    public async Task FocusVocabulary_ShuffleBringsTheNextFocusWords()
    {
        using var fixture = new NativeSliceFixture();
        await SeedWordsAsync(fixture, NativeSliceFixture.UserA, 6);
        await SignInAsync(fixture, NativeSliceFixture.EmailA);
        var focus = Enumerable.Range(0, 6).Select(i => fixture.WordId(NativeSliceFixture.UserA, i))
            .Reverse().ToArray();
        using var writing = Presenter(fixture, new FakeWritingAi());
        var launch = ChooseOwnLaunch(fixture, NativeSliceFixture.UserA) with
        {
            ResourceIds = [], FocusVocabularyIds = [.. focus]
        };

        var state = await writing.OpenAsync(launch);
        Assert.Equal(focus.Take(4), state.Blocks.Select(block => block.WordId));

        state = await writing.ShuffleAsync();
        Assert.Equal(new[] { focus[4], focus[5], focus[0], focus[1] },
            state.Blocks.Select(block => block.WordId));
        Assert.True(state.Notices.IsDefaultOrEmpty);

        state = await writing.ShuffleAsync();
        Assert.Equal(focus.Skip(2), state.Blocks.Select(block => block.WordId));
    }

    /// <summary>
    /// Issue 433, the Captain's decision on pull request 441: in a plan a grade moves on to the
    /// next plan words, never to a word outside the plan, and Continue practice starts again at
    /// the plan's first words (the web page's rule too).
    /// </summary>
    [Fact]
    public async Task FocusVocabulary_GradeBringsTheNextFocusWords_AndContinueStartsAgain()
    {
        using var fixture = new NativeSliceFixture();
        await SeedWordsAsync(fixture, NativeSliceFixture.UserA, 8);
        await SignInAsync(fixture, NativeSliceFixture.EmailA);
        var focus = Enumerable.Range(0, 6).Select(i => fixture.WordId(NativeSliceFixture.UserA, i))
            .ToArray();
        using var writing = Presenter(fixture, new FakeWritingAi());
        // A plan launch names its resource too: the two words outside the plan are in it.
        var launch = ChooseOwnLaunch(fixture, NativeSliceFixture.UserA) with
        {
            FocusVocabularyIds = [.. focus]
        };
        var state = await writing.OpenAsync(launch);
        Assert.Equal(focus.Take(4), state.Blocks.Select(block => block.WordId));

        for (var i = 0; i < 3; i++)
        {
            writing.SetDraft($"sentence {i}");
            await writing.GradeAsync();
            state = await writing.WriteAnotherAsync();
            Assert.All(state.Blocks, block => Assert.Contains(block.WordId, focus));
            if (i == 0)
                Assert.Equal(new[] { focus[4], focus[5], focus[0], focus[1] },
                    state.Blocks.Select(block => block.WordId));
        }
        state = await writing.ShuffleAsync();
        Assert.Equal(new[] { focus[4], focus[5], focus[0], focus[1] },
            state.Blocks.Select(block => block.WordId));

        Assert.Equal(NativePhase.Summary, (await writing.EndSessionAsync()).Phase);
        state = await writing.ContinueAsync();

        Assert.Equal(NativePhase.Ready, state.Phase);
        Assert.Equal(focus.Take(4), state.Blocks.Select(block => block.WordId));
    }

    /// <summary>Issue 433: outside plan mode a shuffle always brings a word that was not showing.</summary>
    [Fact]
    public async Task Shuffle_AlwaysBringsAWordThatWasNotShowing()
    {
        using var fixture = new NativeSliceFixture();
        await SeedWordsAsync(fixture, NativeSliceFixture.UserA, 5);
        await SignInAsync(fixture, NativeSliceFixture.EmailA);
        using var writing = Presenter(fixture, new FakeWritingAi());

        var state = await writing.OpenAsync(ChooseOwnLaunch(fixture, NativeSliceFixture.UserA));
        for (var i = 0; i < 20; i++)
        {
            var before = state.Blocks.Select(block => block.WordId).ToHashSet();
            state = await writing.ShuffleAsync();
            Assert.Equal(4, state.Blocks.Select(block => block.WordId).Distinct().Count());
            Assert.Contains(state.Blocks, block => !before.Contains(block.WordId));
        }
    }

    /// <summary>Issue 433: with no word beyond the ones showing, the tap says so instead of doing nothing.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Shuffle_WithNoOtherWordSaysSo(bool focusMode)
    {
        using var fixture = new NativeSliceFixture();
        await SeedWordsAsync(fixture, NativeSliceFixture.UserA, 4);
        await SignInAsync(fixture, NativeSliceFixture.EmailA);
        using var writing = Presenter(fixture, new FakeWritingAi());
        var launch = ChooseOwnLaunch(fixture, NativeSliceFixture.UserA);
        if (focusMode)
            launch = launch with
            {
                ResourceIds = [],
                FocusVocabularyIds = [.. Enumerable.Range(0, 4)
                    .Select(i => fixture.WordId(NativeSliceFixture.UserA, i))]
            };

        var state = await writing.OpenAsync(launch);
        Assert.True(state.Notices.IsDefaultOrEmpty);
        var before = state.Blocks.Select(block => block.WordId).Order().ToArray();

        state = await writing.ShuffleAsync();

        Assert.Equal(before, state.Blocks.Select(block => block.WordId).Order());
        var notice = Assert.Single(state.Notices);
        Assert.Equal(NativeMessageKind.Info, notice.Kind);
        Assert.Equal("Writing_NoMoreVocab", notice.Key);
        var english = new System.Resources.ResourceManager(
            "SentenceStudio.Resources.Strings.AppResources", typeof(SentenceStudio.Shared.Models.VocabularyWord).Assembly);
        Assert.Equal("These are all the words for this activity.",
            english.GetString(notice.Key!, System.Globalization.CultureInfo.InvariantCulture));
        Assert.False(string.IsNullOrWhiteSpace(
            english.GetString(notice.Key!, System.Globalization.CultureInfo.GetCultureInfo("ko"))));

        // The next action clears it, like every other message.
        state = await writing.UseBlockAsync(0);
        Assert.True(state.Notices.IsDefaultOrEmpty);
    }

    [Fact]
    public async Task EmptyStates_ShowSourceWarningsAndGoBack()
    {
        using var fixture = new NativeSliceFixture();
        await SeedWordsAsync(fixture, NativeSliceFixture.UserA, 0);
        await SignInAsync(fixture, NativeSliceFixture.EmailA);

        using (var noResource = Presenter(fixture, new FakeWritingAi()))
        {
            var state = await noResource.OpenAsync(ChooseOwnLaunch(fixture, NativeSliceFixture.UserA)
                with { ResourceIds = [] });
            Assert.Equal(NativePhase.Empty, state.Phase);
            Assert.Equal(NativeWritingText.NoVocabulary, state.ErrorKey);
            Assert.Equal(NativeWritingText.SelectResource, Assert.Single(state.Notices).Key);
            Assert.Equal(NativeDestination.TodaysPlan, (await noResource.ExitAsync()).Destination);
        }

        using var emptyResource = Presenter(fixture, new FakeWritingAi());
        var empty = await emptyResource.OpenAsync(ChooseOwnLaunch(fixture, NativeSliceFixture.UserA));
        Assert.Equal(NativePhase.Empty, empty.Phase);
        Assert.Equal(NativeWritingText.NoResourceVocabulary, Assert.Single(empty.Notices).Key);
    }

    [Fact]
    public async Task AiFailures_KeepTheDraftAndWriteNothing()
    {
        using var fixture = new NativeSliceFixture();
        await SeedWordsAsync(fixture, NativeSliceFixture.UserA, 4);
        await SignInAsync(fixture, NativeSliceFixture.EmailA);
        var ai = new FakeWritingAi { Fail = true };
        using var writing = Presenter(fixture, ai);
        await writing.OpenAsync(ChooseOwnLaunch(fixture, NativeSliceFixture.UserA));

        writing.SetDraft("문장");
        var state = await writing.GradeAsync();
        Assert.Equal("문장", state.Draft);
        Assert.Empty(state.Sentences);
        Assert.False(state.IsGrading);
        Assert.Equal(NativeWritingText.GradeFailed, Assert.Single(state.Notices).Key);

        ai.Fail = false;
        ai.ReturnNull = true;
        state = await writing.GradeAsync();
        Assert.Equal(NativeWritingText.GradeFailed, Assert.Single(state.Notices).Key);

        ai.Fail = true;
        state = await writing.TranslateAsync();
        Assert.Equal(NativeWritingText.TranslateFailed, Assert.Single(state.Notices).Key);
        Assert.False(state.IsTranslating);
        Assert.Equal(0, await CountUserActivitiesAsync(fixture, NativeSliceFixture.UserA));
        Assert.Equal(0, await fixture.AttemptCountAsync(NativeSliceFixture.UserA));
    }

    [Fact]
    public async Task Translate_UsesOwnedVocabularyFirstThenAiWithoutAnUnsyncableWord()
    {
        using var fixture = new NativeSliceFixture();
        await SeedWordsAsync(fixture, NativeSliceFixture.UserA, 4);
        await SignInAsync(fixture, NativeSliceFixture.EmailA);
        var ai = new FakeWritingAi();
        using var writing = Presenter(fixture, ai);
        var state = await writing.OpenAsync(ChooseOwnLaunch(fixture, NativeSliceFixture.UserA));

        var block = state.Blocks[0];
        writing.SetDraft(block.Text);
        state = await writing.TranslateAsync();
        Assert.StartsWith("native-", state.Meaning!.Text);
        Assert.False(state.Meaning.InTarget);
        Assert.False(state.CanTranslate);
        Assert.Empty(ai.Translated);

        // The same text again is no change; another sentence has another meaning.
        writing.SetDraft(block.Text);
        Assert.NotNull(writing.State.Meaning);
        Assert.Null((await writing.UseBlockAsync(0)).Meaning);

        writing.SetDraft("새 문장");
        state = await writing.TranslateAsync();
        Assert.Equal(new NativeWritingMeaning("translated: 새 문장", false), state.Meaning);
        Assert.Equal([(NativeSliceFixture.UserA, "새 문장")], ai.Translated);
        Assert.Equal("English", ai.TranslatedInto);
        // The draft stays for grading.
        Assert.Equal("새 문장", state.Draft);
        writing.SetDraft("새 문장이");
        Assert.Null(writing.State.Meaning);
        // No resource-less word is written: owner-scoped sync would refuse it.
        using var scope = fixture.Scope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.False(await db.VocabularyWords.AnyAsync(word => word.NativeLanguageTerm == "새 문장"));
    }

    [Fact]
    public async Task AbsentOrChangedOwner_FailsClosedWithoutRows()
    {
        using var fixture = new NativeSliceFixture();
        await SeedWordsAsync(fixture, NativeSliceFixture.UserA, 4);
        await SeedWordsAsync(fixture, NativeSliceFixture.UserB, 4);
        await SignInAsync(fixture, NativeSliceFixture.EmailA);
        var ai = new FakeWritingAi();

        using (var foreign = Presenter(fixture, ai))
        {
            var state = await foreign.OpenAsync(ChooseOwnLaunch(fixture, NativeSliceFixture.UserB));
            Assert.Equal(NativePhase.Blocked, state.Phase);
        }

        using var writing = Presenter(fixture, ai);
        await writing.OpenAsync(ChooseOwnLaunch(fixture, NativeSliceFixture.UserA));
        writing.SetDraft("문장");
        fixture.LoseOwner();
        var blocked = await writing.GradeAsync();
        Assert.Equal(NativePhase.Blocked, blocked.Phase);
        Assert.Empty(ai.Graded);

        // An owner change while the AI call is in flight discards the result.
        fixture.Activate(NativeSliceFixture.UserA);
        using var second = Presenter(fixture, ai);
        await second.OpenAsync(ChooseOwnLaunch(fixture, NativeSliceFixture.UserA));
        second.SetDraft("문장");
        ai.OnGrade = fixture.LoseOwner;
        Assert.Equal(NativePhase.Blocked, (await second.GradeAsync()).Phase);

        Assert.Equal(0, await CountUserActivitiesAsync(fixture, NativeSliceFixture.UserA));
        Assert.Equal(0, await CountUserActivitiesAsync(fixture, NativeSliceFixture.UserB));
        Assert.Equal(0, await fixture.AttemptCountAsync(NativeSliceFixture.UserA));
        using var scope = fixture.Scope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.False(await db.DailyPlanCompletions.AnyAsync(row =>
            row.UserProfileId == NativeSliceFixture.UserB));
    }

    [Fact]
    public async Task WritingAi_RendersTheSourceGradeSentencePromptWithoutTargetWord()
    {
        using var fixture = new NativeSliceFixture(sentenceGradingEnabled: true);
        await SeedWordsAsync(fixture, NativeSliceFixture.UserA, 1);
        await SignInAsync(fixture, NativeSliceFixture.EmailA);
        var ai = fixture.Provider.GetRequiredService<INativeWritingAi>();

        var grade = await ai.GradeAsync(NativeSliceFixture.UserA, "저는 학생이에요",
            "Korean", "English", CancellationToken.None);

        Assert.NotNull(grade);
        var prompt = Assert.Single(fixture.SentenceGateway.Prompts);
        Assert.Contains("I've written this sentence: \"저는 학생이에요\".", prompt);
        Assert.Contains("I am a student that speaks English, and I'm learning Korean.", prompt);
        Assert.DoesNotContain("which I mean to express", prompt);
        Assert.DoesNotContain("The target word to evaluate", prompt);
    }

    private static NativeWritingPresenter Presenter(NativeSliceFixture fixture, INativeWritingAi ai) =>
        ActivatorUtilities.CreateInstance<NativeWritingPresenter>(fixture.Provider, ai);

    private static NativeActivityLaunch ChooseOwnLaunch(NativeSliceFixture fixture, string owner) =>
        new(Writing, owner, new DateOnly(2026, 9, 28), null,
            [fixture.ResourceId(owner)], null, [], false, fixture.ResourceId(owner),
            PlanActivityType.Writing);

    [Fact]
    public async Task Blocks_ATermStoredWithWhiteSpace_IsShownWithoutIt()
    {
        // Issue 356: a term stored with a line break after it was drawn a line taller
        // (issue 328 showed it in the quiz), and tapping its block put the break in the draft.
        using var fixture = new NativeSliceFixture();
        await SeedWordsAsync(fixture, NativeSliceFixture.UserA, 4);
        using (var scope = fixture.Scope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            // The white space is written past SaveChanges, which trims a term it writes
            // (issue 357): these are rows from before that.
            foreach (var word in await db.VocabularyWords.AsNoTracking()
                         .Where(item => item.UserProfileId == NativeSliceFixture.UserA).ToListAsync())
                await NativeSliceFixture.StoreTermsPastTheSaveAsync(
                    db, word.Id, $" {word.TargetLanguageTerm}\n", word.NativeLanguageTerm!);
        }
        await SignInAsync(fixture, NativeSliceFixture.EmailA);
        using var writing = Presenter(fixture, new FakeWritingAi());

        var state = await writing.OpenAsync(ChooseOwnLaunch(fixture, NativeSliceFixture.UserA));

        Assert.Equal(4, state.Blocks.Length);
        Assert.All(state.Blocks, block => Assert.Equal(block.Text.Trim(), block.Text));
        state = await writing.UseBlockAsync(0);
        state = await writing.UseBlockAsync(1);
        Assert.Equal($"{state.Blocks[0].Text} {state.Blocks[1].Text}", state.Draft);
    }

    /// <summary>Seeds words as LexicalUnitType.Word (Writing filters everything else) plus optional phrases.</summary>
    [Fact]
    public async Task Translate_AnOwnedWordStoredWithWhiteSpace_IsShownWithoutIt()
    {
        // Issue 356, the review of pull request #418: Translate looks the sentence up among
        // the learner's own words, by target term and then by meaning, and the message showed
        // what was found as stored.
        using var fixture = new NativeSliceFixture();
        var owner = NativeSliceFixture.UserA;
        await SeedWordsAsync(fixture, owner, 4);
        await fixture.SeedAsync(NativeSliceFixture.UserB, wordCount: 0);
        using (var scope = fixture.Scope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.VocabularyWords.AddRange(
                new VocabularyWord
                {
                    Id = "shown-by-target", TargetLanguageTerm = "죽다",
                    NativeLanguageTerm = "to die", Language = "Korean", UserProfileId = owner
                },
                new VocabularyWord
                {
                    Id = "shown-by-meaning", TargetLanguageTerm = "부엌",
                    NativeLanguageTerm = "kitchen", Language = "Korean", UserProfileId = owner
                },
                // Another learner's words with the same terms are never the ones shown.
                new VocabularyWord
                {
                    Id = "other-by-target", TargetLanguageTerm = "죽다",
                    NativeLanguageTerm = "theirs", Language = "Korean",
                    UserProfileId = NativeSliceFixture.UserB
                },
                new VocabularyWord
                {
                    Id = "other-by-meaning", TargetLanguageTerm = "theirs",
                    NativeLanguageTerm = "kitchen", Language = "Korean",
                    UserProfileId = NativeSliceFixture.UserB
                });
            await db.SaveChangesAsync();
            // The white space is written past SaveChanges, which trims a term it writes
            // (issue 357): these are rows from before that.
            await NativeSliceFixture.StoreTermsPastTheSaveAsync(
                db, "shown-by-target", "죽다", "  to die\n ");
            await NativeSliceFixture.StoreTermsPastTheSaveAsync(
                db, "shown-by-meaning", " 부엌\n", "kitchen");
            await NativeSliceFixture.StoreTermsPastTheSaveAsync(
                db, "other-by-target", "죽다", " theirs\n");
            await NativeSliceFixture.StoreTermsPastTheSaveAsync(
                db, "other-by-meaning", " theirs\n", "kitchen");
        }
        await SignInAsync(fixture, NativeSliceFixture.EmailA);
        var ai = new FakeWritingAi();
        using var writing = Presenter(fixture, ai);
        await writing.OpenAsync(ChooseOwnLaunch(fixture, owner));

        writing.SetDraft("죽다");
        Assert.Equal(new NativeWritingMeaning("to die", false), (await writing.TranslateAsync()).Meaning);
        writing.SetDraft("kitchen");
        // Written in the learner's own language, it is shown in the one being learned.
        Assert.Equal(new NativeWritingMeaning("부엌", true), (await writing.TranslateAsync()).Meaning);
        Assert.Empty(ai.Translated);

        using var after = fixture.Scope();
        var stored = await after.ServiceProvider.GetRequiredService<ApplicationDbContext>()
            .VocabularyWords.AsNoTracking().Where(word => word.UserProfileId == owner)
            .ToDictionaryAsync(word => word.Id);
        Assert.Equal("  to die\n ", stored["shown-by-target"].NativeLanguageTerm);
        Assert.Equal(" 부엌\n", stored["shown-by-meaning"].TargetLanguageTerm);
    }

    private static async Task SeedWordsAsync(NativeSliceFixture fixture, string owner,
        int words, int phrases = 0)
    {
        await fixture.SeedAsync(owner, wordCount: words + phrases);
        using var scope = fixture.Scope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        for (var i = 0; i < words + phrases; i++)
        {
            var word = await db.VocabularyWords.SingleAsync(item => item.Id == fixture.WordId(owner, i));
            word.LexicalUnitType = i < words ? LexicalUnitType.Word : LexicalUnitType.Phrase;
            if (i >= words)
                word.TargetLanguageTerm = $"phrase-{owner}-{i}";
        }
        await db.SaveChangesAsync();
    }

    private static string WordFor(NativeSliceFixture fixture, string target)
    {
        using var scope = fixture.Scope();
        return scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
            .VocabularyWords.AsNoTracking().Single(word => word.TargetLanguageTerm == target).Id;
    }

    private static async Task<int> CountUserActivitiesAsync(NativeSliceFixture fixture, string owner)
    {
        using var scope = fixture.Scope();
        return await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
            .UserActivities.CountAsync(row => row.UserProfileId == owner);
    }

    private static async Task SignInAsync(NativeSliceFixture fixture, string email) =>
        Assert.Equal(NativePhase.Ready,
            (await fixture.Auth.SignInAsync(email, "fixture-password")).Phase);

    private sealed class FakeWritingAi : INativeWritingAi
    {
        public List<(string Owner, string Sentence, string Target, string Native)> Graded { get; } = [];
        public List<(string Owner, string Text)> Translated { get; } = [];
        public string? TranslatedInto { get; private set; }
        public bool Fail { get; set; }
        public bool ReturnNull { get; set; }
        public double Accuracy { get; set; } = 82;
        public double Fluency { get; set; } = 64;
        public List<VocabularyAnalysis>? Analysis { get; set; }
        public Action? OnGrade { get; set; }
        /// <summary>When set, the next grade waits for it.</summary>
        public TaskCompletionSource<bool>? GradeGate { get; set; }

        public async Task<GradeResponse?> GradeAsync(string owner, string sentence,
            string targetLanguage, string nativeLanguage, CancellationToken cancellationToken)
        {
            if (Fail)
                throw new HttpRequestException("Synthetic grader offline.");
            Graded.Add((owner, sentence, targetLanguage, nativeLanguage));
            OnGrade?.Invoke();
            if (GradeGate is { } gate)
            {
                GradeGate = null;
                await gate.Task.WaitAsync(cancellationToken);
            }
            return ReturnNull ? null : new GradeResponse
            {
                Accuracy = Accuracy,
                Fluency = Fluency,
                AccuracyExplanation = "Accuracy note",
                FluencyExplanation = "Fluency note",
                GrammarNotes = new GrammarNotes
                {
                    RecommendedTranslation = "저는 학교에 가요",
                    Explanation = "Grammar note"
                },
                VocabularyAnalysis = Analysis
            };
        }

        public Task<string?> TranslateAsync(string owner, string text, string nativeLanguage, CancellationToken cancellationToken)
        {
            if (Fail)
                throw new HttpRequestException("Synthetic translator offline.");
            Translated.Add((owner, text));
            TranslatedInto = nativeLanguage;
            return Task.FromResult<string?>($"translated: {text}");
        }
    }
}
