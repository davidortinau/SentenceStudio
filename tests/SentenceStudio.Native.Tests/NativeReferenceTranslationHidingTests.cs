using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Native.Features.Vocabulary;
using SentenceStudio.Services.DTOs;

namespace SentenceStudio.Native.Tests;

/// <summary>
/// Issue 848: with "hide reference sentence translations" on, a sentence the learner adds or
/// keeps from the suggestions shows its translation at once, as the web's
/// ReferenceSentencesSection does (AddManualAsync and KeepAsync add it to revealedIds); the
/// sentences already there stay hidden, and editing one does not reveal it.
/// </summary>
public sealed class NativeReferenceTranslationHidingTests
{
    private const string A = NativeSliceFixture.UserA;

    [Fact]
    public async Task AddedAndKeptSentences_ShowTheirTranslation_OthersStayHidden()
    {
        using var fixture = new NativeSliceFixture(resourceAiEnabled: true);
        await fixture.SeedAsync(A);
        fixture.Activate(A);
        fixture.QuizPreferences.HideReferenceTranslationsUntilTapped = true;
        fixture.ResourceAi.ExampleResponse = new GeneratedExampleSentencesDto
        {
            Sentences = [new() { TargetSentence = "물 한 병 주세요.", NativeSentence = "A bottle of water, please." }]
        };
        using var browser = Create(fixture);
        Assert.True(await browser.OpenAsync(A));
        await browser.OpenWordAsync(fixture.WordId(A, 0));

        browser.ChangeNewExample(VocabularyExampleField.Target, "병을 열어요.");
        browser.ChangeNewExample(VocabularyExampleField.Native, "I open the bottle.");
        await browser.AddExampleAsync();
        var added = Assert.Single(browser.EditState.Examples!.Sentences).Id;
        Assert.False(browser.EditState.Examples!.IsTranslationHidden(added));

        // On the next open it is hidden like any other sentence.
        browser.CloseWord();
        await VocabularyBrowserTests.UntilAsync(
            () => !browser.ListState.Loading, "the list's reload after Close");
        await browser.OpenWordAsync(fixture.WordId(A, 0));
        Assert.True(browser.EditState.Examples!.IsTranslationHidden(added));

        await browser.GenerateExamplesAsync();
        await browser.KeepSuggestionAsync(Assert.Single(browser.EditState.Examples!.Suggestions).Key);
        var examples = browser.EditState.Examples!;
        var kept = Assert.Single(examples.Sentences, sentence => sentence.Id != added).Id;
        Assert.False(examples.IsTranslationHidden(kept));
        Assert.True(examples.IsTranslationHidden(added));

        // Saving an edit of a hidden sentence leaves it hidden (source SaveEditAsync).
        browser.StartEditExample(added);
        browser.ChangeEditedExample(VocabularyExampleField.Native, "I open a bottle.");
        await browser.SaveEditedExampleAsync();
        Assert.True(browser.EditState.Examples!.IsTranslationHidden(added));
        fixture.ResourceAi.ExampleResponse = null;
    }

    private static VocabularyBrowser Create(NativeSliceFixture fixture) =>
        new(fixture.Provider.GetRequiredService<INativeResourceStore>(),
            fixture.UserScope,
            fixture.Preferences, new ScratchQuizMedia(),
            NullLogger<VocabularyBrowser>.Instance, key => key);
}
