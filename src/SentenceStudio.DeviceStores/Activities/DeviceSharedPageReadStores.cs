using Microsoft.Extensions.Logging;
using SentenceStudio.Data.Stores;
using SentenceStudio.DeviceData;
using SentenceStudio.Native.Device.Stores;
using SentenceStudio.Services.Numbers;
using SentenceStudio.Services.Plans;
using SentenceStudio.Shared.Models.Numbers;

namespace SentenceStudio.Native.Device.Activities;

/// <summary>
/// <see cref="INumberDrillReadStore"/> on the device: the reference content from the embedded seed
/// (the device database holds none of it, as on the native heads) and the learner's own mastery rows.
/// </summary>
public sealed class DeviceNumberDrillReadStore(
    DeviceDatabases databases, IUserScopeProvider scope, ILogger<DeviceNumberDrillReadStore> logger)
    : INumberDrillReadStore
{
    private const string LanguageCode = "ko";
    private readonly DeviceStoreAccess _access = new(databases, scope, logger);

    public Task<List<NumberContext>> ListActiveContextsAsync(CancellationToken ct = default) =>
        Task.FromResult(NumberReferenceContent.Load(LanguageCode).Contexts
            .Where(c => c.IsActive).OrderBy(c => c.SortOrder)
            .Select(c => new NumberContext
            {
                Code = c.Code, DisplayName = c.DisplayName, Icon = c.Icon, DefaultSystem = c.DefaultSystem,
                SortOrder = c.SortOrder, IsActive = c.IsActive,
            }).ToList());

    public Task<List<NumberSubMode>> ListActiveSubModesAsync(int maxPhase, CancellationToken ct = default) =>
        Task.FromResult(NumberReferenceContent.Load(LanguageCode).SubModes
            .Where(m => m.IsActive && m.Phase <= maxPhase)
            .Select(m => new NumberSubMode { Code = m.Code, DisplayName = m.DisplayName, Phase = m.Phase, IsActive = m.IsActive })
            .ToList());

    public async Task<List<NumberMasteryProgress>> GetMasteryAsync(string userProfileId, string languageCode,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(userProfileId))
            return [];
        await using var connection = await _access.OpenAsync(userProfileId, nameof(GetMasteryAsync), ct).ConfigureAwait(false);
        if (connection is null)
            return [];
        return await connection.QueryAsync(
            "SELECT * FROM \"NumberMasteryProgress\" WHERE \"UserProfileId\" = @owner AND \"LanguageCode\" = @language",
            DeviceRows.ReadNumberMasteryProgress, ct, ("@owner", userProfileId), ("@language", languageCode))
            .ConfigureAwait(false);
    }
}

/// <summary><see cref="IDataHealthProbe"/> on the signed-in learner's device database.</summary>
public sealed class DeviceDataHealthProbe(
    DeviceDatabases databases, IUserScopeProvider scope, ILogger<DeviceDataHealthProbe> logger) : IDataHealthProbe
{
    private const string Provider = "SQLite (device database)";
    private readonly DeviceStoreAccess _access = new(databases, scope, logger);

    public async Task<DataHealthReport> CheckAsync(CancellationToken ct = default)
    {
        var owner = _access.ActiveOwner;
        await using var connection = await _access.OpenAsync(owner, nameof(CheckAsync), ct).ConfigureAwait(false);
        if (connection is null)
            return new(false, Provider, -1, [], -1, -1, -1, -1);
        async Task<int> CountAsync(string sql) =>
            (int)await connection.CountAsync(null, sql, ct, ("@owner", owner)).ConfigureAwait(false);
        var version = await CountAsync("PRAGMA user_version");
        return new(true, Provider,
            await CountAsync("SELECT COUNT(*) FROM sqlite_master WHERE type = 'table'"),
            [$"device schema {version}"], DeviceDatabase.SchemaVersion - version,
            await CountAsync("SELECT COUNT(*) FROM \"VocabularyWord\" WHERE \"UserProfileId\" = @owner"),
            await CountAsync("SELECT COUNT(DISTINCT \"VocabularyWordId\") FROM \"VocabularyProgress\" WHERE \"UserId\" = @owner"),
            await CountAsync("SELECT COUNT(*) FROM \"LearningResource\" WHERE \"UserProfileId\" = @owner"));
    }
}
