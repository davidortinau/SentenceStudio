using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Native;
using SentenceStudio.Native.Adapters;
using SentenceStudio.Native.Features.Vocabulary;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Tests;

public sealed class VocabularyBrowserStoredTermAudioTests
{
    private const string UserA = NativeSliceFixture.UserA;
    private const string StoredTerm = "죽다\n";
    private static readonly byte[] Clip = [0x49, 0x44, 0x33, 0x04, 0x00, 0x00, 0x17, 0x2A];

    [Fact]
    public async Task EditorAudio_ATermStoredWithWhiteSpace_IsShownWithoutIt_AndStillPlaysItsClipOffline()
    {
        // Issue 356, the review of pull request #418: the editor shows a term without the
        // white space it was stored with, and its speaker button spoke that shown term. A clip
        // is kept under the exact phrase it was made for, and the quiz makes this word's under
        // the term as stored, so with no connection the word's own clip was no longer found.
        // The clip here is a real file in the audio cache, found through the real repository
        // and NativeAudioCache.Resolve; only the device's player is stood in for.
        using var fixture = new NativeSliceFixture();
        var wordId = await StoreWordAndClipRowAsync(fixture);
        var cache = NativeAudioCache.DirectoryFor(AppData(fixture));
        try
        {
            Directory.CreateDirectory(cache);
            await File.WriteAllBytesAsync(Path.Combine(cache, "word_stored.mp3"), Clip);
            var media = Media(fixture);
            using var browser = await OpenWordAsync(fixture, media, wordId);

            Assert.Equal("죽다", browser.EditState.Draft!.TargetTerm);
            await browser.PlayAudioAsync();
            Assert.Equal([StoredTerm], media.Asked);
            Assert.Equal(Clip, Assert.Single(media.Played));
            Assert.Null(browser.EditState.ErrorKey);

            // A term the learner changed is spoken as typed: it has no clip, and there is no
            // connection to make one, so nothing is played.
            browser.ChangeDraft(nameof(NativeVocabularyEditDraft.TargetTerm), "죽다가");
            await browser.PlayAudioAsync();
            Assert.Equal("죽다가", media.Asked[^1]);
            Assert.Single(media.Played);
            Assert.Equal("NativeVocabulary_AudioUnavailable", browser.EditState.ErrorKey);

            // Typed back to what the word shows, it is the stored word again and its clip plays.
            browser.ChangeDraft(nameof(NativeVocabularyEditDraft.TargetTerm), "죽다");
            await browser.PlayAudioAsync();
            Assert.Equal(StoredTerm, media.Asked[^1]);
            Assert.Equal(2, media.Played.Count);
            Assert.Equal(Clip, media.Played[^1]);
            Assert.Null(browser.EditState.ErrorKey);
        }
        finally
        {
            // The fixture's folder must be left as it was found.
            if (Directory.Exists(cache))
                Directory.Delete(cache, recursive: true);
        }
    }

    [Fact]
    public async Task EditorAudio_AClipWhoseFileIsGone_IsUnavailable()
    {
        // The row of a clip is not the clip: with the row kept under the stored term and no
        // file in the audio cache, the speaker says the audio is unavailable and plays nothing.
        using var fixture = new NativeSliceFixture();
        var wordId = await StoreWordAndClipRowAsync(fixture);
        var media = Media(fixture);
        using var browser = await OpenWordAsync(fixture, media, wordId);

        await browser.PlayAudioAsync();

        Assert.Equal([StoredTerm], media.Asked);
        Assert.Empty(media.Played);
        Assert.Equal("NativeVocabulary_AudioUnavailable", browser.EditState.ErrorKey);
    }

    private static string AppData(NativeSliceFixture fixture) =>
        fixture.Provider.GetRequiredService<IFileSystemService>().AppDataDirectory;

    private static OfflineClipCache Media(NativeSliceFixture fixture) => new(
        new StreamHistoryRepository(fixture.Provider, NullLogger<StreamHistoryRepository>.Instance),
        fixture.Provider.GetRequiredService<SpeechVoicePreferences>(),
        fixture.Provider.GetRequiredService<IFileSystemService>(),
        fixture.UserScope);

    /// <summary>
    /// The owner's first word stored as "죽다" with a line break after it, and the row of a clip
    /// kept under that exact phrase in the owner's Korean voice, naming word_stored.mp3 in the
    /// audio cache. The file itself is the test's to write.
    /// </summary>
    private static async Task<string> StoreWordAndClipRowAsync(NativeSliceFixture fixture)
    {
        await fixture.SeedAsync(UserA);
        var wordId = fixture.WordId(UserA, 0);
        using (var scope = fixture.Scope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var word = await db.VocabularyWords.SingleAsync(item => item.Id == wordId);
            word.TargetLanguageTerm = StoredTerm;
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
            Phrase = StoredTerm,
            VoiceId = voices.GetVoiceForLanguage("Korean"),
            AudioFilePath = Path.Combine(
                NativeAudioCache.DirectoryFor(AppData(fixture)), "word_stored.mp3"),
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        }) > 0);
        return wordId;
    }

    private static async Task<VocabularyBrowser> OpenWordAsync(
        NativeSliceFixture fixture, INativeQuizMedia media, string wordId)
    {
        var browser = new VocabularyBrowser(
            fixture.Provider.GetRequiredService<INativeResourceStore>(), fixture.UserScope,
            fixture.Preferences, media, NullLogger<VocabularyBrowser>.Instance, key => key);
        Assert.True(await browser.OpenAsync(UserA));
        Assert.True(await browser.OpenWordAsync(wordId));
        return browser;
    }

    /// <summary>
    /// The iOS media adapter with no connection, call for call (NativeQuizMedia
    /// CanPlayPromptAsync, PlayPromptAsync and CachedAudioPath): the owner's clip row kept
    /// under the exact phrase and the selected voice, through the real repository; its file
    /// found in today's audio cache by the real NativeAudioCache.Resolve, within the same size
    /// limit; then its bytes read. Only the device's player is stood in for: a clip "played"
    /// is its bytes in <see cref="Played"/>.
    /// </summary>
    private sealed class OfflineClipCache(
        StreamHistoryRepository history, SpeechVoicePreferences voices,
        IFileSystemService files, DeviceUserScopeProvider scope) : INativeQuizMedia
    {
        private const int MaxAudioBytes = 8 * 1024 * 1024;

        public List<string> Asked { get; } = [];
        public List<byte[]> Played { get; } = [];

        public async Task<bool> CanPlayPromptAsync(
            string text, string language, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(text))
                return false;
            return await CachedAudioPathAsync(text, language) is not null;
        }

        public async Task<bool> PlayPromptAsync(
            string text, string language, CancellationToken cancellationToken)
        {
            Asked.Add(text);
            if (!await CanPlayPromptAsync(text, language, cancellationToken)
                || await CachedAudioPathAsync(text, language) is not { } path)
                return false;
            var bytes = await File.ReadAllBytesAsync(path, cancellationToken);
            if (bytes.Length is 0 or > MaxAudioBytes)
                return false;
            Played.Add(bytes);
            return true;
        }

        public Task<bool> CanShowPhotoAsync(string photoUri, CancellationToken cancellationToken) =>
            Task.FromResult(false);

        private async Task<string?> CachedAudioPathAsync(string text, string language)
        {
            var cached = await history.GetStreamHistoryByPhraseAndVoiceAsync(
                text, voices.GetVoiceForLanguage(language));
            return cached is null || !scope.TryGetUserProfileId(out var owner)
                || cached.UserProfileId != owner
                    ? null
                    : NativeAudioCache.Resolve(files.AppDataDirectory, cached.AudioFilePath, MaxAudioBytes);
        }
    }
}
