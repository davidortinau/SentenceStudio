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

    private static bool NoWordsLeft(NativeQuizState state) =>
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
