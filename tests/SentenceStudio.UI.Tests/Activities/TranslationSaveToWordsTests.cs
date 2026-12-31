using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Data;
using SentenceStudio.Data.Stores;
using SentenceStudio.Shared.Models;
using SentenceStudio.Services;
using Microsoft.EntityFrameworkCore;
using TranslationPage = SentenceStudio.WebUI.Pages.Translation;

namespace SentenceStudio.UI.Tests.Activities;

/// <summary>
/// Save to words on the web Translate page. A save that is still writing when the learner moves
/// to another sentence and grades it must not mark that other grade as saved: the page's button
/// and the stored sentences have to agree.
/// </summary>
public sealed class TranslationSaveToWordsTests
{
    private const string SaveButton = "translation-save-to-words";

    [Fact]
    public async Task ASaveThatFinishesAfterTheNextSentenceIsGraded_LeavesThatGradeUnsaved()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var writing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var fixture = await ActivityPageFixture.CreateAsync(services =>
        {
            OpenActivity.Services(services);
            services.AddScoped<IExampleSentenceStore>(sp =>
                new GatedStore(ActivatorUtilities.CreateInstance<SentenceStudio.Data.ExampleSentenceRepository>(sp), writing, gate.Task));
        });
        var (resource, words) = await fixture.SeedResourceAsync(ActivityPageFixture.OwnerA, ("바다", "sea"), ("하늘", "sky"));
        fixture.Ai.Respond = type =>
            type == typeof(TranslationResponse) ? new TranslationResponse
            {
                Sentences =
                [
                    new TranslationDto { SentenceText = "바다가 넓어요.", RecommendedTranslation = "The sea is wide.", TranslationVocabulary = ["바다"] },
                    new TranslationDto { SentenceText = "하늘이 파래요.", RecommendedTranslation = "The sky is blue.", TranslationVocabulary = ["하늘"] },
                ]
            }
            : type == typeof(GradeResponse) ? new GradeResponse
            {
                Accuracy = 95, Fluency = 90, RecommendedTranslation = "추천 문장", VocabularyAnalysis = new List<VocabularyAnalysis>()
            }
            : null;

        var (id, page) = await fixture.Renderer.RenderAsync<TranslationPage>();
        await fixture.Renderer.Dispatcher.InvokeAsync(() =>
        {
            Members.Set(page, "ResourceIdParam", resource.Id);
            Members.Set(page, "FocusVocabularyIdsParam", $"{words[0].Id},{words[1].Id}");
        });
        await fixture.Renderer.InvokeAsync(page, "LoadSentences");
        await fixture.Renderer.InvokeAsync(page, "StartFromIntro");
        Members.Get<List<Challenge>>(page, "sentences").Should().HaveCount(2);

        await GradeAsync(fixture, page, "첫 답");
        SaveOffered(fixture, id).Should().BeTrue("sentence A offers Save to words");

        // Save A, and while its write is pending go to B and grade it.
        var saveA = fixture.Renderer.ClickElementAsync(id, "id", SaveButton);
        await Task.WhenAny(writing.Task, saveA, Task.Delay(TimeSpan.FromSeconds(20)));
        writing.Task.IsCompleted.Should().BeTrue("saving A reaches the store and waits there");
        await fixture.Renderer.InvokeAsync(page, "NextSentence");
        await fixture.Renderer.InvokeAsync(page, "StateHasChanged");   // an event handler would render
        await GradeAsync(fixture, page, "둘째 답");
        gate.SetResult();
        await saveA;

        fixture.Renderer.RenderedText(id).Should().NotContain("Saved to words", "B's grade was never saved");
        SaveOffered(fixture, id).Should().BeTrue("B can still be saved");
        (await StoredAsync(fixture, words[0].Id)).Should().Equal("첫 답");
        (await StoredAsync(fixture, words[1].Id)).Should().BeEmpty();

        // B's own save then lands on B's word, and only then does the page say so.
        await fixture.Renderer.ClickElementAsync(id, "id", SaveButton);
        fixture.Renderer.RenderedText(id).Should().Contain("Saved to words");
        (await StoredAsync(fixture, words[1].Id)).Should().Equal("둘째 답");
        fixture.Renderer.Unhandled.Should().BeEmpty();
    }

    /// <summary>The button is rendered and not off.</summary>
    private static bool SaveOffered(ActivityPageFixture fixture, int id) =>
        fixture.Renderer.TryGetAttribute(id, "id", SaveButton, "aria-disabled", out var disabled)
        && disabled is null;

    private static async Task GradeAsync(ActivityPageFixture fixture, TranslationPage page, string answer)
    {
        await fixture.Renderer.Dispatcher.InvokeAsync(() => Members.Set(page, "userInput", answer));
        await fixture.Renderer.InvokeAsync(page, "GradeMe");
        await fixture.Renderer.InvokeAsync(page, "StateHasChanged");   // an event handler would render
    }

    private static async Task<List<string>> StoredAsync(ActivityPageFixture fixture, string wordId)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.ExampleSentences.Where(s => s.VocabularyWordId == wordId)
            .Select(s => s.TargetSentence!).ToListAsync();
    }

    /// <summary>The real store, with the first write held until the test lets it go.</summary>
    private sealed class GatedStore(IExampleSentenceStore inner, TaskCompletionSource writing, Task gate) : IExampleSentenceStore
    {
        public Task<List<ExampleSentence>> GetByVocabularyWordIdAsync(string id) => inner.GetByVocabularyWordIdAsync(id);

        public async Task<ExampleSentence> CreateAsync(ExampleSentence sentence)
        {
            if (writing.TrySetResult())
                await gate;
            return await inner.CreateAsync(sentence);
        }

        public Task<ExampleSentence> UpdateAsync(ExampleSentence sentence) => inner.UpdateAsync(sentence);
        public Task<ExampleSentence> SetCoreAsync(string id, bool isCore) => inner.SetCoreAsync(id, isCore);
        public Task DeleteAsync(string id) => inner.DeleteAsync(id);
        public Task<IReadOnlyList<VocabQuizSentenceHint>> GetQuizHintsForWordsAsync(string userId,
            IEnumerable<string>? vocabularyWordIds, string? targetCefrLevel, int maxHintsPerWord = 3, CancellationToken ct = default) =>
            inner.GetQuizHintsForWordsAsync(userId, vocabularyWordIds, targetCefrLevel, maxHintsPerWord, ct);
        public Task<VocabQuizSentenceHint?> SaveGeneratedQuizHintAsync(string userId, ExampleSentence suggestion, CancellationToken ct = default) =>
            inner.SaveGeneratedQuizHintAsync(userId, suggestion, ct);
    }
}
