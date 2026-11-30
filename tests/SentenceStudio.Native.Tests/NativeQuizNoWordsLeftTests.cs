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
        Assert.Equal(SentenceStudio.Shared.Models.ActivitySessionStatus.Completed, rows.Session!.Status);

        fixture.Restart();
        fixture.Activate(UserA);
        var restored = await fixture.RowsAsync(UserA, planItemId);
        Assert.True(restored.Item.IsCompleted);
        Assert.Equal(SentenceStudio.Shared.Models.ActivitySessionStatus.Completed, restored.Session!.Status);
        Assert.True((await fixture.Dashboard.LoadAsync()).Cards.Single(card => card.Id == planItemId).IsCompleted);
    }
}
