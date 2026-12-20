#if DEBUG
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Abstractions;
using SentenceStudio.DeviceData;
using SentenceStudio.Native.Device;
using SentenceStudio.Native.Tests;
using SentenceStudio.Services;
using SentenceStudio.Services.PlanGeneration;
using SentenceStudio.Services.Plans;
using SentenceStudio.Services.Progress;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.iOS.Tests;

/// <summary>
/// The iOS head's registrations for a Debug preview run (NativeServices.cs with no API origin),
/// platform services aside, over a real device database folder that survives a cold start.
/// </summary>
internal sealed class DevicePreviewHost : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"ios-preview-{Guid.NewGuid():N}");
    private readonly NativeSliceFixture.ScratchPreferences _preferences = new();
    // One plan clock for the host's life, across cold starts, so a seeded date is exact.
    private readonly DateTime _now = DateTime.UtcNow;
    private ServiceProvider _provider;

    public DevicePreviewHost()
    {
        Directory.CreateDirectory(_root);
        _provider = Build();
    }

    public IServiceProvider Provider => _provider;
    public NativeDashboardPresenter Dashboard => _provider.GetRequiredService<NativeDashboardPresenter>();
    public NativeQuizPresenter Quiz => _provider.GetRequiredService<NativeQuizPresenter>();

    /// <summary>A cold start: a new container over the same files and preferences, no active owner.</summary>
    public void Restart()
    {
        _provider.Dispose();
        SqliteConnection.ClearAllPools();
        _provider = Build();
    }

    public async Task<(PlanItemRow Item, SessionRow? Session)> RowsAsync(string owner, string planItemId)
    {
        await using var connection = await OpenAsync(owner);
        var item = Assert.Single(await connection.QueryAsync(
            "SELECT \"IsCompleted\", \"CompletedAt\" FROM \"DailyPlanCompletion\" WHERE \"UserProfileId\" = @owner AND \"PlanItemId\" = @item",
            reader => new PlanItemRow(reader.GetInt64(0) != 0, reader.IsDBNull(1) ? null : reader.GetString(1)),
            default, ("@owner", owner), ("@item", planItemId)));
        var session = (await connection.QueryAsync(
            """
            SELECT "Status", "StateJson" FROM "ActivitySession"
            WHERE "UserId" = @owner AND "ActivityType" = 'VocabularyReview'
            ORDER BY rowid DESC LIMIT 1
            """,
            reader => new SessionRow(Enum.Parse<ActivitySessionStatus>(reader.GetString(0)), reader.GetString(1)),
            default, ("@owner", owner))).SingleOrDefault();
        return (item, session);
    }

    public async Task<int> AttemptCountAsync(string owner)
    {
        await using var connection = await OpenAsync(owner);
        return (int)await connection.CountAsync(
            """
            SELECT COUNT(*) FROM "VocabularyLearningContext" c
            JOIN "VocabularyProgress" p ON p."Id" = c."VocabularyProgressId"
            WHERE p."UserId" = @owner
            """, default, ("@owner", owner));
    }

    public async Task<(string Native, string Target)> WordAsync(string owner, string wordId)
    {
        await using var connection = await OpenAsync(owner);
        return Assert.Single(await connection.QueryAsync(
            "SELECT \"NativeLanguageTerm\", \"TargetLanguageTerm\" FROM \"VocabularyWord\" WHERE \"Id\" = @id",
            reader => (reader.GetString(0), reader.GetString(1)), default, ("@id", wordId)));
    }

    public async Task<SqliteConnection> OpenAsync(string owner)
    {
        var database = await _provider.GetRequiredService<DeviceDatabases>().ForOwnerAsync(owner, default);
        return await database.OpenAsync(default);
    }

    public void Dispose()
    {
        _provider.Dispose();
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private ServiceProvider Build()
    {
        var services = new ServiceCollection();
        services.AddLogging(logging => logging.SetMinimumLevel(LogLevel.Warning));
        services.AddSingleton<IPreferencesService>(_preferences);
        services.AddSingleton<IConnectivityService>(new Offline());
        services.AddSingleton<IFileSystemService>(new Files(_root));
        services.AddSingleton<ISyncService, NoOpSyncService>();
        services.AddSingleton<DeviceUserScopeProvider>();
        services.AddSingleton<IUserScopeProvider>(sp => sp.GetRequiredService<DeviceUserScopeProvider>());
        services.AddTransient<IPlanDateContext>(_ => new PlanDateContext(TimeZoneInfo.Local, () => _now));
        services.AddSingleton<ProgressCacheService>();
        services.AddSingleton(sp => new DeterministicPlanBuilder(
            sp.GetRequiredService<SentenceStudio.Data.Stores.IUserProfileStore>(),
            sp.GetRequiredService<SentenceStudio.Data.Stores.ILearningResourceStore>(),
            sp.GetRequiredService<SentenceStudio.Data.Stores.ISkillProfileStore>(),
            sp.GetRequiredService<SentenceStudio.Data.Stores.IVocabularyProgressStore>(),
            sp.GetRequiredService<IPlanBuildQueries>(),
            sp,
            sp.GetRequiredService<ILogger<DeterministicPlanBuilder>>()));
        services.AddSingleton<IDeterministicPlanGenerator, DeterministicPlanGenerator>();
        services.AddSingleton<IPostLoginRouter, PostLoginRouter>();
        services.AddSingleton<VocabQuizLaunchValidator>();
        services.AddSingleton<SpeechVoicePreferences>();
        services.AddSingleton<VocabularyQuizPreferences>();
        services.AddSingleton<DeviceStudySettings>();
        services.AddSingleton<INativeQuizChoices, Adapters.NativeQuizChoicesAdapter>();
        services.AddSingleton<INativeQuizEligibility, Adapters.NativeQuizEligibilityAdapter>();
        services.AddSingleton<INativeQuizGrader, Adapters.NativeQuizGraderAdapter>();
        services.AddSentenceStudioNativeSliceCore();
        services.AddSingleton(sp => DeviceSyncRegistration.CreateDatabases(sp, Path.Combine(_root, "device")));
        services.AddDeviceSliceStores();
        services.AddDeviceStudyStores();
        services.AddDevicePlanStores();
        services.AddDeviceQuizStores();
        services.AddDeviceAnswerStores();
        services.AddDeviceProfileStores();
        services.AddDeviceLibraryStores();
        services.AddDeviceActivityStores();
        services.AddDeviceActivityTableStores();
        return services.BuildServiceProvider(validateScopes: true);
    }

    internal sealed record PlanItemRow(bool IsCompleted, string? CompletedAt);

    internal sealed record SessionRow(ActivitySessionStatus Status, string StateJson);

    private sealed class Offline : IConnectivityService
    {
        public bool IsInternetAvailable => false;
    }

    private sealed class Files(string root) : IFileSystemService
    {
        public string AppDataDirectory => root;
        public Task<Stream> OpenAppPackageFileAsync(string filename) => throw new NotSupportedException();
    }
}
#endif
