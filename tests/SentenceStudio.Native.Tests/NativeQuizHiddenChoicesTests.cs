using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Native;

namespace SentenceStudio.Native.Tests;

/// <summary>
/// Issue 757: with Hide answer choices on, a multiple-choice question opens with its options
/// hidden; the learner recalls the answer, then shows them. Off by default.
/// </summary>
public sealed class NativeQuizHiddenChoicesTests
{
    private static async Task<(NativeSliceFixture Fixture, NativeQuizPresenter Quiz, NativeQuizState Question)>
        OpenAsync(bool hideChoices)
    {
        var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA);
        fixture.QuizPreferences.UseTextPrompt = true;
        fixture.QuizPreferences.UseAudioPrompt = false;
        fixture.QuizPreferences.AutoPlayVocabAudio = false;
        fixture.QuizPreferences.HideChoicesUntilRevealed = hideChoices;
        var planId = await fixture.GenerateQuizPlanAsync(NativeSliceFixture.UserA);
        var quiz = fixture.Quiz;
        var launch = await fixture.Dashboard.SelectAssignedQuizAsync(planId);
        var question = await quiz.OpenAsync(launch!).WaitAsync(TimeSpan.FromSeconds(10));
        return (fixture, quiz, question);
    }

    [Fact]
    public async Task HiddenChoices_CannotBePickedUntilShown()
    {
        var (fixture, quiz, question) = await OpenAsync(hideChoices: true);
        using var _ = fixture;
        using var __ = quiz;

        Assert.Equal(NativePhase.Ready, question.Phase);
        Assert.Equal("MultipleChoice", question.Mode);
        Assert.True(question.ChoicesHidden);

        var refused = await quiz.AnswerAsync(question.Choices[0].Text);
        Assert.Equal(NativePhase.Ready, refused.Phase);
        Assert.Null(refused.AnswerWasCorrect);
        Assert.True(refused.ChoicesHidden);

        var shown = quiz.RevealChoices();
        Assert.False(shown.ChoicesHidden);
        Assert.Equal(question.Choices, shown.Choices);
        Assert.Equal(question.TurnId, shown.TurnId);

        var answered = await quiz.AnswerAsync(shown.Choices[0].Text);
        Assert.Equal(NativePhase.Feedback, answered.Phase);
        Assert.NotNull(answered.AnswerWasCorrect);
        Assert.False(answered.ChoicesHidden);
    }

    [Fact]
    public async Task TheNextQuestion_StartsHiddenAgain()
    {
        var (fixture, quiz, question) = await OpenAsync(hideChoices: true);
        using var _ = fixture;
        using var __ = quiz;

        var shown = quiz.RevealChoices();
        var answered = await quiz.AnswerAsync(shown.Choices[0].Text);
        var next = await quiz.NextAsync(answered.TurnId!);

        Assert.Equal(NativePhase.Ready, next.Phase);
        Assert.NotEqual(question.TurnId, next.TurnId);
        Assert.Equal(next.Mode == "MultipleChoice" && !next.Choices.IsDefaultOrEmpty,
            next.ChoicesHidden);
    }

    [Fact]
    public async Task SettingOff_ShowsChoicesAtOnce_AndRevealIsRefused()
    {
        var (fixture, quiz, question) = await OpenAsync(hideChoices: false);
        using var _ = fixture;
        using var __ = quiz;

        Assert.Equal("MultipleChoice", question.Mode);
        Assert.False(question.ChoicesHidden);
        var refused = quiz.RevealChoices();
        Assert.Equal(NativeText.QuizUnavailable, refused.ErrorKey);
        Assert.False(refused.ChoicesHidden);
        Assert.Equal(question.TurnId, refused.TurnId);

        var answered = await quiz.AnswerAsync(question.Choices[0].Text);
        Assert.Equal(NativePhase.Feedback, answered.Phase);
    }

    [Fact]
    public void Setting_IsSavedAndReadBack_OffByDefault()
    {
        using var fixture = new NativeSliceFixture();
        fixture.Activate(NativeSliceFixture.UserA);
        var settings = fixture.Provider.GetRequiredService<NativeQuizSettings>();
        var first = settings.Read(NativeSliceFixture.UserA)!;
        Assert.False(first.HideChoicesUntilRevealed);

        var saved = settings.Save(NativeSliceFixture.UserA, first with { HideChoicesUntilRevealed = true });
        Assert.NotNull(saved);
        Assert.Null(saved.ErrorKey);
        Assert.True(saved.HideChoicesUntilRevealed);

        fixture.Restart();
        fixture.Activate(NativeSliceFixture.UserA);
        Assert.True(fixture.Provider.GetRequiredService<NativeQuizSettings>()
            .Read(NativeSliceFixture.UserA)!.HideChoicesUntilRevealed);
    }
}
