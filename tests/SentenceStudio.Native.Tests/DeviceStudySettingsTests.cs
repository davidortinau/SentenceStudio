using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Abstractions;
using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Tests;

/// <summary>
/// Quiz and voice settings as rows (docs/settings-by-language.md, "Quiz and voice"): what is in
/// effect for a language, the one move of a device's earlier values into rows, and the device's
/// preferences following the rows for the language being studied, on real SQLite with two
/// learners.
/// </summary>
public sealed class DeviceStudySettingsTests
{
    private const string OwnerA = "study-settings-a";
    private const string OwnerB = "study-settings-b";

    [Fact]
    public void ALearnerWhoChoseNothing_HasTheDefaultsTheAppAlwaysHad()
    {
        Assert.Equal(
            new LearnerQuizSettings("TargetToNative", true, true, 2000, true, true, false, false, 0, false),
            LearnerQuizSettings.Defaults);
        foreach (var name in LearnerSettings.QuizNames)
        {
            var definition = LearnerSettings.Definitions[name];
            Assert.Equal(LearnerSettingAllLanguages.Row, definition.AllLanguages);
            Assert.True(definition.IsValue(definition.Default!), name);
            Assert.True(LearnerSettings.IsAcceptable(name, LearnerSettings.AllLanguages, definition.Default));
        }
    }

    [Fact]
    public void ALanguagesOwnValueWins_ThenTheValueForAllLanguages_ThenTheDefault()
    {
        var values = new LearnerSettingValues(
        [
            ("", LearnerSettings.QuizDirection, "Mixed"),
            ("Korean", LearnerSettings.QuizDirection, "NativeToTarget"),
            ("", LearnerSettings.QuizAdvanceMs, "3500"),
            ("Korean", LearnerSettings.QuizMnemonic, null),
        ]);

        Assert.Equal(("NativeToTarget", true), values.InEffect("korean", LearnerSettings.QuizDirection));
        Assert.Equal(("Mixed", false), values.InEffect("Spanish", LearnerSettings.QuizDirection));
        Assert.Equal(("Mixed", false), values.InEffect(null, LearnerSettings.QuizDirection));
        Assert.Equal(3500, LearnerQuizSettings.Resolve(values, "Korean").AdvanceMs);
        // A reset (null) is no value of its own.
        Assert.Equal((LearnerSettings.Yes, false), values.InEffect("Korean", LearnerSettings.QuizMnemonic));
        Assert.Throws<ArgumentException>(() => values.InEffect("Korean", LearnerSettings.Voice));
        Assert.Throws<ArgumentException>(() => values.InEffect("Korean", LearnerSettings.SessionMinutes));
    }

    [Theory]
    [InlineData(LearnerSettings.QuizDirection, "Forward")]
    [InlineData(LearnerSettings.QuizAutoplayWord, "True")]
    [InlineData(LearnerSettings.QuizAdvanceMs, "2250")]
    [InlineData(LearnerSettings.QuizAdvanceMs, "500")]
    [InlineData(LearnerSettings.QuizAdvanceMs, "02000")]
    [InlineData(LearnerSettings.QuizChoicesRevealMs, "4000")]
    [InlineData(LearnerSettings.Voice, "")]
    [InlineData(LearnerSettings.Voice, "a voice")]
    public void AValueTheListDoesNotAllow_IsNotAValue(string name, string value)
    {
        Assert.False(LearnerSettings.IsAcceptable(name, "Korean", value));
        // A row that holds one anyway (another client's mistake) reads as absent.
        var values = new LearnerSettingValues([("Korean", name, value)]);
        Assert.Null(values.Own("Korean", name));
    }

    [Fact]
    public void AVoiceBelongsToOneLanguage_AndAQuizSettingMayBeForAll()
    {
        Assert.True(LearnerSettings.IsAcceptable(LearnerSettings.Voice, "Korean", "AW5wrnG1jVizOYY7R1Oo"));
        Assert.False(LearnerSettings.IsAcceptable(LearnerSettings.Voice, LearnerSettings.AllLanguages, "AW5wrnG1jVizOYY7R1Oo"));
        Assert.True(LearnerSettings.IsAcceptable(LearnerSettings.QuizDirection, LearnerSettings.AllLanguages, "Mixed"));
        // Session length keeps its value for all languages in the profile.
        Assert.False(LearnerSettings.IsAcceptable(LearnerSettings.SessionMinutes, LearnerSettings.AllLanguages, "30"));
    }

    [Fact]
    public void RowsThatLeaveNothingToShow_StillShowTheWordAsText()
    {
        var values = new LearnerSettingValues(
        [
            ("", LearnerSettings.QuizPromptText, LearnerSettings.No),
            ("", LearnerSettings.QuizPromptAudio, LearnerSettings.No),
        ]);

        var quiz = LearnerQuizSettings.Resolve(values, "Korean");

        Assert.True(quiz.PromptText);
        Assert.False(quiz.PromptAudio);
        Assert.False(quiz.PromptPhoto);
    }

    [Fact]
    public async Task TurningAPromptOn_WhenTheRowsLeftNoneOn_KeepsTheTextTheLearnerSaw()
    {
        using var fixture = await Fixture.CreateAsync("Korean", "Spanish");
        // Two devices' rows: every prompt type off; the word shows as text.
        Assert.True(await fixture.Repository.SetLanguageSettingAsync(
            OwnerA, LearnerSettings.AllLanguages, LearnerSettings.QuizPromptText, LearnerSettings.No));
        Assert.True(await fixture.Repository.SetLanguageSettingAsync(
            OwnerA, LearnerSettings.AllLanguages, LearnerSettings.QuizPromptAudio, LearnerSettings.No));
        Assert.True(await fixture.Device.ApplyAsync(OwnerA));
        Assert.True(fixture.Quiz.UseTextPrompt);

        Assert.True(await fixture.Device.SetAsync(OwnerA, null, LearnerSettings.QuizPromptAudio, LearnerSettings.Yes));

        Assert.True(fixture.Quiz.UseTextPrompt);
        Assert.True(fixture.Quiz.UseAudioPrompt);
        Assert.Equal(LearnerSettings.Yes, Assert.Single(
            await fixture.RowsAsync(OwnerA, LearnerSettings.QuizPromptText)).Value);
    }

    [Fact]
    public async Task TheFirstApply_MovesWhatTheDeviceHeldToRows_OnlyWhereItDiffersFromTheDefaults()
    {
        using var fixture = await Fixture.CreateAsync("Korean", "Spanish");
        fixture.Quiz.DisplayDirection = "Mixed";
        fixture.Quiz.AutoAdvanceDuration = 4500;
        fixture.Quiz.HideChoicesUntilRevealed = true;
        fixture.Voices.SetVoiceForLanguage("Korean", "KoreanVoice1");

        Assert.True(await fixture.Device.ApplyAsync(OwnerA));

        var rows = await fixture.RowsAsync(OwnerA);
        Assert.Equal(
            [
                ("", LearnerSettings.QuizAdvanceMs, "4500"),
                ("", LearnerSettings.QuizChoicesHidden, "true"),
                ("", LearnerSettings.QuizDirection, "Mixed"),
                ("Korean", LearnerSettings.Voice, "KoreanVoice1"),
            ],
            rows.Select(row => (row.Language, row.Name, row.Value!)).Order());
        // Stamped at the start of time: a value chosen on any device since wins the sync.
        Assert.All(rows, row => Assert.Equal(DateTime.UnixEpoch, row.UpdatedAt));
        Assert.All(rows, row => Assert.Equal(SyncIds.LearnerSetting(OwnerA, row.Language, row.Name), row.Id));
        Assert.True(fixture.Preferences.Get(DeviceStudySettings.MovedKey, false));
        Assert.Equal("Mixed", fixture.Quiz.DisplayDirection);
        Assert.Equal("KoreanVoice1", fixture.Voices.GetVoiceForLanguage("Korean"));
        Assert.Empty(await fixture.RowsAsync(OwnerB));
    }

    [Fact]
    public async Task TheMoveHappensOnce_AndNeverReplacesARowTheLearnerAlreadyHas()
    {
        using var fixture = await Fixture.CreateAsync("Korean", "Spanish");
        // Chosen on another device and already downloaded here.
        Assert.True(await fixture.Repository.SetLanguageSettingAsync(
            OwnerA, LearnerSettings.AllLanguages, LearnerSettings.QuizDirection, "NativeToTarget"));
        fixture.Quiz.DisplayDirection = "Mixed";

        Assert.True(await fixture.Device.ApplyAsync(OwnerA));

        Assert.Equal("NativeToTarget", Assert.Single(await fixture.RowsAsync(OwnerA)).Value);
        Assert.Equal("NativeToTarget", fixture.Quiz.DisplayDirection);

        // A second learner on the same phone is not given the first learner's values.
        fixture.Quiz.ShowMnemonicImage = false;
        Assert.True(await fixture.Device.ApplyAsync(OwnerB));
        Assert.Empty(await fixture.RowsAsync(OwnerB));
        Assert.True(fixture.Quiz.ShowMnemonicImage);
        Assert.Equal("TargetToNative", fixture.Quiz.DisplayDirection);
    }

    [Fact]
    public async Task TheDeviceHoldsTheValuesOfTheLanguageBeingStudied()
    {
        using var fixture = await Fixture.CreateAsync("Korean", "Spanish");
        var device = fixture.Device;
        Assert.True(await device.SetAsync(OwnerA, null, LearnerSettings.QuizAdvanceMs, "3000"));
        Assert.True(await device.SetAsync(OwnerA, "Spanish", LearnerSettings.QuizDirection, "NativeToTarget"));
        Assert.True(await device.SetAsync(OwnerA, "Spanish", LearnerSettings.QuizPromptPhoto, LearnerSettings.Yes));
        Assert.True(await device.SetVoiceAsync(OwnerA, "Spanish", "SpanishVoice1"));

        // Korean is studied: Spanish's own values are stored and not in effect.
        Assert.Equal("TargetToNative", fixture.Quiz.DisplayDirection);
        Assert.False(fixture.Quiz.UsePhotoPrompt);
        Assert.Equal(3000, fixture.Quiz.AutoAdvanceDuration);
        Assert.Equal("SpanishVoice1", fixture.Voices.GetVoiceForLanguage("Spanish"));

        await fixture.StudyAsync(OwnerA, "Spanish");
        Assert.True(await device.ApplyAsync(OwnerA));
        Assert.Equal("NativeToTarget", fixture.Quiz.DisplayDirection);
        Assert.True(fixture.Quiz.UsePhotoPrompt);
        Assert.Equal(3000, fixture.Quiz.AutoAdvanceDuration);

        // "Reset to All languages" takes Spanish's own value away.
        Assert.True(await device.SetAsync(OwnerA, "Spanish", LearnerSettings.QuizDirection, null));
        Assert.Equal("TargetToNative", fixture.Quiz.DisplayDirection);
        var reset = Assert.Single(await fixture.RowsAsync(OwnerA, LearnerSettings.QuizDirection));
        Assert.Equal("Spanish", reset.Language);
        Assert.Null(reset.Value);
        Assert.Empty(await fixture.RowsAsync(OwnerB));
    }

    [Fact]
    public async Task ALearnerWithOneLanguage_ChangesTheValueForAllLanguages()
    {
        using var fixture = await Fixture.CreateAsync("Korean");

        Assert.True(await fixture.Device.SetAsync(OwnerA, "Korean", LearnerSettings.QuizMnemonic, LearnerSettings.No));

        var row = Assert.Single(await fixture.RowsAsync(OwnerA));
        Assert.Equal(LearnerSettings.AllLanguages, row.Language);
        Assert.False(fixture.Quiz.ShowMnemonicImage);
    }

    [Fact]
    public async Task ARowThatArrivesBySync_IsInEffectAfterTheNextApply()
    {
        using var fixture = await Fixture.CreateAsync("Korean", "Spanish");
        Assert.True(await fixture.Device.ApplyAsync(OwnerA));
        Assert.True(fixture.Quiz.AutoPlayVocabAudio);

        // What a download writes: the repository, not this device's settings.
        Assert.True(await fixture.Repository.SetLanguageSettingAsync(
            OwnerA, "Korean", LearnerSettings.QuizAutoplayWord, LearnerSettings.No));
        Assert.True(await fixture.Repository.SetLanguageSettingAsync(OwnerA, "Korean", LearnerSettings.Voice, "KoreanVoice2"));
        Assert.True(fixture.Quiz.AutoPlayVocabAudio);

        Assert.True(await fixture.Device.ApplyAsync(OwnerA));
        Assert.False(fixture.Quiz.AutoPlayVocabAudio);
        Assert.Equal("KoreanVoice2", fixture.Voices.GetVoiceForLanguage("Korean"));

        // A voice taken away again goes back to the language's default voice.
        Assert.True(await fixture.Device.SetVoiceAsync(OwnerA, "Korean", null));
        Assert.Equal(Voices.JiYoung, fixture.Voices.GetVoiceForLanguage("Korean"));
    }

    [Fact]
    public async Task NoOwner_NoProfile_OrAValueTheListDoesNotAllow_ChangesNothing()
    {
        using var fixture = await Fixture.CreateAsync("Korean", "Spanish");
        fixture.Quiz.DisplayDirection = "Mixed";

        Assert.False(await fixture.Device.ApplyAsync(null));
        Assert.False(await fixture.Device.ApplyAsync(" "));
        Assert.False(await fixture.Device.ApplyAsync("nobody"));
        Assert.False(await fixture.Device.SetAsync(null, null, LearnerSettings.QuizDirection, "Mixed"));
        Assert.False(fixture.Preferences.Get(DeviceStudySettings.MovedKey, false));

        Assert.False(await fixture.Device.SetAsync(OwnerA, null, LearnerSettings.QuizDirection, "Sideways"));
        Assert.False(await fixture.Device.SetAsync(OwnerA, null, LearnerSettings.SessionMinutes, "30"));
        Assert.False(await fixture.Device.SetAsync(OwnerA, null, LearnerSettings.QuizDirection, null));
        Assert.False(await fixture.Device.SetVoiceAsync(OwnerA, "Korean", "not a voice"));

        Assert.Equal("Mixed", fixture.Quiz.DisplayDirection);
        Assert.Equal("Mixed", Assert.Single(await fixture.RowsAsync(OwnerA)).Value);
        Assert.Empty(await fixture.RowsAsync(OwnerB));
    }

    private sealed class Fixture : IDisposable
    {
        private readonly SqliteConnection _connection = new("Data Source=:memory:");
        private readonly ServiceProvider _services;
        private readonly QueryGuardFindings _queryGuardFindings = new();

        internal InMemoryPreferences Preferences { get; } = new();
        internal UserProfileRepository Repository => _services.GetRequiredService<UserProfileRepository>();
        internal VocabularyQuizPreferences Quiz => _services.GetRequiredService<VocabularyQuizPreferences>();
        internal SpeechVoicePreferences Voices => _services.GetRequiredService<SpeechVoicePreferences>();
        internal DeviceStudySettings Device => _services.GetRequiredService<DeviceStudySettings>();

        private Fixture()
        {
            _connection.Open();
            var services = new ServiceCollection();
            services.AddDbContext<ApplicationDbContext>(options => options.UseSqlite(_connection));
            DeviceInterpreterQueryGuard.Register(services, _queryGuardFindings);
            services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
            services.AddSingleton<IPreferencesService>(Preferences);
            services.AddSingleton<UserProfileRepository>();
            services.AddSingleton<SpeechVoicePreferences>();
            services.AddSingleton<VocabularyQuizPreferences>();
            services.AddSingleton<DeviceStudySettings>();
            services.TryAddSingleton<SentenceStudio.Data.Stores.IUserProfileStore>(sp => sp.GetRequiredService<SentenceStudio.Data.UserProfileRepository>());
            services.TryAddSingleton<SentenceStudio.Data.Stores.IUserProfileWriteStore>(sp => sp.GetRequiredService<SentenceStudio.Data.UserProfileRepository>());
            services.TryAddSingleton<SentenceStudio.Data.Stores.ISkillProfileEditStore>(sp => sp.GetRequiredService<SentenceStudio.Data.SkillProfileRepository>());
            _services = services.BuildServiceProvider();
        }

        /// <summary>Owner A studies the given languages; owner B studies Korean alone.</summary>
        internal static async Task<Fixture> CreateAsync(string studied, string? alsoStudied = null)
        {
            var fixture = new Fixture();
            using var scope = fixture._services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await db.Database.EnsureCreatedAsync();
            db.UserProfiles.AddRange(
                Seed(OwnerA, studied, alsoStudied is null ? null : studied + "," + alsoStudied),
                Seed(OwnerB, "Korean", null));
            await db.SaveChangesAsync();
            return fixture;
        }

        internal async Task StudyAsync(string owner, string language)
        {
            using var scope = _services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var profile = await db.UserProfiles.SingleAsync(row => row.Id == owner);
            profile.TargetLanguage = language;
            await db.SaveChangesAsync();
        }

        internal async Task<List<LearnerSetting>> RowsAsync(string owner, string? name = null)
        {
            using var scope = _services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            return await db.LearnerSettings.AsNoTracking()
                .Where(row => row.UserProfileId == owner && (name == null || row.Name == name)).ToListAsync();
        }

        private static UserProfile Seed(string id, string target, string? targets) => new()
        {
            Id = id, Name = id, Email = id + "@example.invalid", NativeLanguage = "English",
            TargetLanguage = target, TargetLanguages = targets, DisplayLanguage = "English",
            PreferredSessionMinutes = 20, CreatedAt = DateTime.UtcNow,
        };

        public void Dispose()
        {
            try
            {
                _services.Dispose();
                _connection.Dispose();
            }
            finally
            {
                var findings = _queryGuardFindings.Drain();
                if (findings.Count > 0)
                    throw new InvalidOperationException(
                        "A query evaluates a virtual or interface member on the client (see "
                        + "DeviceInterpreterQueryGuard): " + string.Join("; ", findings));
            }
        }
    }

    /// <summary>A phone's preferences: one set for the device, whoever is signed in.</summary>
    private sealed class InMemoryPreferences : IPreferencesService
    {
        private readonly Dictionary<string, object> _values = new(StringComparer.Ordinal);

        public T Get<T>(string key, T defaultValue) =>
            _values.TryGetValue(key, out var value) && value is T typed ? typed : defaultValue;

        public void Set<T>(string key, T value) => _values[key] = value!;

        public void Remove(string key) => _values.Remove(key);

        public void Clear() => _values.Clear();
    }
}
