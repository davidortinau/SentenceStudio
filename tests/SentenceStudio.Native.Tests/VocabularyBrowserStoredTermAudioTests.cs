using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Native;
using SentenceStudio.Native.Features.Vocabulary;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Tests;

public sealed class VocabularyBrowserStoredTermAudioTests
{
    private const string UserA = NativeSliceFixture.UserA;

    [Fact]
    public async Task EditorAudio_ATermStoredWithWhiteSpace_IsShownWithoutIt_AndStillPlaysItsClipOffline()
    {
        // Issue 356, the review of pull request #418: the editor shows a term without the
        // white space it was stored with, and its speaker button spoke that shown term. A clip
        // is kept under the exact phrase it was made for, and the quiz makes this word's under
        // the term as stored, so with no connection the word's own clip was no longer found.
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(UserA);
        var wordId = fixture.WordId(UserA, 0);
        using (var scope = fixture.Scope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var word = await db.VocabularyWords.SingleAsync(item => item.Id == wordId);
            word.TargetLanguageTerm = "죽다\n";
            word.NativeLanguageTerm = "to die";
            word.Language = "Korean";
            await db.SaveChangesAsync();
        }
        fixture.Activate(UserA);
        var voices = fixture.Provider.GetRequiredService<SpeechVoicePreferences>();
        var history = new StreamHistoryRepository(
            fixture.Provider, NullLogger<StreamHistoryRepository>.Instance);
        Assert.True(await history.SaveStreamHistoryAsync(new StreamHistory
        {
            UserProfileId = UserA,
            Phrase = "죽다\n",
            VoiceId = voices.GetVoiceForLanguage("Korean"),
            AudioFilePath = "word_stored.mp3",
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        }) > 0);
        var media = new OfflineClipCache(history, voices);
        var store = fixture.Provider.GetRequiredService<INativeResourceStore>();
        using var browser = new VocabularyBrowser(store, fixture.UserScope, fixture.Preferences,
            media, NullLogger<VocabularyBrowser>.Instance, key => key);
        Assert.True(await browser.OpenAsync(UserA));
        Assert.True(await browser.OpenWordAsync(wordId));

        Assert.Equal("죽다", browser.EditState.Draft!.TargetTerm);
        await browser.PlayAudioAsync();
        Assert.Equal(["죽다\n"], media.Asked);
        Assert.Null(browser.EditState.ErrorKey);

        // A term the learner changed is spoken as typed: it has no clip, and there is no
        // connection to make one.
        browser.ChangeDraft(nameof(NativeVocabularyEditDraft.TargetTerm), "죽다가");
        await browser.PlayAudioAsync();
        Assert.Equal("죽다가", media.Asked[^1]);
        Assert.Equal("NativeVocabulary_AudioUnavailable", browser.EditState.ErrorKey);

        // Typed back to what the word shows, it is the stored word again.
        browser.ChangeDraft(nameof(NativeVocabularyEditDraft.TargetTerm), "죽다");
        await browser.PlayAudioAsync();
        Assert.Equal("죽다\n", media.Asked[^1]);
        Assert.Null(browser.EditState.ErrorKey);
    }

    /// <summary>
    /// The clip cache as the iOS and Android media adapters read it with no connection
    /// (NativeQuizMedia.PlayPromptAsync, AndroidQuizMedia): the owner's clip kept under the
    /// exact phrase and the selected voice, through the real repository, or nothing.
    /// </summary>
    private sealed class OfflineClipCache(
        StreamHistoryRepository history, SpeechVoicePreferences voices) : INativeQuizMedia
    {
        public List<string> Asked { get; } = [];

        public async Task<bool> CanPlayPromptAsync(
            string text, string language, CancellationToken cancellationToken) =>
            await history.GetStreamHistoryByPhraseAndVoiceAsync(
                text, voices.GetVoiceForLanguage(language)) is not null;

        public Task<bool> PlayPromptAsync(
            string text, string language, CancellationToken cancellationToken)
        {
            Asked.Add(text);
            return CanPlayPromptAsync(text, language, cancellationToken);
        }

        public Task<bool> CanShowPhotoAsync(string photoUri, CancellationToken cancellationToken) =>
            Task.FromResult(false);
    }
}
