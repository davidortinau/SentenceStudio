using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Abstractions;
using SentenceStudio.Application.Vocabulary;
using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Data;
using SentenceStudio.Data.Stores;
using SentenceStudio.DeviceData;
using SentenceStudio.Native.Adapters;
using SentenceStudio.Native.Device;
using SentenceStudio.Services.PlanGeneration;
using SentenceStudio.Services.Plans;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Tests.Device.Plans;

/// <summary>
/// The device build's plan wiring on a scratch folder of per-owner device databases: the real
/// planner, generator, copy, device plan queries and plan service, with the stores the planner
/// reads through as in-memory fakes (their SQL forms are another suite's).
/// </summary>
internal sealed class DevicePlanHost : IDisposable
{
    public static readonly DateTime Today = new(2026, 9, 28, 0, 0, 0, DateTimeKind.Utc);

    private readonly ServiceProvider _provider;

    public DevicePlanHost()
    {
        Root = Path.Combine(Path.GetTempPath(), "ss-device-plans-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(sp => new DeviceDatabases(Root, sp.GetRequiredService<ILoggerFactory>()));
        services.AddSingleton<IUserProfileStore>(Stores);
        services.AddSingleton<ILearningResourceStore>(Stores);
        services.AddSingleton<ISkillProfileStore>(Stores);
        services.AddSingleton<IVocabularyProgressStore>(Stores);
        services.AddTransient<IPlanDateContext>(_ => new PlanDateContext(TimeZoneInfo.Utc, () => NowUtc));
        services.AddSingleton<DeterministicPlanBuilder>();
        services.AddSingleton<IDeterministicPlanGenerator, DeterministicPlanGenerator>();
        services.AddSingleton<IPlanCopyProvider, EnglishPlanCopyProvider>();
        services.AddSingleton<NativePlanLeaseFactory>();
        services.AddSingleton<IUserScopeProvider>(ActiveOwner);
        services.AddSingleton<IPreferencesService>(Preferences);
        services.AddSingleton<NativePlanCreationAdapter>();
        services.AddDevicePlanStores();
        _provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true });
    }

    public string Root { get; }
    public DateTime NowUtc { get; set; } = Today.AddHours(10);
    public FakePlanStores Stores { get; } = new();
    public TestOwnerScope ActiveOwner { get; } = new();
    public TestPreferences Preferences { get; } = new();
    public IServiceProvider Provider => _provider;

    public NativePlanLease Lease(string owner) =>
        _provider.GetRequiredService<NativePlanLeaseFactory>().ForOwner(owner);

    public NativePlanCreationAdapter Creation => _provider.GetRequiredService<NativePlanCreationAdapter>();

    public Task<DeviceDatabase> DatabaseAsync(string owner) =>
        _provider.GetRequiredService<DeviceDatabases>().ForOwnerAsync(owner, CancellationToken.None);

    public void Activate(string owner)
    {
        ActiveOwner.Owner = owner;
        Preferences.Set(SentenceStudio.Services.ActiveProfile.PreferenceKey, owner);
    }

    /// <summary>
    /// An owner with a Korean profile row on their device, a video resource with a transcript,
    /// a skill and <paramref name="dueWords"/> words due today.
    /// </summary>
    public async Task SeedOwnerAsync(string owner, string language = "Korean", int dueWords = 6)
    {
        var profile = new UserProfile { Id = owner, TargetLanguage = language, PreferredSessionMinutes = 30 };
        Stores.Profiles[owner] = profile;
        var resource = new LearningResource
        {
            Id = "res-" + owner[..8],
            Title = "Episode",
            MediaType = "Video",
            MediaUrl = "https://example.invalid/watch",
            Transcript = "안녕하세요",
            Language = language,
            UserProfileId = owner,
        };
        Stores.Resources[owner] = [resource];
        Stores.Skills[owner] = [new SkillProfile { Id = "skill-" + owner[..8], Title = "Basics", Language = language, UserProfileId = owner }];
        Stores.Due[owner] = Enumerable.Range(0, dueWords).Select(i =>
        {
            var word = new VocabularyWord
            {
                Id = $"word-{owner[..8]}-{i}",
                TargetLanguageTerm = "단어" + i,
                NativeLanguageTerm = "word " + i,
                Language = language,
                UserProfileId = owner,
            };
            return new VocabularyProgress
            {
                VocabularyWordId = word.Id,
                UserId = owner,
                VocabularyWord = word,
                TotalAttempts = 2,
                CorrectAttempts = 1,
                NextReviewDate = Today.AddDays(-1),
            };
        }).ToList();

        var database = await DatabaseAsync(owner);
        await database.WriteAsync((connection, transaction) => connection.ExecuteAsync(transaction,
            """
            INSERT INTO "UserProfile" ("Id", "NativeLanguage", "TargetLanguage", "PreferredSessionMinutes", "CreatedAt")
            VALUES (@id, 'English', @language, 30, @at)
            """, CancellationToken.None, ("@id", owner), ("@language", language), ("@at", Today)),
            CancellationToken.None);
    }

    public void Dispose()
    {
        _provider.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (IOException)
        {
            // A scratch folder left behind does not change a result.
        }
    }
}

internal sealed class TestOwnerScope : IUserScopeProvider
{
    public string? Owner { get; set; }

    public string UserProfileId => Owner ?? throw new UnauthorizedAccessException("No active owner.");

    public bool TryGetUserProfileId(out string userProfileId)
    {
        userProfileId = Owner ?? string.Empty;
        return Owner is not null;
    }
}

internal sealed class TestPreferences : IPreferencesService
{
    private readonly Dictionary<string, object?> _values = new(StringComparer.Ordinal);

    public T Get<T>(string key, T defaultValue) =>
        _values.TryGetValue(key, out var value) && value is T typed ? typed : defaultValue;

    public void Set<T>(string key, T value) => _values[key] = value;

    public void Remove(string key) => _values.Remove(key);

    public void Clear() => _values.Clear();
}

/// <summary>The stores the planner reads, in memory and per owner.</summary>
internal sealed class FakePlanStores : IUserProfileStore, ILearningResourceStore, ISkillProfileStore, IVocabularyProgressStore
{
    public Dictionary<string, UserProfile> Profiles { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, List<LearningResource>> Resources { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, List<SkillProfile>> Skills { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, List<VocabularyProgress>> Due { get; } = new(StringComparer.Ordinal);

    public Task<UserProfile?> GetByIdAsync(string id, CancellationToken cancellationToken = default) =>
        Task.FromResult(Profiles.GetValueOrDefault(id));

    public Task<LearnerSettingsOverview?> GetLanguageSettingsAsync(string? owner, CancellationToken cancellationToken = default) =>
        Task.FromResult<LearnerSettingsOverview?>(null);

    public Task<bool> SetLanguageSettingAsync(string? owner, string? language, string name, string? value,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<bool> AddDeviceSettingsWhereAbsentAsync(string? owner,
        IReadOnlyCollection<(string Language, string Name, string Value)> values, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<List<LearningResource>> GetResourcesInTargetLanguageAsync(
        string? userProfileId = null, string? filterType = null, CancellationToken cancellationToken = default) =>
        Task.FromResult(Resources.GetValueOrDefault(userProfileId ?? string.Empty)?.ToList() ?? []);

    public Task<List<VocabularyWord>> GetVocabularyWordsInTargetLanguageAsync(
        string? userProfileId = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task<List<VocabularyWord>> GetAllVocabularyWordsWithResourcesAsync(string? userProfileId = null) =>
        throw new NotSupportedException();

    public Task<LearningResource?> GetResourceAsync(string resourceId, string? userProfileId = null) =>
        throw new NotSupportedException();

    public Task<List<SkillProfile>> ListInTargetLanguageAsync(
        string? userProfileId = null, CancellationToken cancellationToken = default) =>
        Task.FromResult(Skills.GetValueOrDefault(userProfileId ?? string.Empty)?.ToList() ?? []);

    public Task<SkillProfile?> GetAsync(string skillId, string? userProfileId = null, bool includeArchived = false) =>
        Task.FromResult(Skills.GetValueOrDefault(userProfileId ?? string.Empty)?.FirstOrDefault(skill => skill.Id == skillId));

    public Task<SkillProfile?> GetSkillProfileAsync(string skillID, string? userProfileId = null, bool includeArchived = false) =>
        GetAsync(skillID, userProfileId, includeArchived);

    public Task<(int New, int Learning, int Familiar, int Review, int Known)> GetVocabSummaryCountsAsync(string userId = "") =>
        throw new NotSupportedException();

    public Task<double> GetSuccessRate7dAsync(string userId = "") => throw new NotSupportedException();

    public Task<List<VocabularyProgress>> GetDueVocabularyAsync(DateTime asOfDate, string userId = "") =>
        Task.FromResult(Due.GetValueOrDefault(userId)?.ToList() ?? []);

    public Task<List<VocabularyProgress>> GetUnseenMappedVocabularyAsync(
        string userId = "", int limit = 15, CancellationToken ct = default) => Task.FromResult(new List<VocabularyProgress>());

    public Task<IReadOnlyDictionary<string, ResourceWordStats>> GetResourceWordStatsAsync(string userProfileId,
        IReadOnlyCollection<string> resourceIds, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<List<VocabularyProgress>> GetByWordIdsForUserAsync(List<string> vocabularyWordIds, string? userId = null) =>
        throw new NotSupportedException();

    public Task<LearningMode> GetLearningModeAsync(string userId = "", CancellationToken ct = default) =>
        throw new NotSupportedException();
}
