using SentenceStudio.Shared.Models;
using SentenceStudio.Shared.Services;

namespace SentenceStudio.Native.Tests;

/// <summary>A round from its first question to its summary: the marks, what was answered wrong, and what waits for Next.</summary>
public sealed class NativeQuizRoundSummaryTests
{
    private const string UserA = NativeSliceFixture.UserA;

    private static string Meaning(NativeQuizState state) => state.Prompt!.PromptText!.Replace("target-", "native-");

    private static string WrongChoice(NativeQuizState state) => state.Choices.First(choice => choice.Text != Meaning(state)).Text;

    private static async Task<(NativeQuizLaunch Launch, string PlanId)> LaunchAsync(NativeSliceFixture fixture)
    {
        await fixture.SeedAsync(UserA);
        var planId = await fixture.GenerateQuizPlanAsync(UserA);
        fixture.QuizPreferences.DisplayDirection = "TargetToNative";
        return ((await fixture.Dashboard.SelectAssignedQuizAsync(planId))!, planId);
    }

    [Fact]
    public async Task ARoundLeftHalfwayAndResumed_EndsInACorrectSummary()
    {
        using var fixture = new NativeSliceFixture();
        var (launch, _) = await LaunchAsync(fixture);
        var quiz = fixture.Quiz;
        var state = await quiz.OpenAsync(launch);
        Assert.Equal([VocabQuizMark.Current, VocabQuizMark.Ahead, VocabQuizMark.Ahead, VocabQuizMark.Ahead], state.Marks.AsEnumerable());
        Assert.All(state.Choices, choice => Assert.Null(choice.Other));

        var (missed, chosen) = (state.Prompt!.PromptText!, WrongChoice(state));
        state = await quiz.AnswerAsync(chosen);
        Assert.Equal(VocabQuizMark.Wrong, state.Marks[0]);
        Assert.Equal(missed, state.Choices.Single(choice => choice.Text == state.CorrectAnswerAfterGrading).Other);
        Assert.All(state.Choices, choice => Assert.NotNull(choice.Other));
        state = await quiz.NextAsync();
        await quiz.AnswerAsync(Meaning(state));
        await quiz.NextAsync();
        await quiz.BackAsync();

        fixture.Restart();
        fixture.Activate(UserA);
        quiz = fixture.Quiz;
        state = await quiz.OpenAsync(launch);
        Assert.Equal((NativePhase.ResumeChoice, new NativeQuizPickUp(3, 4, 0)), (state.Phase, state.PickUp));
        state = await quiz.ResumeAsync();
        Assert.Equal([VocabQuizMark.Wrong, VocabQuizMark.Right, VocabQuizMark.Current, VocabQuizMark.Ahead], state.Marks.AsEnumerable());
        for (var i = 0; i < 2; i++)
        {
            await quiz.AnswerAsync(Meaning(state));
            state = await quiz.NextAsync();
        }

        Assert.Equal(NativePhase.Summary, state.Phase);
        var word = Assert.Single(state.Words, word => word.Missed);
        Assert.Equal((missed, new VocabQuizWrongAnswer(chosen, false)), (word.Word, word.Wrong));
        // Finishing a quiz from the plan finishes a step, so its misses are tomorrow's.
        Assert.True(state.MissesComeBack);
        Assert.Equal(4, await fixture.AttemptCountAsync(UserA));

        // The next round begins without them.
        state = await quiz.ContinueRoundAsync();
        Assert.Equal(4, state.Marks.Count(mark => mark is VocabQuizMark.Current or VocabQuizMark.Ahead));
    }

    [Fact]
    public async Task AWrongChoiceWaits_AndARightOneMovesOn()
    {
        using var fixture = new NativeSliceFixture();
        var (launch, _) = await LaunchAsync(fixture);
        fixture.QuizPreferences.AutoAdvanceDuration = 1000;
        var quiz = fixture.Quiz;
        var state = await quiz.OpenAsync(launch);

        state = await quiz.AnswerAsync(WrongChoice(state));
        Assert.True(state.WaitsForNext);
        Assert.Null(state.FeedbackStartedAt);
        Assert.Equal(state.TurnId, (await quiz.AutoAdvanceAsync()).TurnId);
        Assert.Equal(0, await fixture.AttemptCountAsync(UserA));

        state = await quiz.NextAsync();
        Assert.Equal(1, await fixture.AttemptCountAsync(UserA));
        state = await quiz.AnswerAsync(Meaning(state));
        Assert.False(state.WaitsForNext);
        Assert.NotNull(state.FeedbackStartedAt);
        Assert.Equal(3, (await quiz.AutoAdvanceAsync()).CurrentTurn);
    }

    [Fact]
    public async Task AWordThatWasOnlyHeard_IsShownOnceItIsAnswered()
    {
        using var fixture = new NativeSliceFixture();
        var (launch, _) = await LaunchAsync(fixture);
        fixture.QuizPreferences.UseAudioPrompt = true;
        fixture.QuizPreferences.UseTextPrompt = false;
        fixture.Media.AudioAvailable = true;
        var quiz = fixture.Quiz;
        var state = await quiz.OpenAsync(launch);
        Assert.Equal((false, null), (state.Prompt!.ShowWrittenPrompt, state.Asked));
        await quiz.PlayPromptAsync();
        state = await quiz.AnswerAsync(state.Choices[0].Text);
        Assert.Equal(state.Choices.Single(choice => choice.Text == state.CorrectAnswerAfterGrading).Other, state.Asked);
        // It can be heard again under its answer, which stays as it is.
        var heard = await quiz.PlayPromptAsync();
        Assert.Equal((NativePhase.Feedback, null, state.AnswerWasCorrect), (heard.Phase, heard.ErrorKey, heard.AnswerWasCorrect));
    }

    [Fact]
    public async Task IWasCorrect_TakesTheWordOffTheMissedOnes()
    {
        using var fixture = new NativeSliceFixture();
        var (launch, _) = await LaunchAsync(fixture);
        var quiz = fixture.Quiz;
        var state = await quiz.OpenAsync(launch);
        await quiz.AnswerAsync(WrongChoice(state));
        state = await quiz.OverrideAsCorrectAsync();
        Assert.Equal(VocabQuizMark.Right, state.Marks[0]);
        Assert.False(state.WaitsForNext);
    }
}
