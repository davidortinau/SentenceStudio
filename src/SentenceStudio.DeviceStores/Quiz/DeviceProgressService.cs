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
    IUserScopeProvider userScope,
    ILogger<DeviceProgressService> logger) : IProgressService
{
    // The signed-in learner only: another learner's ID (or none signed in) is refused as an empty one.
    private string? SignedIn(string? owner)
    {
        if (owner is null)
            return null;
        if (userScope.TryGetUserProfileId(out var active) && string.Equals(active, owner, StringComparison.Ordinal))
            return owner;
        logger.LogWarning("A plan progress call named another learner than the signed-in one: refused.");
        return null;
    }

    public async Task<ValidatedPlanItemProgress?> ValidatePlanItemAsync(
        string userId, string planItemId, PlanActivityType expectedActivityType, string? resourceId,
        string? skillId, IReadOnlyCollection<string>? vocabularyWordIds, CancellationToken ct = default)
    {
        var owner = SignedIn(Normalize(userId));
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
        var plan = await DevicePlanRows.PlanOfItemAsync(connection, null, owner, date, item, ct)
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
        var owner = SignedIn(Normalize(userId));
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

    /// <summary>
    /// ProgressService's explicit-user Choose My Own start: an <c>adhoc-</c> plan row for today, after
    /// the same ownership checks (the resource, skill and words must be the owner's). The row takes
    /// <c>SyncIds.DailyPlanCompletion</c>'s ID, as every plan row made on a device does, and is
    /// queued whole. Empty when refused.
    /// </summary>
    public async Task<string> StartAdHocSessionAsync(string userId, PlanActivityType activityType, string? resourceId,
        string? skillId, IReadOnlyCollection<string>? vocabularyWordIds, int estimatedMinutes = 10,
        CancellationToken ct = default)
    {
        var owner = SignedIn(Normalize(userId));
        if (owner is null)
        {
            logger.LogWarning("Explicit-user ad-hoc session refused because no user was supplied.");
            return string.Empty;
        }
        var resource = Normalize(resourceId);
        var skill = Normalize(skillId);
        var wordIds = vocabularyWordIds?.Select(Normalize).ToList();
        if (wordIds is not null && wordIds.Any(id => id is null))
        {
            logger.LogWarning("StartAdHocSessionAsync refused an invalid vocabulary identifier.");
            return string.Empty;
        }
        var words = wordIds?.OfType<string>().Distinct(StringComparer.Ordinal).ToList() ?? [];
        var today = Today();
        var todayKey = PlanDayRules.ToDateKey(today);
        var database = await databases.ForOwnerAsync(owner, ct).ConfigureAwait(false);
        return await database.WriteAsync(async (connection, transaction) =>
        {
            if (!await connection.ExistsAsync(transaction, "SELECT 1 FROM \"UserProfile\" WHERE \"Id\" = @owner", ct,
                    ("@owner", owner)).ConfigureAwait(false))
            {
                logger.LogWarning("Explicit-user ad-hoc session refused because the user does not exist.");
                return string.Empty;
            }
            if (resource is not null && !await connection.ExistsAsync(transaction,
                    "SELECT 1 FROM \"LearningResource\" WHERE \"Id\" = @id AND \"UserProfileId\" = @owner", ct,
                    ("@id", resource), ("@owner", owner)).ConfigureAwait(false)
                || skill is not null && !await connection.ExistsAsync(transaction,
                    "SELECT 1 FROM \"SkillProfile\" WHERE \"Id\" = @id AND \"UserProfileId\" = @owner", ct,
                    ("@id", skill), ("@owner", owner)).ConfigureAwait(false)
                || words.Count > 0 && await CountReachableWordsAsync(connection, transaction, owner, resource, words, ct)
                    .ConfigureAwait(false) != words.Count)
            {
                logger.LogWarning("StartAdHocSessionAsync refused missing, unowned, or mixed-owner activity context.");
                return string.Empty;
            }
            var now = DateTime.UtcNow;
            var planItemId = $"adhoc-{Guid.NewGuid()}";
            var row = new DailyPlanCompletion
            {
                Id = SyncIds.DailyPlanCompletion(owner, todayKey, planItemId),
                UserProfileId = owner, Date = todayKey, PlanItemId = planItemId,
                ActivityType = activityType.ToString(), ResourceId = resource, SkillId = skill,
                EstimatedMinutes = estimatedMinutes, Priority = 999, TitleKey = $"Activity_{activityType}",
                DescriptionKey = string.Empty,
#pragma warning disable CS0618 // legacy column still on the row until the drop-legacy migration
                Rationale = string.Empty,
#pragma warning restore CS0618
                CreatedAt = now, UpdatedAt = now,
            };
            await DevicePlanRows.InsertAsync(connection, transaction, owner, DevicePlanRows.CompletionTable, row.Id,
                DevicePlanRows.Fields(row), now, ct).ConfigureAwait(false);
            return planItemId;
        }, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// ProgressService's discard of an untouched Choose My Own row (no minutes, not completed, today):
    /// removed here and queued as a <c>row.delete</c>, which the server applies only if no other
    /// device changed the row since.
    /// </summary>
    public async Task<bool> DiscardAdHocSessionAsync(string userId, string planItemId, CancellationToken ct = default)
    {
        var owner = SignedIn(Normalize(userId));
        var item = Normalize(planItemId);
        if (owner is null || item is null || !item.StartsWith("adhoc-", StringComparison.Ordinal))
        {
            logger.LogWarning("DiscardAdHocSessionAsync refused an invalid session identity.");
            return false;
        }
        var date = DeviceValues.Date(Today());
        var database = await databases.ForOwnerAsync(owner, ct).ConfigureAwait(false);
        return await database.WriteAsync(async (connection, transaction) =>
        {
            var id = await DeviceQuizRows.SingleOrDefaultAsync(connection, transaction,
                """
                SELECT "Id" FROM "DailyPlanCompletion"
                WHERE "UserProfileId" = @owner AND substr("Date", 1, 10) = @date AND "PlanItemId" = @item
                  AND "IsArchived" = 0 AND "MinutesSpent" = 0 AND "IsCompleted" = 0
                """, r => r.Str("Id"), ct, ("@owner", owner), ("@date", date), ("@item", item)).ConfigureAwait(false);
            if (id is null)
                return false;
            await connection.ExecuteAsync(transaction,
                "DELETE FROM \"DailyPlanCompletion\" WHERE \"Id\" = @id AND \"UserProfileId\" = @owner", ct,
                ("@id", id), ("@owner", owner)).ConfigureAwait(false);
            await DeviceOutbox.EnqueueDeleteAsync(connection, transaction, owner, DevicePlanRows.CompletionTable, id,
                DateTime.UtcNow, ct).ConfigureAwait(false);
            return true;
        }, ct).ConfigureAwait(false);
    }

    /// <summary>ProgressService.CountReachableWordsAsync.</summary>
    private static Task<long> CountReachableWordsAsync(Microsoft.Data.Sqlite.SqliteConnection connection,
        string owner, string? resourceId, IReadOnlyCollection<string> wordIds, CancellationToken ct) =>
        CountReachableWordsAsync(connection, null, owner, resourceId, wordIds, ct);

    private static Task<long> CountReachableWordsAsync(Microsoft.Data.Sqlite.SqliteConnection connection,
        Microsoft.Data.Sqlite.SqliteTransaction? transaction, string owner, string? resourceId,
        IReadOnlyCollection<string> wordIds, CancellationToken ct)
    {
        var words = Sql.InList("w", wordIds);
        return resourceId is null
            ? connection.CountAsync(transaction,
                $"SELECT COUNT(*) FROM \"VocabularyWord\" WHERE \"UserProfileId\" = @owner AND \"Id\" IN ({words.Placeholders})",
                ct, [("@owner", owner), .. words.Args])
            : connection.CountAsync(transaction,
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
    // The device keeps no plan in memory: every read comes from the owner's database.
    public void InvalidateCachedPlan(DateTime? date = null) { }
    public Task MarkPlanItemCompleteAsync(string planItemId, int minutesSpent, CancellationToken ct = default) =>
        throw NotOnDevice(nameof(MarkPlanItemCompleteAsync));

    // The signed-in learner, for the members that take no owner (the MAUI activity timer's).
    private string? ActiveOwner() =>
        userScope.TryGetUserProfileId(out var active) ? Normalize(active) : null;

    public async Task UpdatePlanItemProgressAsync(string planItemId, int minutesSpent, CancellationToken ct = default)
    {
        if (ActiveOwner() is not { } owner)
        {
            logger.LogWarning("Plan progress update with no signed-in learner: nothing written.");
            return;
        }
        await UpdatePlanItemProgressAsync(owner, planItemId, minutesSpent, ct).ConfigureAwait(false);
    }

    public Task<string> StartAdHocSessionAsync(PlanActivityType activityType, string? resourceId, string? skillId,
        int estimatedMinutes = 10, CancellationToken ct = default) =>
        StartAdHocSessionAsync(activityType, resourceId, skillId, vocabularyWordIds: null, estimatedMinutes, ct);

    public async Task<string> StartAdHocSessionAsync(PlanActivityType activityType, string? resourceId, string? skillId,
        IReadOnlyCollection<string>? vocabularyWordIds, int estimatedMinutes = 10, CancellationToken ct = default)
    {
        if (ActiveOwner() is not { } owner)
        {
            logger.LogWarning("Choose My Own start with no signed-in learner: nothing written.");
            return string.Empty;
        }
        return await StartAdHocSessionAsync(owner, activityType, resourceId, skillId, vocabularyWordIds,
            estimatedMinutes, ct).ConfigureAwait(false);
    }
    public Task<List<ActivityLogWeek>> GetActivityLogAsync(DateTime fromUtc, DateTime toUtc,
        ActivityCategory? filter = null, CancellationToken ct = default) =>
        throw NotOnDevice(nameof(GetActivityLogAsync));

    private sealed record PlanCard(string PlanItemId, string ActivityType, string? ResourceId, string? SkillId,
        int MinutesSpent, int EstimatedMinutes);

    private sealed record PlanRowProgress(DailyPlanCompletion Row, int Estimate);
}
