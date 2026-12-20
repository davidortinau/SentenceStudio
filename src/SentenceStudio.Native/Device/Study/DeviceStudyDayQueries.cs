using Microsoft.Extensions.Logging;
using SentenceStudio.DeviceData;
using SentenceStudio.DeviceData.Sync;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Device.Study;

/// <summary>
/// The Study day's reads and the Recent write in plain SQL on the owner's device database, with no
/// plan lease: the native Study screen reaches them through <see cref="DeviceNativeStudyQueries"/>
/// and the shared Study page through <see cref="DeviceStudyDayStore"/>. Every query filters by owner.
/// </summary>
internal sealed class DeviceStudyDayQueries(DeviceDatabases databases, ILogger logger)
{
    private readonly DeviceStudyAccess _access = new(databases, logger);

    public async Task<string?> GetTargetLanguageAsync(
        string owner, CancellationToken cancellationToken)
    {
        await using var connection = await _access.OpenAsync(owner, nameof(GetTargetLanguageAsync), cancellationToken)
            .ConfigureAwait(false);
        return connection is null
            ? null
            : await DeviceStudyAccess.TargetLanguageAsync(connection, owner, cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> HasStudyContentAsync(
        string owner, string language, CancellationToken cancellationToken)
    {
        await using var connection = await _access.OpenAsync(owner, nameof(HasStudyContentAsync), cancellationToken)
            .ConfigureAwait(false);
        if (connection is null)
            return false;
        var key = DeviceStudyAccess.LanguageKey(language);
        return await connection.ExistsAsync(
            """
            SELECT 1 FROM "LearningResource"
            WHERE "UserProfileId" = @owner AND "IsSmartResource" = 0
              AND (@key IS NULL OR lower(trim("Language")) = @key)
            """, cancellationToken, ("@owner", owner), ("@key", key)).ConfigureAwait(false)
            || await connection.ExistsAsync(
            """
            SELECT 1 FROM "SkillProfile"
            WHERE "UserProfileId" = @owner AND (@key IS NULL OR lower(trim("Language")) = @key)
            """, cancellationToken, ("@owner", owner), ("@key", key)).ConfigureAwait(false)
            || await connection.ExistsAsync(
            $"""
            SELECT 1 FROM "VocabularyWord" w
            WHERE w."UserProfileId" = @owner AND {DeviceStudyAccess.WordInLanguage("w")}
            """, cancellationToken, ("@owner", owner), ("@key", key)).ConfigureAwait(false);
    }

    public async Task<NativeStudyProfile?> GetStudyProfileAsync(
        string owner, CancellationToken cancellationToken)
    {
        await using var connection = await _access.OpenAsync(owner, nameof(GetStudyProfileAsync), cancellationToken)
            .ConfigureAwait(false);
        if (connection is null)
            return null;
        return await connection.FirstOrDefaultAsync(
            """
            SELECT "Name", "TargetLanguage", "TargetLanguages", "NativeLanguage"
            FROM "UserProfile" WHERE "Id" = @owner
            """,
            reader => new NativeStudyProfile(reader.StrOrNull("Name"), reader.StrOrNull("TargetLanguage"),
                reader.StrOrNull("TargetLanguages"), reader.StrOrNull("NativeLanguage")),
            cancellationToken, ("@owner", owner)).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<string>> ContentLanguagesAsync(
        string owner, CancellationToken cancellationToken)
    {
        await using var connection = await _access.OpenAsync(owner, nameof(ContentLanguagesAsync), cancellationToken)
            .ConfigureAwait(false);
        if (connection is null)
            return [];
        var stored = await connection.QueryAsync(
            """
            SELECT DISTINCT "Language" FROM "LearningResource"
            WHERE "UserProfileId" = @owner AND "IsSmartResource" = 0
              AND "Language" IS NOT NULL AND trim("Language") <> ''
            """,
            reader => reader.Str("Language"), cancellationToken, ("@owner", owner)).ConfigureAwait(false);
        return stored.Select(language => language.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public async Task<IReadOnlyList<NativeStageChange>> GetStageChangesSinceAsync(
        string owner, DateTime sinceUtc, CancellationToken cancellationToken)
    {
        await using var connection = await _access.OpenAsync(owner, nameof(GetStageChangesSinceAsync), cancellationToken)
            .ConfigureAwait(false);
        if (connection is null)
            return [];
        var key = DeviceStudyAccess.LanguageKey(
            await DeviceStudyAccess.TargetLanguageAsync(connection, owner, cancellationToken).ConfigureAwait(false));
        // Stored times differ in width between EF-written and device-written rows, so the text
        // comparison only narrows to the day before; the exact cut is made on the parsed time.
        var coarse = sinceUtc.AddDays(-1);
        var rows = await connection.QueryAsync(
            $"""
            SELECT c."VocabularyWordId", c."FromStage", c."ToStage", c."ChangedAt"
            FROM "VocabularyStageChange" c
            WHERE c."UserProfileId" = @owner AND c."ChangedAt" >= @coarse
              AND EXISTS (SELECT 1 FROM "VocabularyWord" w
                          WHERE w."Id" = c."VocabularyWordId" AND w."UserProfileId" = @owner
                            AND {DeviceStudyAccess.WordInLanguage("w")})
            """,
            reader => new NativeStageChange(reader.Str("VocabularyWordId"), Stage(reader.Str("FromStage")),
                Stage(reader.Str("ToStage")), reader.Time("ChangedAt")),
            cancellationToken, ("@owner", owner), ("@coarse", coarse), ("@key", key)).ConfigureAwait(false);
        return rows.Where(change => change.At >= sinceUtc).ToList();
    }

    public async Task<IReadOnlyList<SelfStudyRecent>> GetRecentSelfStudyAsync(
        string owner, string language, int take, CancellationToken cancellationToken)
    {
        await using var connection = await _access.OpenAsync(owner, nameof(GetRecentSelfStudyAsync), cancellationToken)
            .ConfigureAwait(false);
        if (connection is null)
            return [];
        return await connection.QueryAsync(
            """
            SELECT * FROM "SelfStudyRecent"
            WHERE "UserProfileId" = @owner AND "Language" = @language
            ORDER BY "LastStudiedAt" DESC
            LIMIT @take
            """,
            reader => new SelfStudyRecent
            {
                Id = reader.Str("Id"),
                UserProfileId = reader.Str("UserProfileId"),
                Language = reader.Str("Language"),
                ResourceIds = reader.Str("ResourceIds"),
                SkillId = reader.StrOrNull("SkillId"),
                LastStudiedAt = reader.Time("LastStudiedAt"),
                CreatedAt = reader.Time("CreatedAt"),
            },
            cancellationToken, ("@owner", owner), ("@language", language), ("@take", (long)take))
            .ConfigureAwait(false);
    }

    public async Task RecordSelfStudyAsync(
        string owner, string id, string language, string resourceIds, string? skillId,
        DateTime now, CancellationToken cancellationToken)
    {
        var database = await _access.DatabaseAsync(owner, nameof(RecordSelfStudyAsync), cancellationToken)
            .ConfigureAwait(false);
        if (database is null)
            return;
        await database.WriteAsync(async (connection, transaction) =>
        {
            var exists = await connection.ExistsAsync(transaction,
                "SELECT 1 FROM \"SelfStudyRecent\" WHERE \"Id\" = @id AND \"UserProfileId\" = @owner",
                cancellationToken, ("@id", id), ("@owner", owner)).ConfigureAwait(false);
            if (exists)
            {
                await connection.ExecuteAsync(transaction,
                    "UPDATE \"SelfStudyRecent\" SET \"LastStudiedAt\" = @now WHERE \"Id\" = @id AND \"UserProfileId\" = @owner",
                    cancellationToken, ("@now", now), ("@id", id), ("@owner", owner)).ConfigureAwait(false);
                await DeviceOutbox.EnqueueRowAsync(connection, transaction, owner, "SelfStudyRecent", id,
                    [("LastStudiedAt", now)], now, cancellationToken).ConfigureAwait(false);
                return;
            }
            await connection.ExecuteAsync(transaction,
                """
                INSERT INTO "SelfStudyRecent"
                  ("Id", "UserProfileId", "Language", "ResourceIds", "SkillId", "LastStudiedAt", "CreatedAt")
                VALUES (@id, @owner, @language, @resources, @skill, @now, @now)
                """, cancellationToken,
                ("@id", id), ("@owner", owner), ("@language", language), ("@resources", resourceIds),
                ("@skill", skillId), ("@now", now)).ConfigureAwait(false);
            await DeviceOutbox.EnqueueRowAsync(connection, transaction, owner, "SelfStudyRecent", id,
                [("UserProfileId", owner), ("Language", language), ("ResourceIds", resourceIds),
                 ("SkillId", skillId), ("LastStudiedAt", now), ("CreatedAt", now)],
                now, cancellationToken).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
    }

    private static VocabularyStage Stage(string name) =>
        Enum.TryParse<VocabularyStage>(name, ignoreCase: false, out var stage)
            ? stage
            : throw new InvalidOperationException($"Unknown vocabulary stage '{name}'.");
}
