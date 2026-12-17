using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Data;
using SentenceStudio.Native;
using SentenceStudio.Services.DTOs;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Tests;

/// <summary>
/// The Vocab Quiz sample sentence button on a target-language prompt whose word has no stored
/// sentence: one is written by the AI, saved on the word as a suggestion and shown.
/// </summary>
public sealed class NativeQuizSampleSentenceTests
{
    private const string A = NativeSliceFixture.UserA;
    private const string Translation = "A bottle of water, please.";

    private static GeneratedExampleSentencesDto Reply(string target = " 물 한 병 주세요. ") => new()
    {
        Sentences = [new() { TargetSentence = target, NativeSentence = Translation, DifficultyLevel = 1 }]
    };

    private static async Task<(NativeQuizPresenter Quiz, NativeQuizState Question)> OpenAsync(
        NativeSliceFixture fixture)
    {
        await fixture.SeedAsync(A);
        var itemId = await fixture.GenerateQuizPlanAsync(A);
        var quiz = fixture.Quiz;
        var question = await quiz.OpenAsync(
            (await fixture.Dashboard.SelectAssignedQuizAsync(itemId))!);
        Assert.Equal(NativePhase.Ready, question.Phase);
        return (quiz, question);
    }

    [Fact]
    public async Task WordWithoutSentences_AFailureAsksAgain_ThenOneIsWrittenSavedAndShown()
    {
        using var fixture = new NativeSliceFixture(resourceAiEnabled: true);
        var (quiz, question) = await OpenAsync(fixture);
        using var _ = quiz;
        Assert.True(question.Prompt!.IsTargetLanguagePrompt);
        // Offered although the word has no stored sentence.
        Assert.True(question.CanShowSentenceHints);
        Assert.False(question.SentenceHintWriting);

        // The AI returns nothing: the request is shown as failed, the question stays.
        fixture.ResourceAi.ExampleResponse = null;
        var asked = quiz.ToggleSentenceHints();
        Assert.True(asked.SentenceHintWriting);
        Assert.Empty(asked.SentenceHints);
        var failed = await quiz.WriteSentenceHintAsync(asked.TurnId!);
        Assert.Equal(NativePhase.Ready, failed.Phase);
        Assert.False(failed.SentenceHintWriting);
        Assert.True(failed.SentenceHintFailed);
        Assert.Null(failed.ErrorKey);

        fixture.ResourceAi.ExampleResponse = Reply();
        var again = quiz.ToggleSentenceHints();
        Assert.True(again.SentenceHintWriting);
        Assert.False(again.SentenceHintFailed);
        var shown = await quiz.WriteSentenceHintAsync(again.TurnId!);
        Assert.False(shown.SentenceHintWriting);
        Assert.False(shown.SentenceHintFailed);
        Assert.True(shown.SentenceHintsExpanded);
        var hint = Assert.Single(shown.SentenceHints);
        Assert.Equal("물 한 병 주세요.", hint.TargetSentence);
        Assert.Equal(A, fixture.ResourceAi.LastOwner);
        // The translation would give the answer away: it is saved, never put in the state.
        Assert.DoesNotContain(Translation, hint.ToString());
        Assert.DoesNotContain(Translation, shown.Prompt!.ToString());

        using (var scope = fixture.Scope())
        {
            var row = await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
                .ExampleSentences.AsNoTracking().SingleAsync(s => s.Id == hint.ExampleSentenceId);
            Assert.Equal(
                (A, ExampleSentenceStatus.Suggested, ExampleSentenceSource.AiGenerated, Translation),
                (row.UserProfileId, row.Status, row.Source, row.NativeSentence));
            Assert.False(row.IsCore);
        }

        // Now a stored sentence: the button hides and shows it without asking the AI again.
        fixture.ResourceAi.ExampleResponse = Reply("다른 문장");
        var hidden = quiz.ToggleSentenceHints();
        Assert.False(hidden.SentenceHintsExpanded);
        Assert.False(hidden.SentenceHintWriting);
        var back = quiz.ToggleSentenceHints();
        Assert.Equal("물 한 병 주세요.", Assert.Single(back.SentenceHints).TargetSentence);
    }

    [Fact]
    public async Task AnsweringIsNotBlockedWhileWriting_AndALateSentenceIsKeptNotShown()
    {
        using var fixture = new NativeSliceFixture(resourceAiEnabled: true);
        var (quiz, question) = await OpenAsync(fixture);
        using var _ = quiz;
        fixture.ResourceAi.ExampleResponse = Reply();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.ResourceAi.ExampleGate = gate;

        var asked = quiz.ToggleSentenceHints();
        Assert.True(asked.SentenceHintWriting);
        var writing = quiz.WriteSentenceHintAsync(asked.TurnId!);
        // A second request for the same question changes nothing and starts nothing.
        Assert.True(quiz.ToggleSentenceHints().SentenceHintWriting);
        Assert.True((await quiz.WriteSentenceHintAsync(asked.TurnId!)).SentenceHintWriting);
        Assert.False(writing.IsCompleted);

        // The learner answers and moves on while the sentence is still being written.
        var feedback = await quiz.AnswerAsync(question.Choices[0].Text);
        Assert.Equal(NativePhase.Feedback, feedback.Phase);
        Assert.True(feedback.SentenceHintWriting);
        var next = await quiz.NextAsync();
        Assert.NotEqual(asked.TurnId, next.TurnId);
        Assert.False(next.SentenceHintWriting);

        gate.SetResult();
        var late = await writing;
        Assert.Equal(next.TurnId, late.TurnId);
        Assert.False(late.SentenceHintWriting);
        Assert.False(late.SentenceHintFailed);
        Assert.False(late.SentenceHintsExpanded);
        Assert.Empty(late.SentenceHints);

        using var scope = fixture.Scope();
        var saved = await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
            .ExampleSentences.AsNoTracking().SingleAsync();
        Assert.Equal((A, ExampleSentenceStatus.Suggested), (saved.UserProfileId, saved.Status));
    }

    [Fact]
    public async Task StoredSentencesTheQuizDidNotLoad_AreShown_AndNoneIsWrittenOnTop()
    {
        using var fixture = new NativeSliceFixture(resourceAiEnabled: true);
        var (quiz, question) = await OpenAsync(fixture);
        using var _ = quiz;
        fixture.ResourceAi.ExampleResponse = Reply();
        // Kept on every word after the quiz read its sentences (as when that read failed).
        using (var scope = fixture.Scope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var wordIds = await db.VocabularyWords.AsNoTracking()
                .Where(word => word.UserProfileId == A).Select(word => word.Id).ToListAsync();
            foreach (var wordId in wordIds)
                db.ExampleSentences.Add(new ExampleSentence
                {
                    VocabularyWordId = wordId,
                    UserProfileId = A,
                    TargetSentence = "kept by the learner",
                    Status = ExampleSentenceStatus.Curated,
                    CreatedAt = DateTime.UtcNow,
                    UpdatedAt = DateTime.UtcNow
                });
            await db.SaveChangesAsync();
        }

        var asked = quiz.ToggleSentenceHints();
        Assert.True(asked.SentenceHintWriting);
        var shown = await quiz.WriteSentenceHintAsync(asked.TurnId!);

        Assert.Equal("kept by the learner", Assert.Single(shown.SentenceHints).TargetSentence);
        Assert.Null(fixture.ResourceAi.LastOwner);
        using var check = fixture.Scope();
        Assert.Empty(await check.ServiceProvider.GetRequiredService<ApplicationDbContext>()
            .ExampleSentences.AsNoTracking()
            .Where(sentence => sentence.Status == ExampleSentenceStatus.Suggested).ToListAsync());
    }

    [Fact]
    public async Task NativeLanguagePrompt_OffersNoSampleSentence()
    {
        using var fixture = new NativeSliceFixture(resourceAiEnabled: true);
        fixture.QuizPreferences.DisplayDirection = "NativeToTarget";
        var (quiz, question) = await OpenAsync(fixture);
        using var _ = quiz;
        Assert.False(question.Prompt!.IsTargetLanguagePrompt);
        Assert.False(question.CanShowSentenceHints);

        var refused = quiz.ToggleSentenceHints();
        Assert.False(refused.SentenceHintWriting);
        Assert.Equal(question.TurnId, (await quiz.WriteSentenceHintAsync(question.TurnId!)).TurnId);
        using var scope = fixture.Scope();
        Assert.Empty(await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
            .ExampleSentences.AsNoTracking().ToListAsync());
    }
}
