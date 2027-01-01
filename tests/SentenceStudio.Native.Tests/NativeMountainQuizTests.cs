using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Data;
using SentenceStudio.Services.Progress;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Tests;

/// <summary>The quizzes the mountain starts: words named by their IDs, outside the plan.</summary>
public sealed class NativeMountainQuizTests
{
    private const string Owner = NativeSliceFixture.UserA;

    [Fact]
    public async Task Practice_it_asks_one_new_word_three_times_to_choose_and_three_times_to_type_one_question_a_round()
    {
        using var fixture = new NativeSliceFixture(productionAdapters: true);
        await fixture.SeedAsync(Owner);
        fixture.Activate(Owner);
        var word = fixture.WordId(Owner, 1);
        var launch = await fixture.Provider.GetRequiredService<NativeQuizLaunchService>()
            .CreateChooseOwnAsync(Owner, [], skillId: null, focusVocabularyIds: [word]);
        Assert.NotNull(launch);
        Assert.Equal(string.Empty, launch.PlanItemId);

        using var quiz = fixture.Quiz;
        var state = await quiz.OpenAsync(launch);
        var asked = new List<string>();
        var rounds = 0;
        for (var step = 0; step < 40 && !(state.Phase == NativePhase.Summary && asked.Count >= 6); step++)
        {
            if (state.Phase == NativePhase.Ready)
            {
                Assert.Equal(word, state.Prompt!.WordId);
                Assert.Equal(1, state.TurnsInRound);
                asked.Add(state.Mode!);
                var (target, native) = ($"target-{Owner}-1", $"native-{Owner}-1");
                var answer = state.Mode == "Text" ? state.Prompt.IsTargetLanguagePrompt ? native : target
                    : state.Choices.Single(choice => choice.Text == target || choice.Text == native).Text;
                state = await quiz.AnswerAsync(answer);
                Assert.True(state.AnswerWasCorrect);
                state = await quiz.NextAsync();
            }
            else
            {
                Assert.Equal(NativePhase.Summary, state.Phase);
                rounds = state.RoundsCompleted;
                state = await quiz.ContinueRoundAsync();
            }
        }

        Assert.Equal(["MultipleChoice", "MultipleChoice", "MultipleChoice", "Text", "Text", "Text"], asked);
        Assert.Equal(5, rounds);
        Assert.Equal(6, state.RoundsCompleted);
        Assert.Equal(6, await fixture.TotalAttemptsAsync(Owner, word));
        await AssertNoPlanAsync(fixture);
    }

    [Fact]
    public async Task Old_ones_are_asked_without_a_plan_and_one_without_a_meaning_is_left_out()
    {
        using var fixture = new NativeSliceFixture(productionAdapters: true);
        await fixture.SeedAsync(Owner, wordCount: 14);
        await fixture.SeedAsync(NativeSliceFixture.UserB);
        using (var scope = fixture.Scope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            for (var at = 0; at < 13; at++)
                db.VocabularyProgresses.Add(new VocabularyProgress
                {
                    UserId = Owner, VocabularyWordId = fixture.WordId(Owner, at), TotalAttempts = 1, MasteryScore = 0.1f,
                    LastPracticedAt = new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc).AddDays(at),
                });
            (await db.VocabularyWords.SingleAsync(row => row.Id == fixture.WordId(Owner, 0))).NativeLanguageTerm = " ";
            await db.SaveChangesAsync();
        }
        fixture.Activate(Owner);
        var words = await new MountainWordRepository(fixture.Provider,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<MountainWordRepository>.Instance).GetMountainWordsAsync(Owner);

        var old = MountainPractice.OldOnes(words);

        Assert.Equal(Enumerable.Range(1, 10).Select(at => fixture.WordId(Owner, at)), old);
        var launcher = fixture.Provider.GetRequiredService<NativeQuizLaunchService>();
        Assert.Null(await launcher.CreateChooseOwnAsync(NativeSliceFixture.UserB, [], null, focusVocabularyIds: old));
        var launch = await launcher.CreateChooseOwnAsync(Owner, [], null, focusVocabularyIds: old);
        Assert.NotNull(launch);
        using var quiz = fixture.Quiz;
        var state = await quiz.OpenAsync(launch);
        Assert.Equal((NativePhase.Ready, 10), (state.Phase, state.TurnsInRound));
        Assert.Contains(state.Prompt!.WordId, old);
        await quiz.AnswerAsync(state.Choices[0].Text);
        await AssertNoPlanAsync(fixture);
    }

    /// <summary>The time is kept under a row of its own, as for every quiz outside the plan; no plan item is made or touched.</summary>
    private static async Task AssertNoPlanAsync(NativeSliceFixture fixture)
    {
        using var scope = fixture.Scope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Empty(await db.Set<DailyPlan>().AsNoTracking().Where(row => row.UserProfileId == Owner).ToListAsync());
        var row = Assert.Single(await db.DailyPlanCompletions.AsNoTracking().Where(row => row.UserProfileId == Owner).ToListAsync());
        Assert.StartsWith("adhoc-", row.PlanItemId);
    }
}
