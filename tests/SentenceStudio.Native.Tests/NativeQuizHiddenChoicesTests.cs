using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Contracts.Profiles;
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
    public async Task AudioChoices_HiddenRefusePlayback_ShownPlayTarget_FeedbackWritesTargetAndKeepsPlay()
    {
        // Native prompt with playable answer audio: once shown, the tiles are letters with Play,
        // as before this setting (AF-Q03); after the grade the target answer is written, the
        // correct letter is marked and every option can still be played.
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA);
        fixture.QuizPreferences.DisplayDirection = "NativeToTarget";
        fixture.QuizPreferences.UseTextPrompt = true;
        fixture.QuizPreferences.UseAudioPrompt = true;
        fixture.QuizPreferences.AutoPlayVocabAudio = false;
        fixture.QuizPreferences.HideChoicesUntilRevealed = true;
        fixture.Media.AudioAvailable = true;
        var planId = await fixture.GenerateQuizPlanAsync(NativeSliceFixture.UserA);
        using var quiz = fixture.Quiz;
        var question = await quiz.OpenAsync(
            (await fixture.Dashboard.SelectAssignedQuizAsync(planId))!).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal("MultipleChoice", question.Mode);
        Assert.True(question.ChoicesHidden);
        Assert.True(question.CanPlayAnswerAudio);
        var playedBefore = fixture.Media.Played.Count;
        var refused = await quiz.PlayAnswerChoiceAsync(0, question.TurnId!);
        Assert.True(refused.ChoicesHidden);
        Assert.Empty(refused.HeardAnswerChoiceIndices);
        Assert.Equal(playedBefore, fixture.Media.Played.Count);

        var shown = quiz.RevealChoices();
        Assert.False(shown.ChoicesHidden);
        Assert.True(shown.CanPlayAnswerAudio);
        var played = await quiz.PlayAnswerChoiceAsync(1, shown.TurnId!);
        Assert.Equal(1, Assert.Single(played.HeardAnswerChoiceIndices));
        Assert.Equal(shown.Choices[1].Text, fixture.Media.Played[^1].Text);
        Assert.Null(played.SelectedAnswer);

        var feedback = await quiz.AnswerAsync(shown.Choices[0].Text);
        Assert.Equal(NativePhase.Feedback, feedback.Phase);
        Assert.False(feedback.ChoicesHidden);
        Assert.True(feedback.CanPlayAnswerAudio);
        Assert.False(string.IsNullOrWhiteSpace(feedback.CorrectAnswerAfterGrading));
        Assert.Contains(shown.Choices, choice => choice.Text == feedback.CorrectAnswerAfterGrading);
        Assert.Equal(feedback.AnswerWasCorrect == true,
            shown.Choices[0].Text == feedback.CorrectAnswerAfterGrading);
        var replayed = await quiz.PlayAnswerChoiceAsync(0, feedback.TurnId!);
        Assert.Equal(NativePhase.Feedback, replayed.Phase);
        Assert.Equal(shown.Choices[0].Text, fixture.Media.Played[^1].Text);
    }

    [Fact]
    public async Task Setting_IsSavedAndReadBack_OffByDefault()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedProfileAsync(NativeSliceFixture.UserA);
        fixture.Activate(NativeSliceFixture.UserA);
        var settings = fixture.Provider.GetRequiredService<NativeQuizSettings>();
        var first = settings.Read(NativeSliceFixture.UserA)!;
        Assert.False(first.HideChoicesUntilRevealed);

        Assert.True(await fixture.StudySettings.SetAsync(
            NativeSliceFixture.UserA, null, LearnerSettings.QuizChoicesHidden, LearnerSettings.Yes));
        Assert.True(settings.Read(NativeSliceFixture.UserA)!.HideChoicesUntilRevealed);

        fixture.Restart();
        fixture.Activate(NativeSliceFixture.UserA);
        Assert.True(fixture.Provider.GetRequiredService<NativeQuizSettings>()
            .Read(NativeSliceFixture.UserA)!.HideChoicesUntilRevealed);
    }

    [Fact]
    public async Task HiddenChoices_CarryTheRevealDelay_AndAStaleTurnIsRefused()
    {
        var (fixture, quiz, question) = await OpenAsync(hideChoices: true);
        using var _ = fixture;
        using var __ = quiz;
        Assert.True(question.ChoicesHidden);
        Assert.Equal(0, question.ChoicesRevealDelayMs);

        fixture.QuizPreferences.HideChoicesRevealDelayMs = 5000;
        var answeredFirst = quiz.RevealChoices(question.TurnId);
        Assert.False(answeredFirst.ChoicesHidden);
        var feedback = await quiz.AnswerAsync(answeredFirst.Choices[0].Text);
        var next = await quiz.NextAsync(feedback.TurnId!);
        Assert.True(next.ChoicesHidden);
        Assert.Equal(5000, next.ChoicesRevealDelayMs);

        var stale = quiz.RevealChoices(question.TurnId);
        Assert.True(stale.ChoicesHidden);
        Assert.Equal(next.TurnId, stale.TurnId);

        var timed = quiz.RevealChoices(next.TurnId);
        Assert.False(timed.ChoicesHidden);
        Assert.Equal(0, timed.ChoicesRevealDelayMs);
    }

    [Fact]
    public async Task RevealDelay_IsSavedReadBackAndValidated()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedProfileAsync(NativeSliceFixture.UserA);
        fixture.Activate(NativeSliceFixture.UserA);
        var settings = fixture.Provider.GetRequiredService<NativeQuizSettings>();
        var first = settings.Read(NativeSliceFixture.UserA)!;
        Assert.Equal(0, first.HideChoicesRevealDelayMs);

        Assert.True(await fixture.StudySettings.SetAsync(
            NativeSliceFixture.UserA, null, LearnerSettings.QuizChoicesHidden, LearnerSettings.Yes));
        Assert.True(await fixture.StudySettings.SetAsync(
            NativeSliceFixture.UserA, null, LearnerSettings.QuizChoicesRevealMs, "3000"));
        Assert.Equal(3000, settings.Read(NativeSliceFixture.UserA)!.HideChoicesRevealDelayMs);

        Assert.False(await fixture.StudySettings.SetAsync(
            NativeSliceFixture.UserA, null, LearnerSettings.QuizChoicesRevealMs, "1234"));
        Assert.Equal(3000, settings.Read(NativeSliceFixture.UserA)!.HideChoicesRevealDelayMs);

        fixture.Restart();
        fixture.Activate(NativeSliceFixture.UserA);
        Assert.Equal(3000, fixture.Provider.GetRequiredService<NativeQuizSettings>()
            .Read(NativeSliceFixture.UserA)!.HideChoicesRevealDelayMs);
    }
}
