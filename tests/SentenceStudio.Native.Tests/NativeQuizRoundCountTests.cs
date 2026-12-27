using SentenceStudio.Native;

namespace SentenceStudio.Native.Tests;

/// <summary>
/// Issue 920: the round's "N / M" counter keeps its total for the whole round and counts up
/// one per question, even when a word marked Known or mastered leaves the round.
/// </summary>
public sealed class NativeQuizRoundCountTests
{
    private const string UserA = NativeSliceFixture.UserA;

    [Fact]
    public async Task RoundCount_KeepsItsTotal_AndCountsUp_WhenAWordLeavesTheRound()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(UserA);
        var planItemId = await fixture.GenerateQuizPlanAsync(UserA);
        var launch = (await fixture.Dashboard.SelectAssignedQuizAsync(planItemId))!;
        fixture.Activate(UserA);
        var quiz = fixture.Quiz;

        var first = await quiz.OpenAsync(launch);
        Assert.Equal(NativePhase.Ready, first.Phase);
        Assert.Equal(1, first.CurrentTurn);
        var total = first.TurnsInRound;
        Assert.True(total >= 3, $"The seeded round has {total} words; the test needs three.");

        // Marked Known before answering: the word leaves the round.
        var second = await quiz.MarkKnownAsync();
        Assert.Equal(NativePhase.Ready, second.Phase);
        Assert.Equal(2, second.CurrentTurn);
        Assert.Equal(total, second.TurnsInRound);

        // Answered and marked Known: it leaves too.
        await quiz.AnswerAsync(second.Choices[0].Text);
        var third = await quiz.MarkKnownAsync();
        Assert.Equal(NativePhase.Ready, third.Phase);
        Assert.Equal(3, third.CurrentTurn);
        Assert.Equal(total, third.TurnsInRound);

        // An ordinary answer moves on by one as well.
        await quiz.AnswerAsync(third.Choices[0].Text);
        var fourth = await quiz.NextAsync();
        Assert.Equal(4, fourth.CurrentTurn);
        Assert.Equal(total, fourth.TurnsInRound);
    }
}
