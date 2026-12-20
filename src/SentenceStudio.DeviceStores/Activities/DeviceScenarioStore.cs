using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using SentenceStudio.Data;
using SentenceStudio.Data.Stores;
using SentenceStudio.DeviceData;
using SentenceStudio.Native.Device.Stores;
using SentenceStudio.Services;
using SentenceStudio.Services.Plans;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Device.Activities;

/// <summary>
/// <see cref="IScenarioStore"/> on the signed-in learner's device database: the built-ins and the
/// learner's own scenarios, as <see cref="ScenarioRepository"/> shows them. The built-ins are added
/// locally under their fixed IDs and never queued. The server holds scenarios read only for devices
/// (docs/sync-table-inventory.md, table 27), so a save or delete here is refused and logged, not
/// pretended.
/// </summary>
public sealed class DeviceScenarioStore(
    DeviceDatabases databases, IUserScopeProvider scope, ILogger<DeviceScenarioStore> logger) : IScenarioStore
{
    private readonly DeviceStoreAccess _access = new(databases, scope, logger);

    public async Task<List<ConversationScenario>> GetAllAsync() =>
        [.. (await VisibleAsync(nameof(GetAllAsync)).ConfigureAwait(false))
            .OrderByDescending(s => s.IsPredefined).ThenBy(s => s.Name, StringComparer.Ordinal)];

    public async Task<ConversationScenario?> GetByIdAsync(string id) =>
        (await VisibleAsync(nameof(GetByIdAsync)).ConfigureAwait(false)).FirstOrDefault(s => s.Id == id);

    public async Task<List<ConversationScenario>> GetPredefinedAsync() =>
        [.. (await VisibleAsync(nameof(GetPredefinedAsync)).ConfigureAwait(false))
            .Where(s => s.IsPredefined).OrderBy(s => s.Name, StringComparer.Ordinal)];

    public async Task<List<ConversationScenario>> GetUserScenariosAsync() =>
        [.. (await VisibleAsync(nameof(GetUserScenariosAsync)).ConfigureAwait(false))
            .Where(s => !s.IsPredefined).OrderBy(s => s.Name, StringComparer.Ordinal)];

    public async Task<ConversationScenario?> GetDefaultAsync()
    {
        var id = SyncIds.BuiltInScenario(ScenarioRepository.DefaultScenarioName);
        return (await VisibleAsync(nameof(GetDefaultAsync)).ConfigureAwait(false))
            .FirstOrDefault(s => s.IsPredefined && s.Id == id);
    }

    public async Task<ConversationScenario?> FindByNameAsync(string name)
    {
        var lower = name.ToLowerInvariant();
        return (await VisibleAsync(nameof(FindByNameAsync)).ConfigureAwait(false))
            .FirstOrDefault(s => s.Name.ToLowerInvariant().Contains(lower, StringComparison.Ordinal)
                || (s.NameKorean is not null && s.NameKorean.Contains(name, StringComparison.Ordinal)));
    }

    public async Task<int> AddMissingBuiltInsAsync(IReadOnlyList<ConversationScenario> builtIns)
    {
        foreach (var scenario in builtIns)
            if (!scenario.IsPredefined || !SyncIds.IsBuiltInScenario(scenario.Id))
                throw new ArgumentException("A built-in scenario needs its fixed ID.", nameof(builtIns));
        var database = await _access.DatabaseAsync(_access.ActiveOwner, nameof(AddMissingBuiltInsAsync), CancellationToken.None)
            .ConfigureAwait(false);
        if (database is null)
            return 0;
        return await database.WriteAsync(async (connection, transaction) =>
        {
            var now = DateTime.UtcNow;
            var added = 0;
            // INSERT OR IGNORE by the fixed ID: a second seeder, or a built-in that arrived by pull, is
            // never duplicated.
            foreach (var scenario in builtIns)
                added += await connection.ExecuteAsync(transaction,
                    """
                    INSERT OR IGNORE INTO "ConversationScenario" ("Id", "Name", "NameKorean", "PersonaName",
                        "PersonaDescription", "SituationDescription", "ConversationType", "QuestionBank", "IsPredefined",
                        "CreatedAt", "UpdatedAt", "UserProfileId")
                    VALUES (@id, @name, @nameKorean, @persona, @personaDescription, @situation, @type, @questions, 1,
                        @created, @now, NULL)
                    """, CancellationToken.None,
                    ("@id", scenario.Id), ("@name", scenario.Name), ("@nameKorean", scenario.NameKorean),
                    ("@persona", scenario.PersonaName), ("@personaDescription", scenario.PersonaDescription),
                    ("@situation", scenario.SituationDescription), ("@type", (int)scenario.ConversationType),
                    ("@questions", scenario.QuestionBank),
                    ("@created", scenario.CreatedAt == default ? now : scenario.CreatedAt), ("@now", now))
                    .ConfigureAwait(false);
            return added;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    public Task<string?> SaveAsync(ConversationScenario scenario)
    {
        logger.LogWarning("A scenario save on the device was refused: the server holds scenarios read only for devices.");
        return Task.FromResult<string?>(null);
    }

    public Task<bool> DeleteAsync(string id)
    {
        logger.LogWarning("A scenario delete on the device was refused: the server holds scenarios read only for devices.");
        return Task.FromResult(false);
    }

    /// <summary>The built-ins, and the signed-in learner's own; only the built-ins without one.</summary>
    private async Task<List<ConversationScenario>> VisibleAsync(string operation)
    {
        await using var connection = await _access.OpenAsync(_access.ActiveOwner, operation, CancellationToken.None).ConfigureAwait(false);
        if (connection is null)
            return [];
        return await connection.QueryAsync(
            "SELECT * FROM \"ConversationScenario\" WHERE \"IsPredefined\" = 1 OR \"UserProfileId\" = @owner",
            Read, CancellationToken.None, ("@owner", _access.ActiveOwner)).ConfigureAwait(false);
    }

    private static ConversationScenario Read(SqliteDataReader reader) => new()
    {
        Id = reader.Str("Id"),
        Name = reader.Str("Name"),
        NameKorean = reader.StrOrNull("NameKorean"),
        PersonaName = reader.Str("PersonaName"),
        PersonaDescription = reader.Str("PersonaDescription"),
        SituationDescription = reader.Str("SituationDescription"),
        ConversationType = (ConversationType)reader.Int("ConversationType"),
        QuestionBank = reader.StrOrNull("QuestionBank"),
        IsPredefined = reader.Bool("IsPredefined"),
        CreatedAt = reader.Time("CreatedAt"),
        UpdatedAt = reader.Time("UpdatedAt"),
        UserProfileId = reader.StrOrNull("UserProfileId"),
    };
}
