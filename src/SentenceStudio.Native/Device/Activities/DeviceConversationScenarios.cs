using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using SentenceStudio.DeviceData;
using SentenceStudio.Native.Device.Stores;
using SentenceStudio.Services;
using SentenceStudio.Services.Plans;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Device.Activities;

/// <summary>
/// <see cref="INativeConversationScenarios"/> in plain SQL on the owner's device database: the
/// built-in scenarios (fixed IDs on every client, never sent to the server) and the owner's own.
/// A device that holds none of the built-ins makes them, locally, from the same list the MAUI apps
/// seed (<c>ScenarioService.PredefinedScenarios</c>); nothing is queued. Built-ins first, then by name.
/// </summary>
public sealed class DeviceConversationScenarios(
    DeviceDatabases databases, IUserScopeProvider scope, NativeActivityOwner activeOwner,
    ILogger<DeviceConversationScenarios> logger, TimeProvider? clock = null) : INativeConversationScenarios
{
    private readonly DeviceStoreAccess _access = new(databases, scope, logger);
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    public async Task<IReadOnlyList<ConversationScenario>> GetAllAsync(string owner, CancellationToken cancellationToken)
    {
        if (!activeOwner.IsActive(owner))
            return [];
        var database = await _access.DatabaseAsync(owner, nameof(GetAllAsync), cancellationToken).ConfigureAwait(false);
        if (database is null)
            return [];
        await SeedBuiltInsAsync(database, cancellationToken).ConfigureAwait(false);
        if (!activeOwner.IsActive(owner))
            return [];
        await using var connection = await database.OpenAsync(cancellationToken).ConfigureAwait(false);
        var rows = await connection.QueryAsync(
            "SELECT * FROM \"ConversationScenario\" WHERE \"IsPredefined\" = 1 OR \"UserProfileId\" = @owner",
            Read, cancellationToken, ("@owner", owner)).ConfigureAwait(false);
        return [.. rows.OrderByDescending(s => s.IsPredefined).ThenBy(s => s.Name, StringComparer.Ordinal)];
    }

    // INSERT OR IGNORE by the fixed ID: a second seeder, or a scenario that arrived by pull, is never duplicated.
    private Task SeedBuiltInsAsync(DeviceDatabase database, CancellationToken cancellationToken) =>
        database.WriteAsync(async (connection, transaction) =>
        {
            var now = _clock.GetUtcNow().UtcDateTime;
            foreach (var scenario in SentenceStudio.Services.ScenarioService.PredefinedScenarios())
                await connection.ExecuteAsync(transaction,
                    """
                    INSERT OR IGNORE INTO "ConversationScenario" ("Id", "Name", "NameKorean", "PersonaName",
                        "PersonaDescription", "SituationDescription", "ConversationType", "QuestionBank", "IsPredefined",
                        "CreatedAt", "UpdatedAt", "UserProfileId")
                    VALUES (@id, @name, @nameKorean, @persona, @personaDescription, @situation, @type, @questions, 1,
                        @now, @now, NULL)
                    """, cancellationToken,
                    ("@id", scenario.Id), ("@name", scenario.Name), ("@nameKorean", scenario.NameKorean),
                    ("@persona", scenario.PersonaName), ("@personaDescription", scenario.PersonaDescription),
                    ("@situation", scenario.SituationDescription), ("@type", scenario.ConversationType),
                    ("@questions", scenario.QuestionBank), ("@now", now)).ConfigureAwait(false);
        }, cancellationToken);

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
