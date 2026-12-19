using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using SentenceStudio.DeviceData;
using SentenceStudio.DeviceData.Sync;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Device.Stores;

// Skill lists and writes (ISkillProfileEditStore). A skill is an editable row (ordered by UpdatedAt),
// so a write queues row.upsert and a removal row.delete.
public sealed partial class DeviceSkillProfileStore
{
    private const string Table = "SkillProfile";

    public async Task<List<SkillProfile>> ListAsync(string? userProfileId = null, bool includeArchived = false)
    {
        var owner = _access.Resolve(userProfileId);
        await using var connection = await _access.OpenAsync(owner, nameof(ListAsync), default).ConfigureAwait(false);
        if (connection is null)
            return [];
        return await connection.QueryAsync(
            """
            SELECT * FROM "SkillProfile"
            WHERE "UserProfileId" = @owner AND (@archived = 1 OR "IsArchived" = 0)
            """,
            DeviceRows.ReadSkillProfile, default, ("@owner", owner), ("@archived", includeArchived)).ConfigureAwait(false);
    }

    public async Task<string> SaveAsync(SkillProfile item, string? userProfileId = null, bool triggerSync = true)
    {
        ArgumentNullException.ThrowIfNull(item);
        var owner = _access.Resolve(userProfileId);
        var database = await _access.DatabaseAsync(owner, nameof(SaveAsync), default).ConfigureAwait(false);
        if (database is null)
            return string.Empty;

        try
        {
        return await database.WriteAsync(async (connection, transaction) =>
        {
            var at = TimeProvider.System.GetUtcNow().UtcDateTime;
            var rows = await connection.QueryAsync(transaction,
                "SELECT \"UserProfileId\", \"UpdatedAt\" FROM \"SkillProfile\" WHERE \"Id\" = @id",
                reader => (Owner: reader.StrOrNull("UserProfileId"), UpdatedAt: reader.Time("UpdatedAt")),
                default, ("@id", item.Id)).ConfigureAwait(false);
            if (rows.Count > 0 && rows[0].Owner != owner)
            {
                logger.LogWarning("SaveAsync refused an unowned skill profile.");
                return string.Empty;
            }
            if (item.CreatedAt == default)
                item.CreatedAt = at;
            // An edit after a row stamped by a faster clock must still be the later one.
            item.UpdatedAt = rows.Count > 0 && rows[0].UpdatedAt >= at ? rows[0].UpdatedAt.AddMilliseconds(1) : at;
            item.UserProfileId = owner;
            if (rows.Count == 0)
            {
                await connection.ExecuteAsync(transaction,
                    """
                    INSERT INTO "SkillProfile" ("Id", "Title", "Description", "Language", "UserProfileId", "IsArchived", "CreatedAt", "UpdatedAt")
                    VALUES (@id, @title, @description, @language, @owner, @archived, @created, @updated)
                    """, default, ("@id", item.Id), ("@title", item.Title), ("@description", item.Description),
                    ("@language", item.Language), ("@owner", owner), ("@archived", item.IsArchived),
                    ("@created", item.CreatedAt), ("@updated", item.UpdatedAt)).ConfigureAwait(false);
                await DeviceOutbox.EnqueueRowAsync(connection, transaction, owner, Table, item.Id,
                    [("Id", item.Id), ("Title", item.Title), ("Description", item.Description),
                     ("Language", item.Language), ("UserProfileId", owner), ("IsArchived", item.IsArchived),
                     ("CreatedAt", item.CreatedAt), ("UpdatedAt", item.UpdatedAt)], at, default).ConfigureAwait(false);
                return item.Id;
            }

            // Only what changed goes to the server, so another device's edit of another field stands.
            var before = await connection.FirstOrDefaultAsync(transaction,
                "SELECT * FROM \"SkillProfile\" WHERE \"Id\" = @id", DeviceRows.ReadSkillProfile, default,
                ("@id", item.Id)).ConfigureAwait(false);
            var changed = new List<(string Column, object? Value)>();
            if (before!.Title != item.Title) changed.Add(("Title", item.Title));
            if (before.Description != item.Description) changed.Add(("Description", item.Description));
            if (before.Language != item.Language) changed.Add(("Language", item.Language));
            if (before.IsArchived != item.IsArchived) changed.Add(("IsArchived", item.IsArchived));
            await connection.ExecuteAsync(transaction,
                """
                UPDATE "SkillProfile" SET "Title" = @title, "Description" = @description, "Language" = @language,
                    "IsArchived" = @archived, "CreatedAt" = @created, "UpdatedAt" = @updated
                WHERE "Id" = @id AND "UserProfileId" = @owner
                """, default, ("@title", item.Title), ("@description", item.Description), ("@language", item.Language),
                ("@archived", item.IsArchived), ("@created", item.CreatedAt), ("@updated", item.UpdatedAt),
                ("@id", item.Id), ("@owner", owner)).ConfigureAwait(false);
            changed.Add(("UpdatedAt", item.UpdatedAt));
            await DeviceOutbox.EnqueueRowAsync(connection, transaction, owner, Table, item.Id, changed, at, default)
                .ConfigureAwait(false);
            return item.Id;
        }, default).ConfigureAwait(false);
        }
        catch (SqliteException ex)
        {
            logger.LogError(ex, "Error occurred in SaveAsync");
            return string.Empty;
        }
    }

    public async Task<int> DeleteAsync(SkillProfile item, string? userProfileId = null)
    {
        ArgumentNullException.ThrowIfNull(item);
        var owner = _access.Resolve(userProfileId);
        var database = await _access.DatabaseAsync(owner, nameof(DeleteAsync), default).ConfigureAwait(false);
        if (database is null)
            return 0;
        try
        {
        return await database.WriteAsync(async (connection, transaction) =>
        {
            var removed = await connection.ExecuteAsync(transaction,
                "DELETE FROM \"SkillProfile\" WHERE \"Id\" = @id AND \"UserProfileId\" = @owner", default,
                ("@id", item.Id), ("@owner", owner)).ConfigureAwait(false);
            if (removed == 0)
            {
                logger.LogWarning("DeleteAsync refused a missing or unowned skill profile.");
                return 0;
            }
            await DeviceOutbox.EnqueueDeleteAsync(connection, transaction, owner, Table, item.Id,
                TimeProvider.System.GetUtcNow().UtcDateTime, default).ConfigureAwait(false);
            return removed;
        }, default).ConfigureAwait(false);
        }
        catch (SqliteException ex)
        {
            logger.LogError(ex, "Error occurred in DeleteAsync");
            return -1;
        }
    }

    public async Task<int> SetArchivedAsync(string skillId, bool isArchived, string? userProfileId = null)
    {
        var owner = _access.Resolve(userProfileId);
        var database = await _access.DatabaseAsync(owner, nameof(SetArchivedAsync), default).ConfigureAwait(false);
        if (database is null)
            return 0;
        try
        {
            return await database.WriteAsync(async (connection, transaction) =>
            {
                var rows = await connection.QueryAsync(transaction,
                    "SELECT \"IsArchived\", \"UpdatedAt\" FROM \"SkillProfile\" WHERE \"Id\" = @id AND \"UserProfileId\" = @owner",
                    reader => (Archived: reader.Bool("IsArchived"), UpdatedAt: reader.Time("UpdatedAt")), default,
                    ("@id", skillId), ("@owner", owner)).ConfigureAwait(false);
                if (rows.Count == 0)
                {
                    logger.LogWarning("SetArchivedAsync refused a missing or unowned skill profile.");
                    return 0;
                }
                if (rows[0].Archived == isArchived)
                    return 0;
                var at = TimeProvider.System.GetUtcNow().UtcDateTime;
                var stamp = rows[0].UpdatedAt >= at ? rows[0].UpdatedAt.AddMilliseconds(1) : at;
                await connection.ExecuteAsync(transaction,
                    "UPDATE \"SkillProfile\" SET \"IsArchived\" = @archived, \"UpdatedAt\" = @at WHERE \"Id\" = @id AND \"UserProfileId\" = @owner",
                    default, ("@archived", isArchived), ("@at", stamp), ("@id", skillId), ("@owner", owner))
                    .ConfigureAwait(false);
                await DeviceOutbox.EnqueueRowAsync(connection, transaction, owner, Table, skillId,
                    [("IsArchived", isArchived), ("UpdatedAt", stamp)], at, default).ConfigureAwait(false);
                return 1;
            }, default).ConfigureAwait(false);
        }
        catch (SqliteException ex)
        {
            logger.LogError(ex, "Error occurred in SetArchivedAsync");
            return -1;
        }
    }
}
