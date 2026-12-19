using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.DeviceData;
using SentenceStudio.DeviceData.Sync;
using SentenceStudio.Native.Device.Plans;
using SentenceStudio.Services;
using SentenceStudio.Services.Plans;
using SentenceStudio.Services.Progress;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Device.Quiz;

/// <summary>
/// The members of <see cref="ProgressService"/> the plan quiz uses, on the owner's device
/// database, with the same checks. Every other member throws <see cref="NotSupportedException"/>
/// until a caller on the device needs it: a refusal, never a silent empty answer.
/// </summary>
public sealed class DeviceProgressService(
    DeviceDatabases databases,
    IServiceScopeFactory scopes,
    ILogger<DeviceProgressService> logger) : IProgressService
{
    public async Task<ValidatedPlanItemProgress?> ValidatePlanItemAsync(
        string userId, string planItemId, PlanActivityType expectedActivityType, string? resourceId,
        string? skillId, IReadOnlyCollection<string>? vocabularyWordIds, CancellationToken ct = default)
    {
        var owner = Normalize(userId);
        var item = Normalize(planItemId);
        if (owner is null || item is null)
        {
            logger.LogWarning("ValidatePlanItemAsync refused an empty user or plan item identifier.");
            return null;
        }
        var normalizedResourceId = Normalize(resourceId);
        var normalizedSkillId = Normalize(skillId);
        var normalizedWordIds = (vocabularyWordIds ?? []).Select(Normalize).ToList();
        if (normalizedWordIds.Any(id => id is null))
        {
            logger.LogWarning("ValidatePlanItemAsync refused an invalid vocabulary identifier.");
            return null;
        }
        var wordIds = normalizedWordIds.OfType<string>().Distinct(StringComparer.Ordinal).ToList();
        if (expectedActivityType == PlanActivityType.VocabularyReview && wordIds.Count == 0)
        {
            logger.LogWarning("ValidatePlanItemAsync refused a vocabulary review without vocabulary context.");
            return null;
        }

        var date = DeviceValues.Date(Today());
        var database = await databases.ForOwnerAsync(owner, ct).ConfigureAwait(false);
        await using var connection = await database.OpenAsync(ct).ConfigureAwait(false);
        var plan = await DeviceQuizAttemptCommitter.PlanOfItemAsync(connection, null, owner, date, item, ct)
            .ConfigureAwait(false);
        if (plan is null)
        {
            logger.LogWarning("ValidatePlanItemAsync refused an item because no current plan exists.");
            return null;
        }

        var completion = await DeviceQuizRows.SingleOrDefaultAsync(connection, null,
            """
            SELECT "PlanItemId", "ActivityType", "ResourceId", "SkillId", "MinutesSpent", "EstimatedMinutes"
            FROM "DailyPlanCompletion"
            WHERE "UserProfileId" = @owner AND substr("Date", 1, 10) = @date AND "PlanItemId" = @item
              AND "IsArchived" = 0 AND substr("PlanItemId", 1, 6) <> 'adhoc-'
            """, r => new PlanCard(r.Str("PlanItemId"), r.Str("ActivityType"),
                r.StrOrNull("ResourceId"), r.StrOrNull("SkillId"), r.Int("MinutesSpent"), r.Int("EstimatedMinutes")),
            ct, ("@owner", owner), ("@date", date), ("@item", item)).ConfigureAwait(false);
        if (completion is not { } card
            || !string.Equals(card.ActivityType, expectedActivityType.ToString(), StringComparison.Ordinal)
            || !string.Equals(Normalize(card.ResourceId), normalizedResourceId, StringComparison.Ordinal)
            || !string.Equals(Normalize(card.SkillId), normalizedSkillId, StringComparison.Ordinal))
        {
            logger.LogWarning("ValidatePlanItemAsync refused a stale or mismatched current-plan item.");
            return null;
        }

        if (wordIds.Count > 0)
        {
            if (await CountReachableWordsAsync(connection, owner, normalizedResourceId, wordIds, ct)
                    .ConfigureAwait(false) != wordIds.Count)
            {
                logger.LogWarning("ValidatePlanItemAsync refused vocabulary outside the explicit user's launch graph.");
                return null;
            }
            var focus = VocabQuizLaunchValidator.GetStoredFocusVocabularyIds(plan.FocusVocabularyFacts);
            if (focus.Count > 0 && wordIds.Any(id => !focus.Contains(id, StringComparer.Ordinal)))
            {
                logger.LogWarning("ValidatePlanItemAsync refused vocabulary outside the current plan focus.");
                return null;
            }
        }
        return new ValidatedPlanItemProgress(card.PlanItemId, card.MinutesSpent, card.EstimatedMinutes);
    }

    /// <summary>
    /// ProgressService's explicit-user update: sets the minutes, completing the item when they
    /// reach its estimate. The row is editable, so its changed fields are queued with it.
    /// </summary>
    public async Task<bool> UpdatePlanItemProgressAsync(
        string userId, string planItemId, int minutesSpent, CancellationToken ct = default)
    {
        var owner = Normalize(userId);
        var item = Normalize(planItemId);
        if (owner is null || item is null)
        {
            logger.LogWarning("Explicit-user plan progress update refused an empty identifier.");
            return false;
        }
        var date = DeviceValues.Date(Today());
        var database = await databases.ForOwnerAsync(owner, ct).ConfigureAwait(false);
        return await database.WriteAsync(async (connection, transaction) =>
        {
            var existing = await DeviceQuizRows.SingleOrDefaultAsync(connection, transaction,
                """
                SELECT "Id", "UserProfileId", "Date", "PlanItemId", "MinutesSpent", "IsCompleted", "CompletedAt",
                       "EstimatedMinutes"
                FROM "DailyPlanCompletion"
                WHERE substr("Date", 1, 10) = @date AND "PlanItemId" = @item AND "UserProfileId" = @owner
                  AND "IsArchived" = 0
                """, r => new PlanRowProgress(new DailyPlanCompletion
                {
                    Id = r.Str("Id"), UserProfileId = r.Str("UserProfileId"), Date = r.Time("Date"),
                    PlanItemId = r.Str("PlanItemId"), MinutesSpent = r.Int("MinutesSpent"),
                    IsCompleted = r.Bool("IsCompleted"), CompletedAt = r.TimeOrNull("CompletedAt"),
                }, r.Int("EstimatedMinutes")),
                ct, ("@date", date), ("@item", item), ("@owner", owner)).ConfigureAwait(false);
            if (existing is not { } found)
            {
                logger.LogWarning("Explicit-user plan progress update refused a missing current-plan item.");
                return false;
            }
            var now = DateTime.UtcNow;
            var before = found.Row;
            // Minutes never go back: time another device logged, pulled since, stays, and only
            // what this device adds is sent (PlanDayRules.ApplyProgress).
            var after = new DailyPlanCompletion
            {
                Id = before.Id, UserProfileId = before.UserProfileId, Date = before.Date, PlanItemId = before.PlanItemId,
                MinutesSpent = Math.Max(before.MinutesSpent, Math.Clamp(minutesSpent, 0, PlanDayRules.MaxMinutesSpent)),
                IsCompleted = before.IsCompleted, CompletedAt = before.CompletedAt, UpdatedAt = now,
            };
            if (!after.IsCompleted && after.MinutesSpent >= found.Estimate)
            {
                after.IsCompleted = true;
                after.CompletedAt = now;
            }
            await DevicePlanRows.RecordProgressAsync(connection, transaction, owner, before, after, now, ct)
                .ConfigureAwait(false);
            return true;
        }, ct).ConfigureAwait(false);
    }

    /// <summary>ProgressService.CountReachableWordsAsync.</summary>
    private static Task<long> CountReachableWordsAsync(Microsoft.Data.Sqlite.SqliteConnection connection,
        string owner, string? resourceId, IReadOnlyCollection<string> wordIds, CancellationToken ct)
    {
        var words = Sql.InList("w", wordIds);
        return resourceId is null
            ? connection.CountAsync(
                $"SELECT COUNT(*) FROM \"VocabularyWord\" WHERE \"UserProfileId\" = @owner AND \"Id\" IN ({words.Placeholders})",
                ct, [("@owner", owner), .. words.Args])
            : connection.CountAsync(
                $"""
                SELECT COUNT(*) FROM "VocabularyWord" v
                WHERE v."UserProfileId" = @owner AND v."Id" IN ({words.Placeholders})
                  AND EXISTS (SELECT 1 FROM "ResourceVocabularyMapping" m
                              WHERE m."VocabularyWordId" = v."Id" AND m."ResourceId" = @resource
                                AND EXISTS (SELECT 1 FROM "LearningResource" r
                                            WHERE r."Id" = @resource AND r."UserProfileId" = @owner))
                """, ct, [("@owner", owner), ("@resource", resourceId), .. words.Args]);
    }

    private DateOnly Today()
    {
        using var scope = scopes.CreateScope();
        return scope.ServiceProvider.GetRequiredService<IPlanDateContext>().UserLocalDate;
    }

    private static string? Normalize(string? value)
    {
        var normalized = value?.Trim();
        return string.IsNullOrWhiteSpace(normalized) ? null : normalized;
    }

    private static NotSupportedException NotOnDevice(string member) =>
        new($"{member} is not on the device data layer yet");

    public Task<List<ResourceProgress>> GetRecentResourceProgressAsync(DateTime fromUtc, int max = 3, CancellationToken ct = default) =>
        throw NotOnDevice(nameof(GetRecentResourceProgressAsync));
    public Task<List<SkillProgress>> GetRecentSkillProgressAsync(DateTime fromUtc, int max = 3, CancellationToken ct = default) =>
        throw NotOnDevice(nameof(GetRecentSkillProgressAsync));
    public Task<SkillProgress?> GetSkillProgressAsync(string skillId, CancellationToken ct = default) =>
        throw NotOnDevice(nameof(GetSkillProgressAsync));
    public Task<VocabProgressSummary> GetVocabSummaryAsync(DateTime fromUtc, CancellationToken ct = default) =>
        throw NotOnDevice(nameof(GetVocabSummaryAsync));
    public Task<IReadOnlyList<PracticeHeatPoint>> GetPracticeHeatAsync(DateTime fromUtc, DateTime toUtc, CancellationToken ct = default) =>
        throw NotOnDevice(nameof(GetPracticeHeatAsync));
    public Task<TodaysPlan> GenerateTodaysPlanAsync(CancellationToken ct = default) =>
        throw NotOnDevice(nameof(GenerateTodaysPlanAsync));
    public Task<TodaysPlan?> GetCachedPlanAsync(DateTime? date = null, CancellationToken ct = default) =>
        throw NotOnDevice(nameof(GetCachedPlanAsync));
    public Task ClearCachedPlanAsync(DateTime? date = null, CancellationToken ct = default) =>
        throw NotOnDevice(nameof(ClearCachedPlanAsync));
    public void InvalidateCachedPlan(DateTime? date = null) =>
        throw NotOnDevice(nameof(InvalidateCachedPlan));
    public Task MarkPlanItemCompleteAsync(string planItemId, int minutesSpent, CancellationToken ct = default) =>
        throw NotOnDevice(nameof(MarkPlanItemCompleteAsync));
    public Task UpdatePlanItemProgressAsync(string planItemId, int minutesSpent, CancellationToken ct = default) =>
        throw NotOnDevice("UpdatePlanItemProgressAsync (active user)");
    public Task<string> StartAdHocSessionAsync(PlanActivityType activityType, string? resourceId, string? skillId,
        int estimatedMinutes = 10, CancellationToken ct = default) =>
        throw NotOnDevice(nameof(StartAdHocSessionAsync));
    public Task<string> StartAdHocSessionAsync(PlanActivityType activityType, string? resourceId, string? skillId,
        IReadOnlyCollection<string>? vocabularyWordIds, int estimatedMinutes = 10, CancellationToken ct = default) =>
        throw NotOnDevice(nameof(StartAdHocSessionAsync));
    public Task<string> StartAdHocSessionAsync(string userId, PlanActivityType activityType, string? resourceId,
        string? skillId, IReadOnlyCollection<string>? vocabularyWordIds, int estimatedMinutes = 10,
        CancellationToken ct = default) =>
        throw NotOnDevice("StartAdHocSessionAsync (explicit user)");
    public Task<bool> DiscardAdHocSessionAsync(string userId, string planItemId, CancellationToken ct = default) =>
        throw NotOnDevice(nameof(DiscardAdHocSessionAsync));
    public Task<List<ActivityLogWeek>> GetActivityLogAsync(DateTime fromUtc, DateTime toUtc,
        ActivityCategory? filter = null, CancellationToken ct = default) =>
        throw NotOnDevice(nameof(GetActivityLogAsync));

    private sealed record PlanCard(string PlanItemId, string ActivityType, string? ResourceId, string? SkillId,
        int MinutesSpent, int EstimatedMinutes);

    private sealed record PlanRowProgress(DailyPlanCompletion Row, int Estimate);
}
