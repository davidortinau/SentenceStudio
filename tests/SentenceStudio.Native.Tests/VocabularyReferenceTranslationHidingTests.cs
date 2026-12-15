using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Native.Features.Vocabulary;

namespace SentenceStudio.Native.Tests;

/// <summary>
/// Issue 782 on native: with Hide reference sentence translations on, the word editor shows a
/// button in place of each translation until the learner taps it, and hides it again the next
/// time the word opens. Off by default; the setting is the one the web and MAUI heads store.
/// </summary>
public sealed class VocabularyReferenceTranslationHidingTests
{
    private const string A = NativeSliceFixture.UserA;

    [Fact]
    public void Setting_IsSavedAndReadBack_OffByDefault()
    {
        using var fixture = new NativeSliceFixture();
        fixture.Activate(A);
        var settings = fixture.Provider.GetRequiredService<NativeQuizSettings>();
        Assert.False(settings.Read(A)!.HideReferenceTranslationsUntilTapped);

        var saved = settings.Save(A, settings.Read(A)! with { HideReferenceTranslationsUntilTapped = true });
        Assert.NotNull(saved);
        Assert.Null(saved.ErrorKey);
        Assert.True(saved.HideReferenceTranslationsUntilTapped);
        Assert.True(fixture.QuizPreferences.HideReferenceTranslationsUntilTapped);

        fixture.Restart();
        fixture.Activate(A);
        Assert.True(fixture.Provider.GetRequiredService<NativeQuizSettings>()
            .Read(A)!.HideReferenceTranslationsUntilTapped);
    }

    [Fact]
    public async Task HiddenTranslation_ShowsOnTap_AndHidesAgainWhenTheWordOpensAgain()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(A);
        fixture.Activate(A);
        fixture.QuizPreferences.HideReferenceTranslationsUntilTapped = true;
        using var browser = Create(fixture);
        Assert.True(await browser.OpenAsync(A));
        var wordId = fixture.WordId(A, 0);
        await browser.OpenWordAsync(wordId);
        browser.ChangeNewExample(VocabularyExampleField.Target, "병을 열어요.");
        browser.ChangeNewExample(VocabularyExampleField.Native, "I open the bottle.");
        await browser.AddExampleAsync();
        browser.ChangeNewExample(VocabularyExampleField.Target, "문을 닫아요.");
        browser.ChangeNewExample(VocabularyExampleField.Native, "I close the door.");
        await browser.AddExampleAsync();
        var sentences = browser.EditState.Examples!.Sentences;
        Assert.Equal(2, sentences.Count);

        Assert.All(sentences, s => Assert.True(browser.EditState.Examples!.IsTranslationHidden(s.Id)));
        browser.RevealTranslation(sentences[0].Id);
        Assert.False(browser.EditState.Examples!.IsTranslationHidden(sentences[0].Id));
        Assert.True(browser.EditState.Examples!.IsTranslationHidden(sentences[1].Id));

        browser.CloseWord();
        await browser.OpenWordAsync(wordId);
        Assert.All(browser.EditState.Examples!.Sentences,
            s => Assert.True(browser.EditState.Examples!.IsTranslationHidden(s.Id)));
    }

    [Fact]
    public async Task SettingOff_NeverHidesATranslation()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(A);
        fixture.Activate(A);
        using var browser = Create(fixture);
        Assert.True(await browser.OpenAsync(A));
        await browser.OpenWordAsync(fixture.WordId(A, 0));
        browser.ChangeNewExample(VocabularyExampleField.Target, "병을 열어요.");
        browser.ChangeNewExample(VocabularyExampleField.Native, "I open the bottle.");
        await browser.AddExampleAsync();

        var sentence = Assert.Single(browser.EditState.Examples!.Sentences);
        Assert.False(browser.EditState.Examples!.IsTranslationHidden(sentence.Id));
    }

    private static VocabularyBrowser Create(NativeSliceFixture fixture) =>
        new(fixture.Provider.GetRequiredService<INativeResourceStore>(),
            fixture.UserScope,
            fixture.Preferences, new ScratchQuizMedia(),
            NullLogger<VocabularyBrowser>.Instance, key => key);
}
