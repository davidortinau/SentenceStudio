using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Native.Features.Vocabulary;

namespace SentenceStudio.Native.Tests;

/// <summary>
/// Issue 782 on native, asserted as the learner meets it: a stored "hide reference sentence
/// translations" preference shows as on in the native settings, and the word editor keeps each
/// translation hidden until that sentence is revealed. These compile against code that has no
/// such switch or reveal (they reach the members by name), so on that code they fail an
/// assertion instead of failing to build.
/// </summary>
public sealed class VocabularyReferenceTranslationLearnerOutcomeTests
{
    private const string A = NativeSliceFixture.UserA;
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    [Fact]
    public void StoredPreference_ShowsAsOn_InTheNativeSettings()
    {
        using var fixture = new NativeSliceFixture();
        fixture.Activate(A);
        var settings = fixture.Provider.GetRequiredService<NativeQuizSettings>();
        Assert.False(SettingShownOn(settings.Read(A)!));

        fixture.QuizPreferences.HideReferenceTranslationsUntilTapped = true;

        Assert.True(SettingShownOn(settings.Read(A)!));
    }

    [Fact]
    public void SwitchingItOn_IsSaved_AndStillOnAfterARestart()
    {
        using var fixture = new NativeSliceFixture();
        fixture.Activate(A);
        var settings = fixture.Provider.GetRequiredService<NativeQuizSettings>();
        Assert.False(SettingShownOn(settings.Read(A)!));

        var saved = settings.Save(A, WithSettingOn(settings.Read(A)!));

        Assert.NotNull(saved);
        Assert.Null(saved.ErrorKey);
        Assert.True(SettingShownOn(saved));
        Assert.True(fixture.QuizPreferences.HideReferenceTranslationsUntilTapped);
        fixture.Restart();
        fixture.Activate(A);
        Assert.True(SettingShownOn(fixture.Provider.GetRequiredService<NativeQuizSettings>().Read(A)!));
    }

    [Fact]
    public async Task WithTheSettingOn_EachTranslationStaysHiddenUntilRevealed_AndHidesAgainOnReopen()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(A);
        fixture.Activate(A);
        fixture.QuizPreferences.HideReferenceTranslationsUntilTapped = true;
        using var browser = Create(fixture, new ScratchQuizMedia { PhotoAvailable = true });
        Assert.True(await browser.OpenAsync(A));
        var wordId = fixture.WordId(A, 0);
        await browser.OpenWordAsync(wordId);
        await VocabularyBrowserTests.PhotoShownAsync(browser);
        await AddSentence(browser, "병을 열어요.", "I open the bottle.");
        await AddSentence(browser, "문을 닫아요.", "I close the door.");
        var ids = browser.EditState.Examples!.Sentences.Select(s => s.Id).ToArray();
        Assert.Equal(2, ids.Length);
        // Sentences the learner just added show their translation, as on the web.
        Assert.All(ids, id => Assert.False(TranslationHidden(browser, id)));

        browser.CloseWord();
        // Sentences were added, so Close reads the list again without awaiting it (issue 858).
        await VocabularyBrowserTests.UntilAsync(
            () => !browser.ListState.Loading, "the list's reload after Close");
        await browser.OpenWordAsync(wordId);
        await VocabularyBrowserTests.PhotoShownAsync(browser);
        Assert.All(ids, id => Assert.True(TranslationHidden(browser, id)));
        Reveal(browser, ids[0]);
        Assert.False(TranslationHidden(browser, ids[0]));
        Assert.True(TranslationHidden(browser, ids[1]));

        browser.CloseWord();
        await browser.OpenWordAsync(wordId);
        Assert.All(ids, id => Assert.True(TranslationHidden(browser, id)));
        await VocabularyBrowserTests.PhotoShownAsync(browser);
    }

    [Fact]
    public async Task WithTheSettingOff_EveryTranslationShowsAtOnce()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(A);
        fixture.Activate(A);
        using var browser = Create(fixture);
        Assert.True(await browser.OpenAsync(A));
        await browser.OpenWordAsync(fixture.WordId(A, 0));
        await AddSentence(browser, "병을 열어요.", "I open the bottle.");

        var id = Assert.Single(browser.EditState.Examples!.Sentences).Id;
        Assert.False(TranslationHidden(browser, id));
    }

    private static async Task AddSentence(VocabularyBrowser browser, string target, string native)
    {
        browser.ChangeNewExample(VocabularyExampleField.Target, target);
        browser.ChangeNewExample(VocabularyExampleField.Native, native);
        await browser.AddExampleAsync();
    }

    // The native settings screen's switch reads this property of the settings state.
    private static bool SettingShownOn(object state) =>
        state.GetType().GetProperty("HideReferenceTranslationsUntilTapped", Any)?.GetValue(state) is true;

    // What the switch does: the state with the setting on (a record's copy, its init property set).
    private static NativeQuizSettingsState WithSettingOn(NativeQuizSettingsState state)
    {
        var copy = (NativeQuizSettingsState)state.GetType().GetMethod("<Clone>$", Any)!.Invoke(state, null)!;
        state.GetType().GetProperty("HideReferenceTranslationsUntilTapped", Any)?.SetValue(copy, true);
        return copy;
    }

    // The word editor draws a Show translation button, not the text, while this is true.
    private static bool TranslationHidden(VocabularyBrowser browser, string sentenceId)
    {
        var examples = browser.EditState.Examples!;
        var method = examples.GetType().GetMethod("IsTranslationHidden", Any);
        return method?.Invoke(examples, [sentenceId]) is true;
    }

    // The Show translation button's action.
    private static void Reveal(VocabularyBrowser browser, string sentenceId) =>
        browser.GetType().GetMethod("RevealTranslation", Any)?.Invoke(browser, [sentenceId]);

    private static VocabularyBrowser Create(
        NativeSliceFixture fixture, ScratchQuizMedia? media = null) =>
        new(fixture.Provider.GetRequiredService<INativeResourceStore>(),
            fixture.UserScope,
            fixture.Preferences, media ?? new ScratchQuizMedia(),
            NullLogger<VocabularyBrowser>.Instance, key => key);
}
