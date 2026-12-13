using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Data;
using SentenceStudio.Shared.Models;
using Xunit;

namespace SentenceStudio.Native.Tests;

/// <summary>
/// Issue 432: a round can end with no word left to ask (every word mastered or marked Known).
/// On the iPad, Continue then drew a quiz with no question, and Back from it said the quiz was
/// "no longer available".
/// </summary>
public sealed class NativeQuizNoWordsLeftTests
{
    private const string UserA = NativeSliceFixture.UserA;

    // Back on the quiz that Continue had finished tried to suspend it, failed the plan check
    // and refused the launch: the learner read "no longer available" in place of the dashboard.
    [Fact]
    public async Task Back_AfterContinueFinishedTheQuiz_StaysFinished_WithoutAnError()
    {
        using var fixture = new NativeSliceFixture();
        var (quiz, _) = await FinishEveryWordAsync(fixture);

        var finished = await quiz.ContinueRoundAsync();
        Assert.Equal(NativePhase.Ready, finished.Phase);
        Assert.Equal(NativeDestination.TodaysPlan, finished.Destination);

        var back = await quiz.BackAsync();

        Assert.Equal(NativePhase.Ready, back.Phase);
        Assert.Equal(NativeDestination.TodaysPlan, back.Destination);
        Assert.Null(back.ErrorKey);
    }

    // Review of #731: a completion that fails from the exhausted summary returns that summary with
    // its save error. It still says no word is left (the head keeps its notice), Continue and
    // fresh words are refused there, and Done is the retry that completes.
    [Fact]
    public async Task Done_FailingOnTheExhaustedSummary_KeepsNoWordsLeft_AndRetryCompletes()
    {
        using var fixture = new NativeSliceFixture();
        var (quiz, summaries) = await FinishEveryWordAsync(fixture);
        Assert.True(summaries[^1].NoWordsLeft);

        fixture.FaultSessions.FailNextComplete = true;
        var failed = await quiz.DoneAsync();

        Assert.Equal(NativePhase.Error, failed.Phase);
        Assert.Equal(NativeDestination.QuizSummary, failed.Destination);
        Assert.Equal(NativeText.SaveFailed, failed.ErrorKey);
        Assert.True(failed.NoWordsLeft);

        var retried = await quiz.DoneAsync();

        Assert.Equal(NativePhase.Ready, retried.Phase);
        Assert.Equal(NativeDestination.TodaysPlan, retried.Destination);
        Assert.Null(retried.ErrorKey);
    }

    // The summary of that last round says there is nothing left, so a head offers Done alone.
    // Read by name at run time so that this file builds without the fix and the test fails
    // there (docs/admin-feedback-fix.md, "The proof").
    [Fact]
    public async Task Summary_SaysWhenNoWordIsLeft_AndNotWhileWordsRemain()
    {
        using var fixture = new NativeSliceFixture();
        var (_, summaries) = await FinishEveryWordAsync(fixture);

        Assert.NotEmpty(summaries);
        Assert.True(NoWordsLeft(summaries[^1]));
        Assert.All(summaries.Take(summaries.Count - 1),
            summary => Assert.False(NoWordsLeft(summary)));

        using var answered = new NativeSliceFixture();
        await answered.SeedAsync(UserA);
        var planItemId = await answered.GenerateQuizPlanAsync(UserA);
        var launch = (await answered.Dashboard.SelectAssignedQuizAsync(planItemId))!;
        answered.Activate(UserA);
        var quiz = answered.Quiz;
        var state = await quiz.OpenAsync(launch);
        for (var turn = 0; turn < 50 && state.Phase == NativePhase.Ready; turn++)
        {
            await quiz.AnswerAsync(state.Choices[0].Text);
            state = await quiz.NextAsync();
        }
        Assert.Equal(NativePhase.Summary, state.Phase);
        Assert.False(NoWordsLeft(state));
    }

    internal static bool NoWordsLeft(NativeQuizState state) =>
        (bool)(typeof(NativeQuizState).GetProperty("NoWordsLeft")?.GetValue(state)
            ?? throw new Xunit.Sdk.XunitException(
                "The quiz state does not say whether any word is left to ask."));

    /// <summary>
    /// Marks every word of today's quiz Known, round after round, and stops on the summary of
    /// the round that leaves no word. Returns every summary on the way, the last one last.
    /// </summary>
    private static async Task<(NativeQuizPresenter Quiz, List<NativeQuizState> Summaries)>
        FinishEveryWordAsync(NativeSliceFixture fixture)
    {
        await fixture.SeedAsync(UserA);
        var planItemId = await fixture.GenerateQuizPlanAsync(UserA);
        var launch = (await fixture.Dashboard.SelectAssignedQuizAsync(planItemId))!;
        fixture.Activate(UserA);
        var quiz = fixture.Quiz;
        var state = await quiz.OpenAsync(launch);
        var words = launch.FocusVocabularyIds.Length;
        Assert.True(words > 0);

        var summaries = new List<NativeQuizState>();
        var marked = 0;
        for (var step = 0; step < 200; step++)
        {
            if (state.Phase == NativePhase.Ready)
            {
                state = await quiz.MarkKnownAsync();
                marked++;
                continue;
            }
            Assert.Equal(NativePhase.Summary, state.Phase);
            summaries.Add(state);
            if (marked >= words)
                break;
            state = await quiz.ContinueRoundAsync();
        }
        Assert.Equal(words, marked);
        Assert.Equal(NativePhase.Summary, state.Phase);
        return (quiz, summaries);
    }
}

/// <summary>
/// Issue 432, the review of pull request #440: the same journeys through the adapters the
/// iOS head registers (the completion adapter checks the saved run before it completes it).
/// </summary>
public sealed class NativeQuizNoWordsLeftProductionTests
{
    private const string UserA = NativeSliceFixture.UserA;

    // Every word marked Known without one answer: Done must reach the dashboard and
    // complete the plan card and the run, and both must still be so after a restart.
    [Fact]
    public async Task Done_AfterEveryWordWasMarkedKnown_CompletesThePlanCard_AndSurvivesRestart()
    {
        using var fixture = new NativeSliceFixture(productionAdapters: true);
        var (quiz, planItemId, state) = await OpenAsync(fixture);
        state = await MarkTheRestKnownAsync(quiz, state);

        var done = await quiz.DoneAsync();

        await AssertCompletedAsync(fixture, planItemId, done);
    }

    // Answers first, then the last unanswered word marked Known: the round's last turn has
    // no receipt, and Done must still complete.
    [Fact]
    public async Task Done_AfterTheLastWordWasMarkedKnown_CompletesThePlanCard_AndSurvivesRestart()
    {
        using var fixture = new NativeSliceFixture(productionAdapters: true);
        var (quiz, planItemId, state) = await OpenAsync(fixture);
        Assert.Equal(NativePhase.Ready, state.Phase);
        var feedback = await quiz.AnswerAsync(state.Choices[0].Text);
        Assert.Equal(NativePhase.Feedback, feedback.Phase);
        state = await quiz.NextAsync();
        Assert.Equal(1, await fixture.AttemptCountAsync(UserA));
        state = await MarkTheRestKnownAsync(quiz, state);

        var done = await quiz.DoneAsync();

        await AssertCompletedAsync(fixture, planItemId, done);
    }

    // The summary's offer of fresh words: the finished card is completed and the next question
    // is a word the finished quiz did not ask. The command is called by name so that this file
    // builds without the fix and the test fails there (docs/admin-feedback-fix.md, "The proof").
    [Fact]
    public async Task FreshWords_AfterNoWordWasLeft_CompletesThePlanCard_AndAsksAWordNotInTheFinishedQuiz()
    {
        using var fixture = new NativeSliceFixture(productionAdapters: true);
        await fixture.SeedAsync(UserA, wordCount: 8);
        var asked = new[] { fixture.WordId(UserA, 0), fixture.WordId(UserA, 1) };
        fixture.SetPlanFocus(UserA, asked);
        var (quiz, planItemId, state) = await OpenSeededAsync(fixture);
        state = await MarkTheRestKnownAsync(quiz, state);
        Assert.Equal(asked.Order(), state.Results.Select(result => result.WordId).Order());

        var fresh = await StartFreshWordsAsync(quiz);

        Assert.Null(fresh.ErrorKey);
        Assert.Equal(NativePhase.Ready, fresh.Phase);
        Assert.Equal(NativeDestination.VocabularyQuiz, fresh.Destination);
        Assert.NotNull(fresh.Prompt);
        Assert.DoesNotContain(fresh.Prompt!.WordId, asked);
        var rows = await fixture.RowsAsync(UserA, planItemId);
        Assert.True(rows.Item.IsCompleted);

        // The other learner's rows are not touched by it.
        Assert.Equal(0, await fixture.AttemptCountAsync(NativeSliceFixture.UserB));
    }

    // With no other word to ask, fresh words still finishes the card and shows the state every
    // launch shows then (every word Known), never a question page with no question; Done leaves.
    [Fact]
    public async Task FreshWords_WithNoOtherWord_CompletesThePlanCard_AndSaysEveryWordIsKnown()
    {
        using var fixture = new NativeSliceFixture(productionAdapters: true);
        var (quiz, planItemId, state) = await OpenAsync(fixture);
        state = await MarkTheRestKnownAsync(quiz, state);

        var fresh = await StartFreshWordsAsync(quiz);

        Assert.Equal(NativePhase.Summary, fresh.Phase);
        Assert.Equal(NativeDestination.QuizSummary, fresh.Destination);
        Assert.True(fresh.AllWordsKnown);
        Assert.Null(fresh.Prompt);
        Assert.True((await fixture.RowsAsync(UserA, planItemId)).Item.IsCompleted);
        var done = await quiz.DoneAsync();
        Assert.Equal(NativeDestination.TodaysPlan, done.Destination);
        Assert.Null(done.ErrorKey);
    }

    // Fresh words is the offer of that one summary: with words left it is refused and the
    // summary stays, with nothing completed.
    [Fact]
    public async Task FreshWords_WhileWordsAreLeft_IsRefused_AndCompletesNothing()
    {
        using var fixture = new NativeSliceFixture(productionAdapters: true);
        var (quiz, planItemId, state) = await OpenAsync(fixture);
        for (var turn = 0; turn < 50 && state.Phase == NativePhase.Ready; turn++)
        {
            await quiz.AnswerAsync(state.Choices[0].Text);
            state = await quiz.NextAsync();
        }
        Assert.Equal(NativePhase.Summary, state.Phase);
        Assert.False(NativeQuizNoWordsLeftTests.NoWordsLeft(state));

        var refused = await StartFreshWordsAsync(quiz);

        Assert.Equal(NativePhase.Summary, refused.Phase);
        Assert.Equal(NativeText.QuizUnavailable, refused.ErrorKey);
        Assert.False((await fixture.RowsAsync(UserA, planItemId)).Item.IsCompleted);
    }

    // The second review of pull request #440, finding 1. Words answered right until they leave
    // the quiz (three times by choice, three by text) are not Known by the shared rule, so the
    // selection alone would ask them again. With other words, fresh words asks only those.
    [Fact]
    public async Task FreshWords_AfterEveryWordWasAnsweredOut_AsksOnlyWordsTheFinishedQuizDidNotHold()
    {
        using var fixture = new NativeSliceFixture(productionAdapters: true);
        await fixture.SeedAsync(UserA, wordCount: 8);
        var asked = new[] { fixture.WordId(UserA, 0), fixture.WordId(UserA, 1) };
        fixture.SetPlanFocus(UserA, asked);
        var (quiz, planItemId, state) = await OpenSeededAsync(fixture);
        state = await AnswerEveryWordOutAsync(fixture, quiz, state);
        await AssertNotKnownAsync(fixture, asked);

        var fresh = await StartFreshWordsAsync(quiz);

        Assert.Null(fresh.ErrorKey);
        Assert.Equal(NativePhase.Ready, fresh.Phase);
        var freshAsked = new List<string>();
        for (var turn = 0; turn < 20 && fresh.Phase == NativePhase.Ready; turn++)
        {
            freshAsked.Add(fresh.Prompt!.WordId);
            await quiz.AnswerAsync(await CorrectAnswerAsync(fixture, fresh));
            fresh = await quiz.NextAsync();
        }
        Assert.Equal(NativePhase.Summary, fresh.Phase);
        Assert.Equal(6, freshAsked.Distinct().Count());
        Assert.DoesNotContain(freshAsked, asked.Contains);
        await AssertOriginalCompletedAsync(fixture, planItemId);
    }

    // The same finish when those are the learner's only words: the learner reads that no other
    // word is ready, not a question on the same words and not "every word Known" (none is).
    [Fact]
    public async Task FreshWords_AfterEveryWordWasAnsweredOut_WithNoOtherWord_SaysSo_AndAsksNothing()
    {
        using var fixture = new NativeSliceFixture(productionAdapters: true);
        await fixture.SeedAsync(UserA, wordCount: 2);
        var asked = new[] { fixture.WordId(UserA, 0), fixture.WordId(UserA, 1) };
        var (quiz, planItemId, state) = await OpenSeededAsync(fixture);
        state = await AnswerEveryWordOutAsync(fixture, quiz, state);
        await AssertNotKnownAsync(fixture, asked);

        var fresh = await StartFreshWordsAsync(quiz);

        Assert.Null(fresh.Prompt);
        Assert.False(fresh.AllWordsKnown);
        Assert.Equal(NativePhase.Empty, fresh.Phase);
        Assert.Equal(NativeDestination.VocabularyQuiz, fresh.Destination);
        Assert.Equal("VocabQuiz_NoFreshWords", fresh.ErrorKey);
        await AssertNotKnownAsync(fixture, asked);
        await AssertOriginalCompletedAsync(fixture, planItemId);

        fixture.Restart();
        fixture.Activate(UserA);
        await AssertOriginalCompletedAsync(fixture, planItemId);
    }

    // Review of #731: Back from the "no other word is ready" notice reached the snapshot save,
    // which has no batch, round or run row to save for a fresh launch that asked nothing, and
    // failed. Back leaves for Today's Plan, and the original card stays completed.
    [Fact]
    public async Task Back_AfterFreshWordsFoundNoOtherWord_ReachesTodaysPlan_WithoutAnError()
    {
        using var fixture = new NativeSliceFixture(productionAdapters: true);
        await fixture.SeedAsync(UserA, wordCount: 2);
        var (quiz, planItemId, state) = await OpenSeededAsync(fixture);
        state = await AnswerEveryWordOutAsync(fixture, quiz, state);
        var fresh = await StartFreshWordsAsync(quiz);
        Assert.Equal("VocabQuiz_NoFreshWords", fresh.ErrorKey);

        var back = await quiz.BackAsync();

        Assert.Equal(NativePhase.Ready, back.Phase);
        Assert.Equal(NativeDestination.TodaysPlan, back.Destination);
        Assert.Null(back.ErrorKey);
        await AssertOriginalCompletedAsync(fixture, planItemId);

        fixture.Restart();
        fixture.Activate(UserA);
        await AssertOriginalCompletedAsync(fixture, planItemId);
    }

    // Issue 532. A quiz suspended after a word had left it (answered out, short of Known) and
    // resumed keeps only its batch and last round in memory. Fresh words after it must still
    // leave that word out: it is read from the run's scoring receipts.
    [Fact]
    public async Task FreshWords_AfterAResumedQuiz_LeavesOutAWordThatLeftItBeforeItWasSuspended()
    {
        using var fixture = new NativeSliceFixture(productionAdapters: true);
        await fixture.SeedAsync(UserA, wordCount: 12);
        fixture.Activate(UserA);
        var launch = fixture.Dashboard.SelectNavigationEntry()!;
        var quiz = fixture.Quiz;
        var state = await quiz.OpenAsync(launch);
        var asked = new HashSet<string>();

        // Answer right until a word has left the quiz: asked, and in neither the batch nor
        // the last round of the saved run.
        var left = new List<string>();
        for (var step = 0; step < 400 && left.Count == 0; step++)
        {
            if (state.Phase == NativePhase.Ready)
            {
                asked.Add(state.Prompt!.WordId);
                Assert.Equal(NativePhase.Feedback,
                    (await quiz.AnswerAsync(await CorrectAnswerAsync(fixture, state))).Phase);
                state = await quiz.NextAsync();
            }
            else
            {
                Assert.Equal(NativePhase.Summary, state.Phase);
                Assert.False(NativeQuizNoWordsLeftTests.NoWordsLeft(state));
                state = await quiz.ContinueRoundAsync();
            }
            var saved = await SavedRunAsync(fixture);
            left = asked.Except(saved.Snapshot.BatchPool.Select(item => item.WordId))
                .Except(saved.Snapshot.SessionItemsWordIds).ToList();
        }
        Assert.NotEmpty(left);
        await AssertNotKnownAsync(fixture, [.. left]);

        Assert.Null((await quiz.BackAsync()).ErrorKey);
        fixture.Restart();
        fixture.Activate(UserA);
        var resumedQuiz = fixture.Quiz;
        Assert.Equal(NativePhase.ResumeChoice, (await resumedQuiz.OpenAsync(launch)).Phase);
        state = await resumedQuiz.ResumeAsync();
        Assert.Null(state.ErrorKey);
        foreach (var wordId in (await SavedRunAsync(fixture)).Snapshot.BatchPool.Select(item => item.WordId))
            asked.Add(wordId);
        for (var step = 0; step < 200 && !NativeQuizNoWordsLeftTests.NoWordsLeft(state); step++)
        {
            if (state.Phase == NativePhase.Ready)
            {
                asked.Add(state.Prompt!.WordId);
                state = await resumedQuiz.MarkKnownAsync();
            }
            else
                state = await resumedQuiz.ContinueRoundAsync();
        }
        Assert.True(NativeQuizNoWordsLeftTests.NoWordsLeft(state));

        var fresh = await StartFreshWordsAsync(resumedQuiz);

        var freshAsked = new List<string>();
        for (var turn = 0; turn < 20 && fresh.Phase == NativePhase.Ready; turn++)
        {
            freshAsked.Add(fresh.Prompt!.WordId);
            fresh = await resumedQuiz.MarkKnownAsync();
        }
        Assert.DoesNotContain(freshAsked, asked.Contains);
        Assert.Empty(freshAsked);
        Assert.Equal("VocabQuiz_NoFreshWords", fresh.ErrorKey);
    }

    // Issue 532, the review of pull request #732. A later run of the same launch context reuses
    // the first run's session row. Words answered only in the earlier run (short of Known) are
    // not this run's: fresh words after the later run still asks them.
    [Fact]
    public async Task FreshWords_AfterALaterRunOfTheSameRow_StillAsksWordsOnlyAnEarlierRunAnswered()
    {
        using var fixture = new NativeSliceFixture(productionAdapters: true);
        await fixture.SeedAsync(UserA, wordCount: 30);
        fixture.Activate(UserA);
        var launch = fixture.Dashboard.SelectNavigationEntry()!;
        var quiz = fixture.Quiz;

        // Run 1: answer right part-way through a round, short of Known, then leave it suspended.
        var state = await quiz.OpenAsync(launch);
        var earlier = new HashSet<string>();
        for (var turn = 0; turn < 6 && state.Phase == NativePhase.Ready; turn++)
        {
            earlier.Add(state.Prompt!.WordId);
            Assert.Equal(NativePhase.Feedback,
                (await quiz.AnswerAsync(await CorrectAnswerAsync(fixture, state))).Phase);
            state = await quiz.NextAsync();
        }
        Assert.NotEmpty(earlier);
        await AssertNotKnownAsync(fixture, [.. earlier]);
        var runRow = (await SavedRunAsync(fixture, includeRow: true)).Row;
        Assert.Null((await quiz.BackAsync()).ErrorKey);

        // Run 2: started over on the same row, every word it asks marked Known.
        fixture.Restart();
        fixture.Activate(UserA);
        quiz = fixture.Quiz;
        Assert.Equal(NativePhase.ResumeChoice, (await quiz.OpenAsync(launch)).Phase);
        state = await quiz.StartFreshAsync();
        Assert.Null(state.ErrorKey);
        Assert.Equal(runRow.Id, (await SavedRunAsync(fixture, includeRow: true)).Row.Id);
        var current = new HashSet<string>();
        for (var step = 0; step < 200 && !NativeQuizNoWordsLeftTests.NoWordsLeft(state); step++)
        {
            if (state.Phase == NativePhase.Ready)
            {
                current.Add(state.Prompt!.WordId);
                state = await quiz.MarkKnownAsync();
            }
            else
                state = await quiz.ContinueRoundAsync();
        }
        Assert.True(NativeQuizNoWordsLeftTests.NoWordsLeft(state));
        var onlyEarlier = earlier.Except(current).ToList();
        Assert.NotEmpty(onlyEarlier);

        var fresh = await StartFreshWordsAsync(quiz);

        var freshAsked = new List<string>();
        for (var turn = 0; turn < 40 && fresh.Phase == NativePhase.Ready; turn++)
        {
            freshAsked.Add(fresh.Prompt!.WordId);
            fresh = await quiz.MarkKnownAsync();
        }
        Assert.DoesNotContain(freshAsked, current.Contains);
        Assert.Contains(freshAsked, onlyEarlier.Contains);
    }

    private static async Task<(VocabQuizSavedState Snapshot, ActivitySession Row)> SavedRunAsync(
        NativeSliceFixture fixture, bool includeRow)
    {
        using var scope = fixture.Scope();
        var row = await scope.ServiceProvider
            .GetRequiredService<ApplicationDbContext>().ActivitySessions.AsNoTracking()
            .SingleAsync(row => row.UserId == UserA
                && row.ActivityType == "VocabularyReview"
                && row.Status == ActivitySessionStatus.InProgress);
        return (VocabQuizSavedState.Deserialize(row.StateJson), row);
    }

    private static async Task<VocabQuizSavedState> SavedRunAsync(NativeSliceFixture fixture)
    {
        using var scope = fixture.Scope();
        return VocabQuizSavedState.Deserialize((await scope.ServiceProvider
            .GetRequiredService<ApplicationDbContext>().ActivitySessions.AsNoTracking()
            .SingleAsync(row => row.UserId == UserA
                && row.ActivityType == "VocabularyReview"
                && row.Status == ActivitySessionStatus.InProgress)).StateJson);
    }

    // Finding 2. A quiz outside the plan keeps its time on an ad-hoc row. Fresh words after it
    // has the same launch key, and wrote its own minutes (zero, in its first minute) to the
    // finished quiz's row. Each run has a row of its own, and the earlier minutes stay. The
    // clock cannot run for minutes in a test, so the minutes a finished run recorded are
    // written to its row here, after it finished.
    [Fact]
    public async Task FreshWords_AfterAQuizOutsideThePlan_AndAgain_KeepEachRunsRowAndMinutes()
    {
        using var fixture = new NativeSliceFixture(productionAdapters: true);
        await fixture.SeedAsync(UserA, wordCount: 44);
        fixture.Activate(UserA);
        var launch = fixture.Dashboard.SelectNavigationEntry()!;
        var quiz = fixture.Quiz;
        var state = await MarkTheRestKnownAsync(quiz, await quiz.OpenAsync(launch));
        var first = Assert.Single(await AdHocRowsAsync(fixture));

        state = await StartFreshWordsAsync(quiz);
        Assert.Equal(NativePhase.Ready, state.Phase);
        await SetMinutesAsync(fixture, first.Id, 3);
        var second = Assert.Single(await AdHocRowsAsync(fixture), row => row.Id != first.Id);
        Assert.NotEqual(first.PlanItemId, second.PlanItemId);

        state = await MarkTheRestKnownAsync(quiz, state);
        state = await StartFreshWordsAsync(quiz);
        Assert.Equal(NativePhase.Ready, state.Phase);
        await SetMinutesAsync(fixture, second.Id, 2);
        var third = Assert.Single(await AdHocRowsAsync(fixture),
            row => row.Id != first.Id && row.Id != second.Id);

        // Leaving the third quiz in its first minute writes to the third row alone.
        var back = await quiz.BackAsync();
        Assert.Equal(NativeDestination.TodaysPlan, back.Destination);
        Assert.Null(back.ErrorKey);
        await AssertRunsAsync();

        fixture.Restart();
        fixture.Activate(UserA);
        await AssertRunsAsync();
        var reopened = fixture.Quiz;
        Assert.Equal(NativePhase.ResumeChoice, (await reopened.OpenAsync(launch)).Phase);
        var resumed = await reopened.ResumeAsync();
        Assert.Null(resumed.ErrorKey);
        Assert.Equal(NativePhase.Ready, resumed.Phase);
        await reopened.BackAsync();
        await AssertRunsAsync();

        async Task AssertRunsAsync()
        {
            var rows = await AdHocRowsAsync(fixture);
            Assert.Equal(3, rows.Count);
            Assert.Equal(3, rows.Single(row => row.Id == first.Id).MinutesSpent);
            Assert.Equal(2, rows.Single(row => row.Id == second.Id).MinutesSpent);
            Assert.Equal(0, rows.Single(row => row.Id == third.Id).MinutesSpent);
            Assert.All(rows, row => Assert.Equal(UserA, row.UserProfileId));
            using var scope = fixture.Scope();
            var saved = VocabQuizSavedState.Deserialize((await scope.ServiceProvider
                .GetRequiredService<ApplicationDbContext>().ActivitySessions.AsNoTracking()
                .SingleAsync(row => row.UserId == UserA
                    && row.Status == ActivitySessionStatus.InProgress)).StateJson);
            Assert.Equal(third.Id, saved.PlanItemRowId);
            Assert.Equal(third.PlanItemId, saved.AdHocPlanItemId);
        }
    }

    // The same fault without fresh words: the quiz outside the plan opened again after Done,
    // when every word is Known by then. Done on that summary wrote zero minutes to the
    // finished quiz's row.
    [Fact]
    public async Task Done_OnAQuizOutsideThePlanOpenedAgain_LeavesTheFinishedRunsMinutes()
    {
        using var fixture = new NativeSliceFixture(productionAdapters: true);
        await fixture.SeedAsync(UserA);
        fixture.Activate(UserA);
        var launch = fixture.Dashboard.SelectNavigationEntry()!;
        var quiz = fixture.Quiz;
        await MarkTheRestKnownAsync(quiz, await quiz.OpenAsync(launch));
        Assert.Equal(NativeDestination.TodaysPlan, (await quiz.DoneAsync()).Destination);
        var first = Assert.Single(await AdHocRowsAsync(fixture));
        await SetMinutesAsync(fixture, first.Id, 3);

        var again = await quiz.OpenAsync(launch);
        Assert.True(again.AllWordsKnown);
        Assert.Equal(NativeDestination.TodaysPlan, (await quiz.DoneAsync()).Destination);

        Assert.Equal(3, Assert.Single(await AdHocRowsAsync(fixture)).MinutesSpent);
    }

    /// <summary>Answers every question right until the round that leaves no word; never Mark Known.</summary>
    private static async Task<NativeQuizState> AnswerEveryWordOutAsync(
        NativeSliceFixture fixture, NativeQuizPresenter quiz, NativeQuizState state)
    {
        for (var step = 0; step < 200; step++)
        {
            if (state.Phase == NativePhase.Ready)
            {
                var feedback = await quiz.AnswerAsync(await CorrectAnswerAsync(fixture, state));
                Assert.Equal(NativePhase.Feedback, feedback.Phase);
                Assert.False(feedback.RequiresCorrection);
                state = await quiz.NextAsync();
                continue;
            }
            Assert.Equal(NativePhase.Summary, state.Phase);
            if (NativeQuizNoWordsLeftTests.NoWordsLeft(state))
                return state;
            state = await quiz.ContinueRoundAsync();
        }
        throw new Xunit.Sdk.XunitException("The quiz never ran out of words.");
    }

    private static async Task<string> CorrectAnswerAsync(NativeSliceFixture fixture, NativeQuizState state)
    {
        using var scope = fixture.Scope();
        var word = await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
            .VocabularyWords.AsNoTracking().SingleAsync(row => row.Id == state.Prompt!.WordId);
        return state.Prompt!.IsTargetLanguagePrompt ? word.NativeLanguageTerm! : word.TargetLanguageTerm!;
    }

    // Earned mastery is what the answers gave: practised, and short of Known.
    private static async Task AssertNotKnownAsync(NativeSliceFixture fixture, string[] wordIds)
    {
        using var scope = fixture.Scope();
        var rows = await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
            .VocabularyProgresses.AsNoTracking()
            .Where(row => row.UserId == UserA && wordIds.Contains(row.VocabularyWordId))
            .ToListAsync();
        Assert.Equal(wordIds.Length, rows.Count);
        Assert.All(rows, row =>
        {
            Assert.True(row.TotalAttempts > 0);
            Assert.False(row.IsUserDeclared);
            Assert.False(SentenceStudio.Services.VocabularyKnownRule.IsKnownByScore(row));
        });
    }

    private static async Task AssertOriginalCompletedAsync(NativeSliceFixture fixture, string planItemId)
    {
        using var scope = fixture.Scope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.True((await db.DailyPlanCompletions.AsNoTracking().SingleAsync(row =>
            row.UserProfileId == UserA && row.PlanItemId == planItemId)).IsCompleted);
        var sessions = await db.ActivitySessions.AsNoTracking()
            .Where(row => row.UserId == UserA && row.ActivityType == "VocabularyReview"
                && row.LaunchContextKey.Contains(planItemId))
            .ToListAsync();
        Assert.Equal(ActivitySessionStatus.Completed, Assert.Single(sessions).Status);
    }

    private static async Task<List<DailyPlanCompletion>> AdHocRowsAsync(NativeSliceFixture fixture)
    {
        using var scope = fixture.Scope();
        return await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
            .DailyPlanCompletions.AsNoTracking()
            .Where(row => row.PlanItemId.StartsWith("adhoc-")).ToListAsync();
    }

    private static async Task SetMinutesAsync(NativeSliceFixture fixture, string rowId, int minutes)
    {
        using var scope = fixture.Scope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        (await db.DailyPlanCompletions.SingleAsync(row => row.Id == rowId)).MinutesSpent = minutes;
        await db.SaveChangesAsync();
    }

    private static Task<NativeQuizState> StartFreshWordsAsync(NativeQuizPresenter quiz) =>
        (Task<NativeQuizState>)(typeof(NativeQuizPresenter).GetMethod("StartFreshWordsAsync")
            ?.Invoke(quiz, [CancellationToken.None])
            ?? throw new Xunit.Sdk.XunitException(
                "The quiz has no way to start fresh words from the summary."));

    private static async Task<(NativeQuizPresenter Quiz, string PlanItemId, NativeQuizState State)>
        OpenAsync(NativeSliceFixture fixture)
    {
        await fixture.SeedAsync(UserA);
        return await OpenSeededAsync(fixture);
    }

    private static async Task<(NativeQuizPresenter Quiz, string PlanItemId, NativeQuizState State)>
        OpenSeededAsync(NativeSliceFixture fixture)
    {
        var planItemId = await fixture.GenerateQuizPlanAsync(UserA);
        var launch = (await fixture.Dashboard.SelectAssignedQuizAsync(planItemId))!;
        fixture.Activate(UserA);
        var quiz = fixture.Quiz;
        return (quiz, planItemId, await quiz.OpenAsync(launch));
    }

    /// <summary>Marks Known every word still asked, through each summary that has Continue left.</summary>
    private static async Task<NativeQuizState> MarkTheRestKnownAsync(
        NativeQuizPresenter quiz, NativeQuizState state)
    {
        for (var step = 0; step < 200; step++)
        {
            if (state.Phase == NativePhase.Ready)
            {
                state = await quiz.MarkKnownAsync();
                continue;
            }
            Assert.Equal(NativePhase.Summary, state.Phase);
            if (NativeQuizNoWordsLeftTests.NoWordsLeft(state))
                return state;
            state = await quiz.ContinueRoundAsync();
        }
        throw new Xunit.Sdk.XunitException("The quiz never ran out of words.");
    }

    private static async Task AssertCompletedAsync(
        NativeSliceFixture fixture, string planItemId, NativeQuizState done)
    {
        Assert.Null(done.ErrorKey);
        Assert.Equal(NativePhase.Ready, done.Phase);
        Assert.Equal(NativeDestination.TodaysPlan, done.Destination);
        var rows = await fixture.RowsAsync(UserA, planItemId);
        Assert.True(rows.Item.IsCompleted);
        Assert.Equal(ActivitySessionStatus.Completed, rows.Session!.Status);

        fixture.Restart();
        fixture.Activate(UserA);
        var restored = await fixture.RowsAsync(UserA, planItemId);
        Assert.True(restored.Item.IsCompleted);
        Assert.Equal(ActivitySessionStatus.Completed, restored.Session!.Status);
        Assert.True((await fixture.Dashboard.LoadAsync()).Cards.Single(card => card.Id == planItemId).IsCompleted);
    }
}
