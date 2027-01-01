using Microsoft.Extensions.Logging;
using SentenceStudio.DeviceData;
using SentenceStudio.Native.Device.Plans;
using SentenceStudio.Native.Device.Stores;
using SentenceStudio.Native.Features.ActivityLog;
using SentenceStudio.Services.Plans;

namespace SentenceStudio.Native.Device.Profile;

/// <summary>
/// The reads of the Library counts and the Activity Log on the owner's device database
/// (docs/nativeaot-phase2-plan.md, batch A). An absent owner, or another than the signed-in learner, reads nothing, logged.
/// </summary>
internal sealed class DeviceProfileReads(DeviceDatabases databases, IUserScopeProvider scope,
    ILogger<DeviceProfileReads> logger)
    : ILibraryCountSource, IActivityLogSource
{
    // The signed-in learner only: another learner's ID reads nothing, as no owner does.
    private bool IsUsable(string? owner) => !string.IsNullOrWhiteSpace(owner) && Guid.TryParse(owner, out _)
        && scope.TryGetUserProfileId(out var active) && string.Equals(active, owner, StringComparison.Ordinal);

    public async Task<NativeLibraryCountSet> CountAsync(string owner, CancellationToken cancellationToken)
    {
        if (!IsUsable(owner))
        {
            logger.LogWarning("The Library counts were not read: no active owner.");
            return new(0, 0, 0);
        }
        var database = await databases.ForOwnerAsync(owner, cancellationToken).ConfigureAwait(false);
        await using var connection = await database.OpenAsync(cancellationToken).ConfigureAwait(false);
        var key = DeviceStoreAccess.LanguageKey(
            await DeviceStoreAccess.TargetLanguageAsync(connection, owner, cancellationToken).ConfigureAwait(false));
        var words = await connection.CountAsync(
            $"""SELECT COUNT(*) FROM "VocabularyWord" w WHERE {DeviceStoreAccess.MetWord("w")}""",
            cancellationToken, ("@owner", owner), ("@key", key)).ConfigureAwait(false);
        var skills = await connection.CountAsync(
            "SELECT COUNT(*) FROM \"SkillProfile\" WHERE \"UserProfileId\" = @owner AND \"IsArchived\" = 0",
            cancellationToken, ("@owner", owner)).ConfigureAwait(false);
        // A pair counts when both its words are the owner's (NativeMinimalPairStore.OwnedPairs).
        var pairs = await connection.CountAsync(
            """
            SELECT COUNT(*) FROM "MinimalPair" p
            WHERE p."UserId" = @owner
              AND p."VocabularyWordAId" IN (SELECT "Id" FROM "VocabularyWord" WHERE "UserProfileId" = @owner)
              AND p."VocabularyWordBId" IN (SELECT "Id" FROM "VocabularyWord" WHERE "UserProfileId" = @owner)
            """, cancellationToken, ("@owner", owner)).ConfigureAwait(false);
        return new((int)words, (int)skills, (int)pairs);
    }

    public async Task<ActivityLogRows> ReadAsync(
        string owner, DateTime fromDate, DateTime toDate, IReadOnlyCollection<string> eligibleTypes,
        CancellationToken cancellationToken)
    {
        var none = new Dictionary<string, string?>();
        if (!IsUsable(owner))
        {
            logger.LogWarning("The Activity Log was not read: no active owner.");
            return new([], false, none, none);
        }
        var database = await databases.ForOwnerAsync(owner, cancellationToken).ConfigureAwait(false);
        await using var connection = await database.OpenAsync(cancellationToken).ConfigureAwait(false);
        var completions = await connection.QueryAsync(
            $"""
            SELECT {DevicePlanRows.CompletionColumns} FROM "DailyPlanCompletion"
            WHERE "UserProfileId" = @owner AND "Date" >= @from AND "Date" <= @to
            ORDER BY "Date", "CreatedAt", "Id"
            """, DevicePlanRows.ReadCompletion, cancellationToken,
            ("@owner", owner), ("@from", fromDate), ("@to", toDate)).ConfigureAwait(false);

        var (types, typeArgs) = Sql.InList("type", eligibleTypes.Cast<object?>());
        var hasMore = eligibleTypes.Count > 0 && await connection.ExistsAsync(
            $"""
            SELECT 1 FROM "DailyPlanCompletion"
            WHERE "UserProfileId" = @owner AND "Date" < @from AND "ActivityType" IN ({types})
            """, cancellationToken,
            [("@owner", owner), ("@from", fromDate), .. typeArgs]).ConfigureAwait(false);
        if (completions.Count == 0)
            return new(completions, hasMore, none, none);

        var resourceNames = await TitlesAsync(connection, "LearningResource", "UserProfileId", string.Empty, owner,
            completions.Select(row => row.ResourceId), cancellationToken).ConfigureAwait(false);
        // Archived skills are left out even when an older completion is kept, as the EF read does.
        var skillNames = await TitlesAsync(connection, "SkillProfile", "UserProfileId", "AND \"IsArchived\" = 0", owner,
            completions.Select(row => row.SkillId), cancellationToken).ConfigureAwait(false);
        return new(completions, hasMore, resourceNames, skillNames);
    }

    private static async Task<IReadOnlyDictionary<string, string?>> TitlesAsync(
        Microsoft.Data.Sqlite.SqliteConnection connection, string table, string ownerColumn, string extra,
        string owner, IEnumerable<string?> ids, CancellationToken cancellationToken)
    {
        var wanted = ids.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal)
            .Cast<object?>().ToList();
        if (wanted.Count == 0)
            return new Dictionary<string, string?>();
        var (marks, args) = Sql.InList("id", wanted);
        var rows = await connection.QueryAsync(
            $"SELECT \"Id\", \"Title\" FROM \"{table}\" WHERE \"{ownerColumn}\" = @owner {extra} AND \"Id\" IN ({marks})",
            reader => (Id: reader.Str("Id"), Title: reader.StrOrNull("Title")), cancellationToken,
            [("@owner", owner), .. args]).ConfigureAwait(false);
        return rows.ToDictionary(row => row.Id, row => row.Title, StringComparer.Ordinal);
    }
}
