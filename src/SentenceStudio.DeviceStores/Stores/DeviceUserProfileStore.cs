using Microsoft.Extensions.Logging;
using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Data;
using SentenceStudio.Data.Stores;
using SentenceStudio.DeviceData;
using SentenceStudio.DeviceData.Sync;
using SentenceStudio.Services;
using SentenceStudio.Services.Plans;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Device.Stores;

/// <summary>
/// <see cref="IUserProfileStore"/> in plain SQL on the owner's device database. Writes queue their
/// rows in the outbox in the same transaction; they do not start a sync, the head's sync trigger does.
/// </summary>
public sealed partial class DeviceUserProfileStore(
    DeviceDatabases databases, IUserScopeProvider scope, ILogger<DeviceUserProfileStore> logger)
    : IUserProfileWriteStore
{
    private readonly DeviceStoreAccess _access = new(databases, scope, logger);

    public async Task<UserProfile?> GetByIdAsync(string id, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(id))
            return null;
        // A device holds one learner's profile per database, found by the profile's own ID.
        await using var connection = await _access.OpenAsync(id, nameof(GetByIdAsync), cancellationToken)
            .ConfigureAwait(false);
        if (connection is null)
            return null;
        return await connection.FirstOrDefaultAsync(
            "SELECT * FROM \"UserProfile\" WHERE \"Id\" = @id",
            DeviceRows.ReadUserProfile, cancellationToken, ("@id", id)).ConfigureAwait(false);
    }

    public async Task<LearnerSettingsOverview?> GetLanguageSettingsAsync(
        string? owner, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(owner))
        {
            logger.LogWarning("Per-language settings were not read: no owner.");
            return null;
        }
        await using var connection = await _access.OpenAsync(owner, nameof(GetLanguageSettingsAsync), cancellationToken)
            .ConfigureAwait(false);
        if (connection is null)
            return null;

        var profileRows = await connection.QueryAsync(
            """
            SELECT "NativeLanguage", "TargetLanguage", "TargetLanguages", "DisplayLanguage", "PreferredSessionMinutes"
            FROM "UserProfile" WHERE "Id" = @owner
            """,
            reader => (Native: reader.Str("NativeLanguage"), Target: reader.Str("TargetLanguage"),
                Targets: reader.StrOrNull("TargetLanguages"), Display: reader.StrOrNull("DisplayLanguage"),
                Minutes: reader.Int("PreferredSessionMinutes")),
            cancellationToken, ("@owner", owner)).ConfigureAwait(false);
        if (profileRows.Count == 0)
            return null;
        var profile = profileRows[0];

        var studied = LearnerProfileOptions.NormalizeLanguage(profile.Target);
        var stored = await connection.QueryAsync(
            """
            SELECT DISTINCT "Language" FROM "LearningResource"
            WHERE "UserProfileId" = @owner AND "IsSmartResource" = 0
              AND "Language" IS NOT NULL AND trim("Language") <> ''
            """,
            reader => reader.Str("Language"), cancellationToken, ("@owner", owner)).ConfigureAwait(false);
        var contentLanguages = stored.Select(language => language.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var languages = LearnerProfileOptions.StudyLanguages(studied, profile.Targets, contentLanguages);

        var rows = await connection.QueryAsync(
            "SELECT \"Id\", \"Language\", \"Name\", \"Value\" FROM \"LearnerSetting\" WHERE \"UserProfileId\" = @owner",
            reader => (Id: reader.Str("Id"), Language: reader.Str("Language"), Name: reader.Str("Name"),
                Value: reader.StrOrNull("Value")),
            cancellationToken, ("@owner", owner)).ConfigureAwait(false);
        // Only the row with the contract's ID for its language and name counts.
        var own = new LearnerSettingValues(rows
            .Where(row => !string.IsNullOrWhiteSpace(row.Name)
                && row.Id == SyncIds.LearnerSetting(owner, row.Language, row.Name))
            .Select(row => (row.Language, row.Name, row.Value)));
        return new LearnerSettingsOverview(
            profile.Native, studied, languages, profile.Display, profile.Minutes, own);
    }

    /// <summary>
    /// Gives <paramref name="language"/> its own value for a setting, or with a null
    /// <paramref name="value"/> takes it away (<c>LearnerSettingStore.SetAsync</c>). False, with
    /// nothing written, for an absent owner or what the settings list does not allow.
    /// </summary>
    public async Task<bool> SetLanguageSettingAsync(
        string? owner, string? language, string name, string? value,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(owner))
        {
            logger.LogWarning("A per-language setting was not saved: no owner.");
            return false;
        }
        var key = language is { Length: 0 } ? language : LearnerProfileOptions.NormalizeLanguage(language);
        if (!LearnerSettings.IsAcceptable(name, key, value))
        {
            logger.LogWarning(
                "A per-language setting was not saved: {Name} does not accept that language or value.", name);
            return false;
        }
        var database = await _access.DatabaseAsync(owner, nameof(SetLanguageSettingAsync), cancellationToken)
            .ConfigureAwait(false);
        if (database is null)
            return false;

        var id = SyncIds.LearnerSetting(owner, key, name);
        var changedAt = TimeProvider.System.GetUtcNow().UtcDateTime;
        await database.WriteAsync(async (connection, transaction) =>
        {
            var existing = await connection.QueryAsync(transaction,
                "SELECT \"Value\", \"UpdatedAt\" FROM \"LearnerSetting\" WHERE \"Id\" = @id AND \"UserProfileId\" = @owner",
                reader => (Value: reader.StrOrNull("Value"), UpdatedAt: reader.Time("UpdatedAt")),
                cancellationToken, ("@id", id), ("@owner", owner)).ConfigureAwait(false);
            if (existing.Count == 0)
            {
                // A reset writes a row too: another device may hold a value this one has not
                // downloaded, and only a row carries the reset to it.
                await connection.ExecuteAsync(transaction,
                    """
                    INSERT INTO "LearnerSetting" ("Id", "UserProfileId", "Language", "Name", "Value", "UpdatedAt")
                    VALUES (@id, @owner, @language, @name, @value, @at)
                    """, cancellationToken,
                    ("@id", id), ("@owner", owner), ("@language", key), ("@name", name), ("@value", value),
                    ("@at", changedAt)).ConfigureAwait(false);
                await DeviceOutbox.EnqueueRowAsync(connection, transaction, owner, "LearnerSetting", id,
                    [("Id", id), ("UserProfileId", owner), ("Language", key), ("Name", name), ("Value", value),
                     ("UpdatedAt", changedAt)], changedAt, cancellationToken).ConfigureAwait(false);
            }
            else if (existing[0].Value != value)
            {
                // A change after a row stamped by a faster clock must still be the later one.
                var stamp = changedAt > existing[0].UpdatedAt ? changedAt : existing[0].UpdatedAt.AddMilliseconds(1);
                await connection.ExecuteAsync(transaction,
                    "UPDATE \"LearnerSetting\" SET \"Value\" = @value, \"UpdatedAt\" = @at WHERE \"Id\" = @id AND \"UserProfileId\" = @owner",
                    cancellationToken, ("@value", value), ("@at", stamp), ("@id", id), ("@owner", owner))
                    .ConfigureAwait(false);
                await DeviceOutbox.EnqueueRowAsync(connection, transaction, owner, "LearnerSetting", id,
                    [("Value", value), ("UpdatedAt", stamp)], changedAt, cancellationToken).ConfigureAwait(false);
            }
        }, cancellationToken).ConfigureAwait(false);
        return true;
    }

    public async Task<bool> AddDeviceSettingsWhereAbsentAsync(
        string? owner, IReadOnlyCollection<(string Language, string Name, string Value)> values,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(owner))
        {
            logger.LogWarning("A device's settings were not moved to rows: no owner.");
            return false;
        }
        var database = await _access.DatabaseAsync(owner, nameof(AddDeviceSettingsWhereAbsentAsync), cancellationToken)
            .ConfigureAwait(false);
        if (database is null)
            return false;

        await database.WriteAsync(async (connection, transaction) =>
        {
            var held = (await connection.QueryAsync(transaction,
                "SELECT \"Id\" FROM \"LearnerSetting\" WHERE \"UserProfileId\" = @owner",
                reader => reader.Str("Id"), cancellationToken, ("@owner", owner)).ConfigureAwait(false))
                .ToHashSet(StringComparer.Ordinal);
            // Stamped at the start of time, so a value chosen anywhere since wins a sync.
            var changedAt = LearnerLevelBackfill.ChangedAt;
            var queuedAt = TimeProvider.System.GetUtcNow().UtcDateTime;
            foreach (var (language, name, value) in values)
            {
                var key = language is { Length: 0 } ? language : LearnerProfileOptions.NormalizeLanguage(language);
                if (!LearnerSettings.IsAcceptable(name, key, value))
                {
                    logger.LogWarning(
                        "A device's value for {Name} was not moved to a row: the list does not allow it.", name);
                    continue;
                }
                var id = SyncIds.LearnerSetting(owner, key, name);
                if (!held.Add(id))
                    continue;
                await connection.ExecuteAsync(transaction,
                    """
                    INSERT INTO "LearnerSetting" ("Id", "UserProfileId", "Language", "Name", "Value", "UpdatedAt")
                    VALUES (@id, @owner, @language, @name, @value, @at)
                    """, cancellationToken,
                    ("@id", id), ("@owner", owner), ("@language", key), ("@name", name), ("@value", value),
                    ("@at", changedAt)).ConfigureAwait(false);
                await DeviceOutbox.EnqueueRowAsync(connection, transaction, owner, "LearnerSetting", id,
                    [("Id", id), ("UserProfileId", owner), ("Language", key), ("Name", name), ("Value", value),
                     ("UpdatedAt", changedAt)],
                    queuedAt, cancellationToken).ConfigureAwait(false);
            }
        }, cancellationToken).ConfigureAwait(false);
        return true;
    }
}
