using System.Collections.Concurrent;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Data.Stores;
using SentenceStudio.DeviceData;
using SentenceStudio.Native.Device;
using SentenceStudio.Native.Device.Stores;
using SentenceStudio.Services;
using SentenceStudio.Services.Plans;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Tests.Device.Stores;

/// <summary>
/// One EF-created SQLite file with rows for two owners, read by the EF repositories and, as a
/// copy marked as schema version 1, by the device stores (a database file per owner, each copy
/// holding both owners' rows so only the owner filters keep them apart).
/// </summary>
internal sealed class DeviceStoreParityFixture : IDisposable
{
    public static readonly string OwnerA = "6b1f3c5e-0000-4000-8000-00000000000a";
    public static readonly string OwnerB = "6b1f3c5e-0000-4000-8000-00000000000b";
    public static readonly string Nobody = "6b1f3c5e-0000-4000-8000-0000000000ff";

    private readonly string _directory = Path.Combine(
        Path.GetTempPath(), "sentencestudio-device-stores", Guid.NewGuid().ToString("N"));
    private readonly string _efPath;
    private readonly ServiceProvider _ef;
    private readonly Preferences _preferences = new();
    public DeviceUserScopeProvider Scope { get; } = new();
    public DeviceDatabases Databases { get; }
    public DateTime Now { get; } = DateTime.UtcNow;

    public IUserProfileStore EfProfiles => _ef.GetRequiredService<UserProfileRepository>();
    public ILearningResourceStore EfResources => _ef.GetRequiredService<LearningResourceRepository>();
    public IVocabularyProgressStore EfProgress => _ef.GetRequiredService<VocabularyProgressRepository>();
    public ISkillProfileStore EfSkills => _ef.GetRequiredService<SkillProfileRepository>();
    public MountainWordRepository EfMountain => new MountainWordRepository(_ef, NullLogger<MountainWordRepository>.Instance);
    public UserProfileRepository EfProfileRepository => _ef.GetRequiredService<UserProfileRepository>();

    public DeviceUserProfileStore DeviceProfiles { get; }
    public IUserProfileStore DeviceProfilesPort => DeviceProfiles;
    public ILearningResourceStore DeviceResources { get; }
    public IVocabularyProgressStore DeviceProgress { get; }
    public ISkillProfileStore DeviceSkills { get; }

    public string DevicePath(string owner) =>
        Path.Combine(_directory, "device", Guid.Parse(owner).ToString("N"), DeviceDatabases.FileName);

    public DeviceStoreParityFixture()
    {
        Directory.CreateDirectory(_directory);
        _efPath = Path.Combine(_directory, "ef.sqlite");
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<ApplicationDbContext>(options =>
            options.UseSqlite($"Data Source={_efPath};Pooling=False")
                .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning)));
        services.AddSingleton<IPreferencesService>(_preferences);
        services.AddSingleton<IFileSystemService>(new Files(_directory));
        services.AddTransient<IPlanDateContext>(_ => new PlanDateContext(TimeZoneInfo.Utc));
        services.AddSingleton<UserProfileRepository>();
        services.AddSingleton<LearningResourceRepository>();
        services.AddSingleton<VocabularyProgressRepository>();
        services.AddSingleton<SkillProfileRepository>();
        _ef = services.BuildServiceProvider();

        using (var scope = _ef.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.Database.EnsureCreated();
            Seed(db);
        }
        Databases = new DeviceDatabases(Path.Combine(_directory, "device"), NullLoggerFactory.Instance);
        DeviceProfiles = new DeviceUserProfileStore(Databases, Scope, NullLogger<DeviceUserProfileStore>.Instance);
        DeviceResources = new DeviceLearningResourceStore(Databases, Scope, NullLogger<DeviceLearningResourceStore>.Instance);
        DeviceProgress = new DeviceVocabularyProgressStore(Databases, Scope,
            () => new PlanDateContext(TimeZoneInfo.Utc), NullLogger<DeviceVocabularyProgressStore>.Instance);
        DeviceSkills = new DeviceSkillProfileStore(Databases, Scope, NullLogger<DeviceSkillProfileStore>.Instance);
        CopyForDevice();
    }

    /// <summary>Makes the EF rows the device databases' rows again (a fresh copy per owner).</summary>
    private void CopyForDevice()
    {
        using (var connection = new SqliteConnection($"Data Source={_efPath};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = $"PRAGMA user_version = {DeviceDatabase.SchemaVersion};";
            command.ExecuteNonQuery();
        }
        foreach (var owner in new[] { OwnerA, OwnerB })
        {
            Directory.CreateDirectory(Path.GetDirectoryName(DevicePath(owner))!);
            File.Copy(_efPath, DevicePath(owner), overwrite: true);
            AddSyncTables(DevicePath(owner));
        }
    }

    // The EF file has every synced table; the device schema adds the sync tables, which its scripts
    // would create on a file below their versions.
    private static void AddSyncTables(string path)
    {
        using var connection = new SqliteConnection($"Data Source={path};Pooling=False");
        connection.Open();
        foreach (var (script, first) in new[]
                 {
                     ("001_initial", "CREATE TABLE \"_sync_outbox\""),
                     ("002_history_and_activity_tables", "CREATE TABLE \"_sync_catchup\""),
                 })
        {
            using var stream = typeof(DeviceDatabase).Assembly
                .GetManifestResourceStream($"SentenceStudio.DeviceData.Schema.{script}.sql")!;
            var text = new StreamReader(stream).ReadToEnd();
            using var command = connection.CreateCommand();
            command.CommandText = text[text.IndexOf(first, StringComparison.Ordinal)..];
            command.ExecuteNonQuery();
        }
    }

    public void Activate(string? owner)
    {
        Scope.SetActiveUser(owner);
        if (owner is null)
            _preferences.Remove(ActiveProfile.PreferenceKey);
        else
            _preferences.Set(ActiveProfile.PreferenceKey, owner);
    }

    public async Task<List<T>> EfQueryAsync<T>(Func<ApplicationDbContext, Task<List<T>>> query)
    {
        using var scope = _ef.CreateScope();
        return await query(scope.ServiceProvider.GetRequiredService<ApplicationDbContext>());
    }

    public async Task<List<T>> DeviceQueryAsync<T>(string owner, string sql, Func<SqliteDataReader, T> map)
    {
        var database = await Databases.ForOwnerAsync(owner, default);
        await using var connection = await database.OpenAsync(default);
        return await connection.QueryAsync(sql, map, default);
    }

    private void Seed(ApplicationDbContext db)
    {
        var t = new DateTime(2026, 9, 1, 8, 0, 0, DateTimeKind.Utc);
        db.UserProfiles.AddRange(
            new UserProfile
            {
                Id = OwnerA, Name = "A", Email = "a@example.invalid", NativeLanguage = "English",
                TargetLanguage = "Korean", TargetLanguages = "Korean,German", DisplayLanguage = "English",
                PreferredSessionMinutes = 25, CreatedAt = t,
            },
            new UserProfile
            {
                Id = OwnerB, Name = "B", Email = "b@example.invalid", NativeLanguage = "English",
                TargetLanguage = "German", PreferredSessionMinutes = 15, CreatedAt = t,
                LearningMode = LearningMode.PracticeLed,
            });

        LearningResource Resource(string id, string owner, string? language, string type, int day, bool smart = false,
            string? title = null) => new()
            {
                Id = id, UserProfileId = owner, Language = language, MediaType = type, IsSmartResource = smart,
                Title = title ?? id, SmartResourceType = smart ? "DailyReview" : null,
                CreatedAt = t.AddDays(day), UpdatedAt = t.AddDays(day),
            };
        db.LearningResources.AddRange(
            Resource("r1", OwnerA, "Korean", "Vocabulary List", 1),
            Resource("r2", OwnerA, "Korean", "Podcast", 3),
            Resource("r3", OwnerA, "German", "Vocabulary List", 4),
            Resource("rs", OwnerA, "German", "Vocabulary List", 5, smart: true, title: "Daily Review"),
            Resource("r4", OwnerA, " korean ", "Vocabulary List", 2),
            Resource("b1", OwnerB, "German", "Vocabulary List", 1));

        VocabularyWord Word(string id, string owner, string? language, string term) => new()
        {
            Id = id, UserProfileId = owner, Language = language, TargetLanguageTerm = term,
            NativeLanguageTerm = "native-" + term, Lemma = term, Tags = "tag", MnemonicText = "m-" + term,
            LexicalUnitType = LexicalUnitType.Word, PartOfSpeech = VocabularyPartOfSpeech.Noun,
            CreatedAt = t, UpdatedAt = t.AddHours(1),
        };
        db.VocabularyWords.AddRange(
            Word("w1", OwnerA, "Korean", "w1"), Word("w2", OwnerA, null, "w2"), Word("w3", OwnerA, null, "w3"),
            Word("w4", OwnerA, "German", "w4"), Word("w5", OwnerA, "Korean", "w5"), Word("w6", OwnerA, "Korean", "w6"),
            Word("w7", OwnerA, "", "w7"), Word("w8", OwnerA, "Korean", "w8"), Word("w9", OwnerA, "Korean", "w9"),
            Word("w10", OwnerA, "Korean", "w10"), Word("w11", OwnerA, " Korean", "w11"),
            Word("bw1", OwnerB, "German", "bw1"), Word("bw2", OwnerB, "Korean", "bw2"));
        var maps = new (string Resource, string Word)[]
        {
            ("r1", "w1"), ("r2", "w1"), ("rs", "w1"), ("r1", "w2"), ("r3", "w3"), ("r1", "w4"), ("rs", "w6"),
            ("rs", "w7"), ("r4", "w7"), ("r1", "w8"), ("r1", "w9"), ("r1", "w10"), ("r2", "w10"), ("r2", "w11"),
            ("b1", "bw1"), ("r1", "bw1"), ("b1", "bw2"),
        };
        db.ResourceVocabularyMappings.AddRange(maps.Select(m => new ResourceVocabularyMapping
        {
            Id = $"m-{m.Resource}-{m.Word}", ResourceId = m.Resource, VocabularyWordId = m.Word,
        }));

        var ago = (int days) => Now.AddDays(-days);
        VocabularyProgress Progress(string id, string owner, string word, float mastery, int attempts, int correct,
            int streak, DateTime? next, int practicedDaysAgo, VerificationStatus mark = VerificationStatus.None) => new()
            {
                Id = id, UserId = owner, VocabularyWordId = word, MasteryScore = mastery, TotalAttempts = attempts,
                CorrectAttempts = correct, ProductionInStreak = streak, CurrentStreak = streak, NextReviewDate = next,
                LastPracticedAt = ago(practicedDaysAgo), FirstSeenAt = ago(30), CreatedAt = ago(30), UpdatedAt = ago(1),
                VerificationState = mark, ReviewInterval = 3, EaseFactor = 2.2f, ExposureCount = 2,
                LastExposedAt = ago(2), QuizProductionDemonstrations = 1,
            };
        db.VocabularyProgresses.AddRange(
            Progress("p1", OwnerA, "w1", 0.3f, 5, 3, 0, ago(5), 1),
            Progress("p2", OwnerA, "w2", 0.9f, 8, 7, 3, ago(5), 1),
            Progress("p3", OwnerA, "w5", 0.2f, 3, 1, 0, ago(5), 1),
            Progress("p4", OwnerA, "w8", 0, 0, 0, 0, null, 40),
            Progress("p5", OwnerA, "w4", 0.2f, 2, 1, 0, ago(5), 1),
            Progress("p6", OwnerA, "w7", 0.2f, 2, 1, 0, Now.AddDays(10), 20),
            Progress("p7", OwnerA, "w6", 0.1f, 1, 1, 0, null, 3, VerificationStatus.Confirmed),
            Progress("p8", OwnerA, "w9", 0.1f, 2, 1, 0, ago(2), 9),
            Progress("bp1", OwnerB, "bw1", 0.4f, 4, 2, 0, ago(5), 1));
        db.VocabularyLearningContexts.AddRange(
            new VocabularyLearningContext
            {
                Id = "c1", VocabularyProgressId = "p1", LearningResourceId = "r1", Activity = "VocabularyQuiz",
                InputMode = "TextEntry", WasCorrect = true, DifficultyScore = 0.6f, ResponseTimeMs = 900,
                LearnedAt = ago(1), CreatedAt = ago(1), UpdatedAt = ago(1),
            },
            new VocabularyLearningContext
            {
                Id = "c2", VocabularyProgressId = "p1", LearningResourceId = null, Activity = "Reading",
                InputMode = "Lookup", WasCorrect = false, LearnedAt = ago(2), CreatedAt = ago(2), UpdatedAt = ago(2),
            });

        SkillProfile Skill(string id, string owner, string language, bool archived = false) => new()
        {
            Id = id, UserProfileId = owner, Language = language, Title = id, Description = "d-" + id,
            IsArchived = archived, CreatedAt = t, UpdatedAt = t.AddDays(1),
        };
        db.SkillProfiles.AddRange(
            Skill("s1", OwnerA, "Korean"), Skill("s2", OwnerA, " korean "), Skill("s3", OwnerA, "Korean", archived: true),
            Skill("s4", OwnerA, "German"), Skill("s5", OwnerB, "German"), Skill("s6", OwnerB, "Korean"));

        db.LearnerSettings.AddRange(
            new LearnerSetting
            {
                Id = SyncIds.LearnerSetting(OwnerA, "Korean", "quiz.direction"), UserProfileId = OwnerA,
                Language = "Korean", Name = "quiz.direction", Value = "Mixed", UpdatedAt = t,
            },
            // A row whose ID is not the contract's does not count.
            new LearnerSetting
            {
                Id = "stray", UserProfileId = OwnerA, Language = "German", Name = "quiz.direction",
                Value = "Mixed", UpdatedAt = t,
            },
            new LearnerSetting
            {
                Id = SyncIds.LearnerSetting(OwnerB, "German", "quiz.direction"), UserProfileId = OwnerB,
                Language = "German", Name = "quiz.direction", Value = "TargetToNative", UpdatedAt = t,
            });
        db.SaveChanges();
        // A word recorded to no one is no one's (the save guard refuses it, so clear it after).
        NativeSliceFixture.RecordToNoOneAsync(db, "w9").GetAwaiter().GetResult();
    }

    public void Dispose()
    {
        _ef.Dispose();
        Databases.Dispose();
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_directory, recursive: true); } catch (IOException) { }
    }

    private sealed class Files(string path) : IFileSystemService
    {
        public string AppDataDirectory => path;
        public Task<Stream> OpenAppPackageFileAsync(string filename) => throw new NotSupportedException();
    }

    private sealed class Preferences : IPreferencesService
    {
        private readonly ConcurrentDictionary<string, object> _values = new();
        public T Get<T>(string key, T defaultValue) =>
            _values.TryGetValue(key, out var value) && value is T typed ? typed : defaultValue;
        public void Set<T>(string key, T value) => _values[key] = value!;
        public void Remove(string key) => _values.TryRemove(key, out _);
        public void Clear() => _values.Clear();
    }
}
