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

    /// <summary>
    /// A clip a decoder plays: twelve whole MPEG-1 Layer III frames of silence (0.31 seconds),
    /// made here. Each frame is its four-byte header (sync, MPEG-1, Layer III, no checksum;
    /// 32 kbit/s at 44.1 kHz, no padding; one channel) and 100 zero bytes, 104 in all, which
    /// is the length that header gives (144000 * 32 / 44100). The zero bytes are the side
    /// information of a frame with no audio data in it, which decodes to silence. Checked on
    /// macOS 27.2 outside this test: afinfo reads the same bytes as 12 MP3 packets, and
    /// AVAudioPlayer, which is what NativeQuizMedia decodes with, makes a player from them,
    /// plays it and reports it finished.
    /// </summary>
    private static readonly byte[] Clip =
    [
        .. Enumerable.Repeat<byte[]>([0xFF, 0xFB, 0x10, 0xC4, .. new byte[100]], 12)
            .SelectMany(frame => frame)
    ];

    /// <summary>
    /// What an earlier revision of this test called a clip: the first eight bytes of an ID3
    /// tag and no audio frame. AVAudioPlayer makes no player from them.
    /// </summary>
    private static readonly byte[] NotAudio = [0x49, 0x44, 0x33, 0x04, 0x00, 0x00, 0x17, 0x2A];

    [Fact]
    public async Task EditorAudio_ATermStoredWithWhiteSpace_IsShownWithoutIt_AndStillPlaysItsClipOffline()
    {
        // Issue 356, the review of pull request #418: the editor shows a term without the
        // white space it was stored with, and its speaker button spoke that shown term. A clip
        // is kept under the exact phrase it was made for, and the quiz makes this word's under
        // the term as stored, so with no connection the word's own clip was no longer found.
        // The clip here is a real file of real MP3 frames in the audio cache, found through
        // the real repository and NativeAudioCache.Resolve; only the device's player is stood
        // in for, and the stand-in plays nothing that is not whole MPEG audio frames.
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

    [Fact]
    public async Task EditorAudio_AClipFileThatIsNotAudio_IsUnavailable()
    {
        // A file is not a clip either: with the row and a file in the audio cache that holds
        // no audio frame, nothing can be decoded, so nothing plays and the speaker says the
        // audio is unavailable (NativeQuizMedia: AVAudioPlayer.FromData gives no player).
        using var fixture = new NativeSliceFixture();
        var wordId = await StoreWordAndClipRowAsync(fixture);
        var cache = NativeAudioCache.DirectoryFor(AppData(fixture));
        try
        {
            Directory.CreateDirectory(cache);
            await File.WriteAllBytesAsync(Path.Combine(cache, "word_stored.mp3"), NotAudio);
            var media = Media(fixture);
            using var browser = await OpenWordAsync(fixture, media, wordId);

            await browser.PlayAudioAsync();

            Assert.Equal([StoredTerm], media.Asked);
            Assert.Empty(media.Played);
            Assert.Equal("NativeVocabulary_AudioUnavailable", browser.EditState.ErrorKey);
        }
        finally
        {
            if (Directory.Exists(cache))
                Directory.Delete(cache, recursive: true);
        }
    }

    [Fact]
    public void TheClip_IsWholeMpegAudioFrames_AndTheOldEightBytesAreNot()
    {
        // The stand-in's check, on the two files this class writes and on a clip cut short.
        Assert.Equal(12 * 104, Clip.Length);
        Assert.True(OfflineClipCache.IsMpegAudio(Clip));
        Assert.False(OfflineClipCache.IsMpegAudio(NotAudio));
        Assert.False(OfflineClipCache.IsMpegAudio(Clip.AsSpan(0, Clip.Length - 1)));
        Assert.False(OfflineClipCache.IsMpegAudio([]));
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
            word.Language = "Korean";
            await db.SaveChangesAsync();
            // The white space is written past SaveChanges, which trims a term it writes
            // (issue 357): this is a row from before that.
            await NativeSliceFixture.StoreTermsPastTheSaveAsync(db, wordId, StoredTerm, "to die");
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
    /// is its bytes in <see cref="Played"/>. Where NativeQuizMedia hands the bytes to
    /// AVAudioPlayer.FromData and gives up when that makes no player, this refuses bytes
    /// that are not whole MPEG-1 Layer III frames (<see cref="IsMpegAudio"/>).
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
            if (bytes.Length is 0 or > MaxAudioBytes || !IsMpegAudio(bytes))
                return false;
            Played.Add(bytes);
            return true;
        }

        /// <summary>
        /// True when the bytes are, after an ID3v2 tag if there is one, one or more whole
        /// MPEG-1 Layer III frames and nothing else: each starts with a valid header and is
        /// as long as that header says.
        /// </summary>
        internal static bool IsMpegAudio(ReadOnlySpan<byte> bytes)
        {
            var at = 0;
            if (bytes.Length >= 10 && bytes[..3].SequenceEqual("ID3"u8))
            {
                // Ten bytes of tag header; the tag's size is four bytes of seven bits each.
                if (((bytes[6] | bytes[7] | bytes[8] | bytes[9]) & 0x80) != 0)
                    return false;
                at = 10 + ((bytes[6] << 21) | (bytes[7] << 14) | (bytes[8] << 7) | bytes[9]);
            }
            var frames = 0;
            while (at < bytes.Length)
            {
                if (FrameLength(bytes[at..]) is not { } length || length > bytes.Length - at)
                    return false;
                at += length;
                frames++;
            }
            return frames > 0;
        }

        /// <summary>The length a frame's header gives it, or null when it is not an MPEG-1 Layer III header.</summary>
        private static int? FrameLength(ReadOnlySpan<byte> frame)
        {
            ReadOnlySpan<int> kilobits = [0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320];
            ReadOnlySpan<int> rates = [44100, 48000, 32000];
            // Eleven sync bits, MPEG-1 (11), Layer III (01); the last bit says checksum or not.
            if (frame.Length < 4 || frame[0] != 0xFF || (frame[1] & 0xFE) != 0xFA)
                return null;
            var (bitrate, rate, padding) = (frame[2] >> 4, (frame[2] >> 2) & 3, (frame[2] >> 1) & 1);
            return bitrate is 0 or 15 || rate == 3
                ? null
                : 144000 * kilobits[bitrate] / rates[rate] + padding;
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
