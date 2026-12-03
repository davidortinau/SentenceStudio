using Foundation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Native;
using SentenceStudio.Native.Adapters;
using SentenceStudio.Native.iOS.Platform;
using SentenceStudio.Services;
using SentenceStudio.Services.Plans;
using SentenceStudio.Shared.Models;

/// <summary>
/// Issue 356, the word editor's speaker button through the app's own media adapter
/// (NativeQuizMedia, compiled into this program as it is): a word stored as "죽다" with a line
/// break after it in a scratch SQLite database, its clip row kept under that stored term by
/// the real StreamHistoryRepository, the clip a real file in the audio cache, the real
/// NativeResourceStore and VocabularyBrowser, and AVAudioPlayer decoding and playing the file.
/// Nothing is stood in for but the network (there is none): the clip is a third of a second
/// of silence, so the machine's own output plays it.
/// </summary>
static class Issue356AudioCases
{
    private const string Owner = "view-test-owner";
    private const string WordId = "w-audio";
    private const string StoredTerm = "죽다\n";
    private const string Unavailable = "NativeVocabulary_AudioUnavailable";

    // Twelve whole MPEG-1 Layer III frames of silence: the header (sync, MPEG-1, Layer III, no
    // checksum; 32 kbit/s at 44.1 kHz; one channel) and 100 zero bytes, 104 a frame, which is
    // the length that header gives. The same bytes as tests/SentenceStudio.Native.Tests
    // VocabularyBrowserStoredTermAudioTests.Clip.
    private static readonly byte[] Clip =
    [
        .. Enumerable.Repeat<byte[]>([0xFF, 0xFB, 0x10, 0xC4, .. new byte[100]], 12)
            .SelectMany(frame => frame)
    ];

    // The first eight bytes of an ID3 tag and no audio frame.
    private static readonly byte[] NotAudio = [0x49, 0x44, 0x33, 0x04, 0x00, 0x00, 0x17, 0x2A];

    public static (string Name, Action Test)[] Cases() =>
    [
        ("Word editor audio: a word stored with a line break plays its own clip through the app's media adapter, and a changed term, a file that is not audio and a missing file do not (issue 356)", () =>
        {
            var directory = Path.Combine(Path.GetTempPath(), "sentencestudio-view-tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            var preferences = new ScratchViewPreferences();
            var files = new ScratchViewFiles(directory);
            var userScope = new DeviceUserScopeProvider();
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddDbContext<ApplicationDbContext>(options => options
                .UseSqlite($"Data Source={Path.Combine(directory, "words.sqlite")};Pooling=False"));
            services.AddSingleton<IPreferencesService>(preferences);
            services.AddSingleton<IFileSystemService>(files);
            services.AddSingleton(userScope);
            services.AddSingleton<IUserScopeProvider>(userScope);
            services.AddSingleton<LearningResourceRepository>();
            services.AddSingleton<VocabularyProgressRepository>();
            services.AddSingleton<VocabularyLearningContextRepository>();
            services.AddSingleton<VocabularyProgressService>();
            services.AddSingleton<IVocabularyProgressService>(sp =>
                sp.GetRequiredService<VocabularyProgressService>());
            var provider = services.BuildServiceProvider();
            try
            {
                var day = new DateTime(2026, 11, 1, 9, 0, 0, DateTimeKind.Utc);
                using (var scope = provider.CreateScope())
                {
                    var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                    db.Database.EnsureCreated();
                    db.UserProfiles.Add(new UserProfile
                    {
                        Id = Owner, Name = Owner, Email = "view-test@example.invalid",
                        NativeLanguage = "English", TargetLanguage = "Korean", CreatedAt = day
                    });
                    db.LearningResources.Add(new LearningResource
                    {
                        Id = "view-test-resource", UserProfileId = Owner, Language = "Korean",
                        MediaType = "Vocabulary List", Title = "Story", CreatedAt = day
                    });
                    db.VocabularyWords.Add(new VocabularyWord
                    {
                        Id = WordId, UserProfileId = Owner, Language = "Korean",
                        LexicalUnitType = LexicalUnitType.Word,
                        TargetLanguageTerm = StoredTerm, NativeLanguageTerm = "to die",
                        CreatedAt = day, UpdatedAt = day
                    });
                    db.ResourceVocabularyMappings.Add(new ResourceVocabularyMapping
                    {
                        Id = $"map-{WordId}", ResourceId = "view-test-resource", VocabularyWordId = WordId
                    });
                    Issue356Scratch.SaveAsWritten(db);
                }
                preferences.Set(UserProfileRepository.ActiveProfileIdKey, Owner);
                userScope.SetActiveUser(Owner);

                var voices = new SpeechVoicePreferences(
                    provider.GetRequiredService<ILogger<SpeechVoicePreferences>>(), preferences);
                var history = new StreamHistoryRepository(
                    provider, provider.GetRequiredService<ILogger<StreamHistoryRepository>>());
                var cache = NativeAudioCache.DirectoryFor(files.AppDataDirectory);
                var clipPath = Path.Combine(cache, "word_stored.mp3");
                Directory.CreateDirectory(cache);
                File.WriteAllBytes(clipPath, Clip);

                // The app's adapter, with no connection, nobody signed in to the API and no
                // speech source: only a clip already in the cache can play.
                using var adapter = new NativeQuizMedia(userScope, preferences, new NoConnection(), files,
                    voices, history, auth: null, speech: null, apiRoot: null);
                var media = new Heard(adapter);
                var store = new NativeResourceStore(provider.GetRequiredService<IServiceScopeFactory>(),
                    userScope, preferences, new NativePendingWrites(),
                    provider.GetRequiredService<ILogger<NativeResourceStore>>());
                using var browser = new VocabularyBrowser(store, userScope, preferences, media,
                    provider.GetRequiredService<ILogger<VocabularyBrowser>>(), key => key);

                void Expect(string step, string asked, bool played)
                {
                    var (text, result) = media.Calls.Count == 0
                        ? throw new Exception($"{step}: the editor asked the adapter for nothing.")
                        : media.Calls[^1];
                    if (text != asked)
                        throw new Exception($"{step}: the adapter was asked for {text.Length} characters, not the {asked.Length} expected.");
                    if (result != played)
                        throw new Exception($"{step}: the adapter said played={result}, expected {played}.");
                    var error = browser.EditState.ErrorKey;
                    if (played ? error is not null : error != Unavailable)
                        throw new Exception($"{step}: the editor's error is '{error ?? "none"}'.");
                }

                // The work runs off the main thread, which is kept turning meanwhile:
                // AVAudioPlayer tells its delegate that a clip ended on the main run loop.
                Finish(Task.Run(async () =>
                {
                    if (await history.SaveStreamHistoryAsync(new StreamHistory
                        {
                            UserProfileId = Owner, Phrase = StoredTerm,
                            VoiceId = voices.GetVoiceForLanguage("Korean"),
                            AudioFilePath = clipPath, CreatedAt = day, UpdatedAt = day
                        }) <= 0)
                        throw new Exception("The clip's row was not saved for the scratch owner.");
                    if (!await browser.OpenAsync(Owner) || !await browser.OpenWordAsync(WordId))
                        throw new Exception("The editor did not open the scratch owner's word.");
                    if (browser.EditState.Draft!.TargetTerm != "죽다")
                        throw new Exception("The editor does not show the term without its line break.");

                    await browser.PlayAudioAsync();
                    Expect("Unchanged term", StoredTerm, played: true);

                    browser.ChangeDraft(nameof(NativeVocabularyEditDraft.TargetTerm), "죽다가");
                    await browser.PlayAudioAsync();
                    Expect("Changed term", "죽다가", played: false);

                    browser.ChangeDraft(nameof(NativeVocabularyEditDraft.TargetTerm), "죽다");
                    await browser.PlayAudioAsync();
                    Expect("Term typed back", StoredTerm, played: true);

                    await File.WriteAllBytesAsync(clipPath, NotAudio);
                    await browser.PlayAudioAsync();
                    Expect("A file that is not audio", StoredTerm, played: false);

                    File.Delete(clipPath);
                    await browser.PlayAudioAsync();
                    Expect("No file", StoredTerm, played: false);
                }), seconds: 30);
            }
            finally
            {
                provider.Dispose();
                Directory.Delete(directory, recursive: true);
            }
        }),
    ];

    private static void Finish(Task work, double seconds)
    {
        var until = DateTime.UtcNow.AddSeconds(seconds);
        while (!work.IsCompleted && DateTime.UtcNow < until)
            NSRunLoop.Main.RunUntil(NSDate.FromTimeIntervalSinceNow(0.02));
        if (!work.IsCompleted)
            throw new Exception($"The editor's audio did not end within {seconds:0} seconds.");
        work.GetAwaiter().GetResult();
    }

    private sealed class NoConnection : IConnectivityService
    {
        public bool IsInternetAvailable => false;
    }

    /// <summary>The adapter itself, with what it was asked for and what it answered written down.</summary>
    private sealed class Heard(INativeQuizMedia inner) : INativeQuizMedia
    {
        public List<(string Text, bool Played)> Calls { get; } = [];

        public Task<bool> CanPlayPromptAsync(string text, string language, CancellationToken cancellationToken) =>
            inner.CanPlayPromptAsync(text, language, cancellationToken);

        public async Task<bool> PlayPromptAsync(string text, string language, CancellationToken cancellationToken)
        {
            var played = await inner.PlayPromptAsync(text, language, cancellationToken);
            lock (Calls)
                Calls.Add((text, played));
            return played;
        }

        public Task<bool> CanShowPhotoAsync(string photoUri, CancellationToken cancellationToken) =>
            inner.CanShowPhotoAsync(photoUri, cancellationToken);
    }
}
