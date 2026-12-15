using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Native.Features.Vocabulary;

namespace SentenceStudio.Native.Tests;

/// <summary>
/// Issue 848: the native word editor hides each reference sentence's translation until tapped
/// when the learner's setting is on (the web and MAUI have it since issue 782), and native
/// Settings saves that setting.
/// </summary>
public sealed class NativeReferenceTranslationHidingTests
{
    private const string A = NativeSliceFixture.UserA;

    [Fact]
    public void Setting_IsSavedAndReadBack_OffByDefault()
    {
        using var fixture = new NativeSliceFixture();
        fixture.Activate(A);
        var settings = fixture.Provider.GetRequiredService<NativeQuizSettings>();
        var first = settings.Read(A)!;
        Assert.False(first.HideReferenceTranslationsUntilTapped);

        var saved = settings.Save(A, first with { HideReferenceTranslationsUntilTapped = true });
        Assert.NotNull(saved);
        Assert.Null(saved.ErrorKey);
        Assert.True(saved.HideReferenceTranslationsUntilTapped);
        // The same preference the web and MAUI word editors read.
        Assert.True(fixture.QuizPreferences.HideReferenceTranslationsUntilTapped);

        fixture.Restart();
        fixture.Activate(A);
        Assert.True(fixture.Provider.GetRequiredService<NativeQuizSettings>()
            .Read(A)!.HideReferenceTranslationsUntilTapped);
    }

    [Fact]
    public async Task WordEditor_HidesTranslationsUntilTapped_AndHidesThemAgainNextOpen()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(A);
        fixture.Activate(A);
        using var browser = Create(fixture);
        Assert.True(await browser.OpenAsync(A));
        var wordId = fixture.WordId(A, 0);
        await browser.OpenWordAsync(wordId);
        // A sentence the learner adds is read in full: its translation shows.
        browser.ChangeNewExample(VocabularyExampleField.Target, "병을 열어요.");
        browser.ChangeNewExample(VocabularyExampleField.Native, "I open the bottle.");
        await browser.AddExampleAsync();
        var sentence = Assert.Single(browser.EditState.Examples!.Sentences);
        Assert.True(browser.EditState.Examples!.ShowsTranslation(sentence));
        browser.CloseWord();

        // Setting off: every translation shows.
        await browser.OpenWordAsync(wordId);
        Assert.True(browser.EditState.Examples!.ShowsTranslation(sentence));
        browser.CloseWord();

        fixture.QuizPreferences.HideReferenceTranslationsUntilTapped = true;
        await browser.OpenWordAsync(wordId);
        var examples = browser.EditState.Examples!;
        Assert.True(examples.HideTranslations);
        Assert.False(examples.ShowsTranslation(sentence));

        browser.RevealExampleTranslation("not-a-sentence");
        Assert.False(browser.EditState.Examples!.ShowsTranslation(sentence));
        browser.RevealExampleTranslation(sentence.Id);
        Assert.True(browser.EditState.Examples!.ShowsTranslation(sentence));

        // The next open of the word starts hidden again (source: read once per open).
        browser.CloseWord();
        await browser.OpenWordAsync(wordId);
        Assert.False(browser.EditState.Examples!.ShowsTranslation(sentence));
    }

    private static VocabularyBrowser Create(NativeSliceFixture fixture) =>
        new(fixture.Provider.GetRequiredService<INativeResourceStore>(),
            fixture.UserScope,
            fixture.Preferences, new ScratchQuizMedia(),
            NullLogger<VocabularyBrowser>.Instance, key => key);
}
