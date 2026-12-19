using Microsoft.Extensions.Logging;
using SentenceStudio.Data;
using SentenceStudio.DeviceData;
using SentenceStudio.Native.Device.Quiz;
using SentenceStudio.Native.Device.Stores;
using SentenceStudio.Services;
using SentenceStudio.Services.Plans;
using SentenceStudio.Services.Progress;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Device.Library;

/// <summary>
/// A Learning Resource's study history (issue #219) read from the device database: sessions and
/// minutes by activity from <c>DailyPlanCompletion</c>, and the mastery spread of the resource's words
/// from <c>VocabularyProgress</c>, three queries whatever the resource's size. Read-only; the
/// resource must be the owner's, else null (logged).
/// </summary>
public sealed class DeviceResourceStudySummaryService(
    DeviceDatabases databases,
    IUserScopeProvider scope,
    IServiceProvider services,
    ILogger<ResourceStudySummaryService> logger) : ResourceStudySummaryService(services, logger)
{
    private readonly DeviceStoreAccess _access = new(databases, scope, logger);

    public override async Task<ResourceStudySummary?> GetAsync(
        string? userProfileId, string? resourceId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(userProfileId) || string.IsNullOrWhiteSpace(resourceId)
            || !string.Equals(userProfileId, _access.ActiveOwner, StringComparison.Ordinal))
        {
            logger.LogWarning("Resource study summary refused without the active owner or a resource.");
            return null;
        }
        var database = await databases.ForOwnerAsync(userProfileId, cancellationToken).ConfigureAwait(false);
        await using var connection = await database.OpenAsync(cancellationToken).ConfigureAwait(false);
        if (!await connection.ExistsAsync(
                "SELECT 1 FROM \"LearningResource\" WHERE \"Id\" = @id AND \"UserProfileId\" = @owner", cancellationToken,
                ("@id", resourceId), ("@owner", userProfileId)).ConfigureAwait(false))
        {
            logger.LogWarning("Resource study summary refused resource {ResourceId}: the active owner does not hold it.",
                resourceId);
            return null;
        }
        // A session is a plan or Choose My Own item that was begun or completed; archived rows keep their minutes.
        var sessions = await connection.QueryAsync(
            """
            SELECT "Id", "ActivityType", "MinutesSpent", "Date", "CompletedAt", "UpdatedAt" FROM "DailyPlanCompletion"
            WHERE "UserProfileId" = @owner AND "ResourceId" = @id AND ("IsCompleted" = 1 OR "MinutesSpent" > 0)
            """, r => (Id: r.Str("Id"), Activity: r.StrOrNull("ActivityType"), Minutes: r.Int("MinutesSpent"),
                Date: r.Date("Date"), CompletedAt: r.TimeOrNull("CompletedAt"), UpdatedAt: r.Time("UpdatedAt")),
            cancellationToken, ("@owner", userProfileId), ("@id", resourceId)).ConfigureAwait(false);
        var activities = sessions.GroupBy(row => ParseActivity(row.Activity))
            .Select(group => new ResourceActivityStudy(group.Key, group.Count(), group.Sum(row => Math.Max(0, row.Minutes))))
            .OrderByDescending(activity => activity.Minutes).ThenByDescending(activity => activity.Sessions)
            .ThenBy(activity => activity.ActivityType.HasValue ? (int)activity.ActivityType.Value : int.MaxValue).ToArray();
        var last = sessions.OrderByDescending(row => row.Date).ThenByDescending(row => row.CompletedAt ?? row.UpdatedAt)
            .ThenByDescending(row => row.Id, StringComparer.Ordinal).Cast<(string Id, string? Activity, int Minutes, DateOnly Date, DateTime? CompletedAt, DateTime UpdatedAt)?>()
            .FirstOrDefault();

        // The resource's words are the owner's words mapped to it.
        var wordCount = (int)await connection.CountAsync(
            """
            SELECT COUNT(DISTINCT m."VocabularyWordId") FROM "ResourceVocabularyMapping" m
            JOIN "VocabularyWord" w ON w."Id" = m."VocabularyWordId"
            WHERE m."ResourceId" = @id AND w."UserProfileId" = @owner
            """, cancellationToken, ("@id", resourceId), ("@owner", userProfileId)).ConfigureAwait(false);
        var progress = wordCount == 0 ? [] : await connection.QueryAsync(
            """
            SELECT p.* FROM "VocabularyProgress" p WHERE p."UserId" = @owner AND p."VocabularyWordId" IN
              (SELECT m."VocabularyWordId" FROM "ResourceVocabularyMapping" m
               JOIN "VocabularyWord" w ON w."Id" = m."VocabularyWordId"
               WHERE m."ResourceId" = @id AND w."UserProfileId" = @owner)
            """, DeviceRows.ReadVocabularyProgress, cancellationToken, ("@owner", userProfileId), ("@id", resourceId))
            .ConfigureAwait(false);
        var perWord = progress.GroupBy(row => row.VocabularyWordId, StringComparer.Ordinal)
            .Select(group => group.OrderByDescending(row => row.UpdatedAt).First()).ToArray();
        var mode = await DeviceQuizRows.LearningModeAsync(connection, null, userProfileId, cancellationToken)
            .ConfigureAwait(false);
        var learning = perWord.Count(row => VocabularyKnownRule.Status(row, mode) == LearningStatus.Learning);
        var known = perWord.Count(row => VocabularyKnownRule.Status(row, mode) == LearningStatus.Known);
        var unknown = Math.Max(0, wordCount - learning - known);
        var average = wordCount == 0 ? 0
            : perWord.Sum(row => Math.Clamp((double)row.MasteryScore, 0, 1)) / wordCount;
        return new ResourceStudySummary(resourceId, sessions.Count, activities.Sum(activity => activity.Minutes),
            activities, last?.Date.ToDateTime(TimeOnly.MinValue),
            last is null ? null : ParseActivity(last.Value.Activity), wordCount, unknown, learning, known, average);
    }
}
