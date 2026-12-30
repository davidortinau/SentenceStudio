using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using SentenceStudio.Contracts.Plans;
using SentenceStudio.DeviceData;
using SentenceStudio.DeviceData.Sync;
using SentenceStudio.Services;
using SentenceStudio.Services.Plans;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Device.Plans;

/// <summary>
/// Today's plan on the device database: the <see cref="IPlanService"/> members the native app
/// uses (read today's plan, generate it, log progress, complete an item, its snapshot), with
/// <see cref="PlanService"/>'s rules from <see cref="PlanDayRules"/> and the queries in SQL.
/// Every write is one transaction that also queues the rows' changes for sync.
/// </summary>
/// <remarks>
/// Generation runs the deterministic planner read-only, as <see cref="PlanService.GenerateNativeTodayAsync"/>
/// does: smart-list seeding writes through the EF repository, which the device build does not
/// have. Resetting a plan deletes its row, which the sync protocol cannot carry yet, and the
/// coach revisions are the server's; those members refuse with <see cref="NotSupportedException"/>.
/// </remarks>
public sealed class DevicePlanService(
    DeviceDatabases databases,
    IUserScopeProvider scope,
    IPlanDateContext dateContext,
    IDeterministicPlanGenerator deterministic,
    IPlanCopyProvider copy,
    ILogger<DevicePlanService> logger) : IPlanService
{
    public async Task<TodaysPlanDto?> GetTodayAsync(CancellationToken ct = default)
    {
        var owner = scope.UserProfileId;
        var todayLocal = dateContext.UserLocalDate;
        var database = await databases.ForOwnerAsync(owner, ct).ConfigureAwait(false);
        await using var connection = await database.OpenAsync(ct).ConfigureAwait(false);
        return await TodayInAsync(connection, null, owner, todayLocal, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// The device has one generation path: the deterministic planner, read-only
    /// (<see cref="GenerateNativeTodayAsync"/>); the requested strategy is not used.
    /// </summary>
    public Task<TodaysPlanDto> GenerateTodayAsync(GenerateTodaysPlanRequest request, CancellationToken ct = default) =>
        GenerateNativeTodayAsync(ct);

    /// <summary>
    /// Generates today's plan and merges it with the day's rows in one write transaction, so a
    /// regeneration is all or nothing without a transaction of the caller's.
    /// </summary>
    public Task<TodaysPlanDto> GenerateNativeTodayAsync(CancellationToken ct = default) => GenerateNativeTodayAsync(keepResource: false, ct);

    /// <summary>Makes today's plan again on the resource it is built on, so the steps done on it stay.</summary>
    public Task<TodaysPlanDto> RemakeTodayAsync(CancellationToken ct = default) => GenerateNativeTodayAsync(keepResource: true, ct);

    private async Task<TodaysPlanDto> GenerateNativeTodayAsync(bool keepResource, CancellationToken ct)
    {
        var owner = scope.UserProfileId;
        var todayLocal = dateContext.UserLocalDate;
        var database = await databases.ForOwnerAsync(owner, ct).ConfigureAwait(false);
        return await database.WriteAsync(
            (connection, transaction) => GenerateInAsync(connection, transaction, owner, todayLocal, ct, keepResource), ct)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Today's plan when it exists, else a generated one, decided and written in one write
    /// transaction: two callers cannot both generate, and an existing plan's cards are never
    /// regenerated. <paramref name="requireOwner"/> runs at each step and throws when the active
    /// owner changed.
    /// </summary>
    internal async Task<(TodaysPlanDto Plan, bool Created)> CreateIfAbsentAsync(
        DateOnly localDate, Action requireOwner, CancellationToken ct)
    {
        var owner = scope.UserProfileId;
        var database = await databases.ForOwnerAsync(owner, ct).ConfigureAwait(false);
        return await database.WriteAsync(async (connection, transaction) =>
        {
            requireOwner();
            if (!await connection.ExistsAsync(transaction,
                    "SELECT 1 FROM \"UserProfile\" WHERE \"Id\" = @owner", ct, ("@owner", owner))
                    .ConfigureAwait(false))
                throw new UnauthorizedAccessException("Plan creation requires a local owner profile.");

            var existing = await TodayInAsync(connection, transaction, owner, localDate, ct).ConfigureAwait(false);
            requireOwner();
            if (existing is { Items.Count: > 0 })
                return (existing, false);

            // Older clients can leave active completion rows without their DailyPlan parent.
            // Archive-only days and Choose My Own ("adhoc-") rows are safe to generate over; only
            // this language's rows count (item IDs carry the language).
            var language = await LanguageInAsync(connection, transaction, owner, ct).ConfigureAwait(false);
            if (existing is null && await connection.ExistsAsync(transaction,
                    """
                    SELECT 1 FROM "DailyPlanCompletion"
                    WHERE "UserProfileId" = @owner AND "Date" = @date AND "Language" IS @language
                        AND "IsArchived" = 0 AND substr("PlanItemId", 1, 6) <> 'adhoc-'
                    """, ct,
                    ("@owner", owner), ("@date", PlanDayRules.ToDateKey(localDate)), ("@language", language))
                    .ConfigureAwait(false))
                throw new NotSupportedException("Plan creation refused existing activity rows without a plan.");

            var generated = await GenerateInAsync(connection, transaction, owner, localDate, ct).ConfigureAwait(false);
            if (generated.GeneratedForDate != localDate)
                throw new InvalidOperationException("Generated plan has a different user-local date.");
            requireOwner();
            return (generated, true);
        }, ct).ConfigureAwait(false);
    }

    public async Task<bool> UpdateProgressAsync(
        DateOnly planDate, string planItemId, int minutesSpent, CancellationToken ct = default)
    {
        var owner = scope.UserProfileId;
        var nowUtc = dateContext.UtcNow;
        var database = await databases.ForOwnerAsync(owner, ct).ConfigureAwait(false);
        return await database.WriteAsync(async (connection, transaction) =>
        {
            var row = await ActiveItemAsync(connection, transaction, owner, planDate, planItemId, ct)
                .ConfigureAwait(false);
            if (row is null)
                return false;
            var before = Copy(row);
            PlanDayRules.ApplyProgress(row, minutesSpent, nowUtc);
            await DevicePlanRows.RecordProgressAsync(connection, transaction, owner, before, row, nowUtc, ct)
                .ConfigureAwait(false);
            return true;
        }, ct).ConfigureAwait(false);
    }

    public async Task<PlanItemDto?> MarkCompleteAsync(
        DateOnly planDate, string planItemId, int minutesSpent, CancellationToken ct = default)
    {
        var owner = scope.UserProfileId;
        var nowUtc = dateContext.UtcNow;
        var dateKey = PlanDayRules.ToDateKey(planDate);
        var database = await databases.ForOwnerAsync(owner, ct).ConfigureAwait(false);
        return await database.WriteAsync<PlanItemDto?>(async (connection, transaction) =>
        {
            var row = await ActiveItemAsync(connection, transaction, owner, planDate, planItemId, ct)
                .ConfigureAwait(false);
            if (row is null)
                return null;
            var before = Copy(row);
            PlanDayRules.ApplyCompletion(row, minutesSpent, nowUtc);
            await DevicePlanRows.RecordProgressAsync(connection, transaction, owner, before, row, nowUtc, ct)
                .ConfigureAwait(false);

            // The plan the item belongs to: the owner's plan that day in the item's language,
            // newest first (PlanLanguage.PlanOfItem).
            var facts = await connection.FirstOrDefaultAsync(transaction,
                """
                SELECT p."FocusVocabularyFacts", p."NarrativeFacts" FROM "DailyPlan" p
                WHERE p."UserProfileId" = @owner AND p."Date" = @date
                    AND EXISTS (SELECT 1 FROM "DailyPlanCompletion" i
                        WHERE i."UserProfileId" = @owner AND i."Date" = @date AND i."PlanItemId" = @item
                            AND i."Language" IS p."Language")
                ORDER BY p."GeneratedAtUtc" DESC LIMIT 1
                """,
                reader => (Focus: reader.StrOrNull("FocusVocabularyFacts"), Narrative: reader.StrOrNull("NarrativeFacts")),
                ct, ("@owner", owner), ("@date", dateKey), ("@item", planItemId)).ConfigureAwait(false);
            var focus = PlanDayRules.PlanFocusVocabularyIds(facts.Focus, facts.Narrative, copy);
            return PlanDayRules.MapItem(row, focus, copy);
        }, ct).ConfigureAwait(false);
    }

    public async Task<PlanSnapshot> GetTodaySnapshotAsync(CancellationToken ct = default)
    {
        var owner = scope.UserProfileId;
        var todayLocal = dateContext.UserLocalDate;
        var todayKey = PlanDayRules.ToDateKey(todayLocal);
        var database = await databases.ForOwnerAsync(owner, ct).ConfigureAwait(false);
        await using var connection = await database.OpenAsync(ct).ConfigureAwait(false);
        var language = await LanguageInAsync(connection, null, owner, ct).ConfigureAwait(false);
        var completions = await CompletionsInAsync(connection, null, owner, todayKey, language, ct).ConfigureAwait(false);
        var plan = await PlanInAsync(connection, null, owner, todayKey, language, ct).ConfigureAwait(false);
        return PlanSnapshot.FromCompletions(todayLocal, completions) with { PlanId = plan?.Id };
    }

    /// <summary>The owner's plan for one day, as <see cref="GetTodayAsync"/> reads today's.</summary>
    internal async Task<(TodaysPlanDto? Plan, bool FocusChosenByLearner)> GetDayAsync(DateOnly day, CancellationToken ct)
    {
        var owner = scope.UserProfileId;
        var database = await databases.ForOwnerAsync(owner, ct).ConfigureAwait(false);
        await using var connection = await database.OpenAsync(ct).ConfigureAwait(false);
        var language = await LanguageInAsync(connection, null, owner, ct).ConfigureAwait(false);
        var plan = await PlanInAsync(connection, null, owner, PlanDayRules.ToDateKey(day), language, ct)
            .ConfigureAwait(false);
        var dto = await TodayInAsync(connection, null, owner, day, ct).ConfigureAwait(false);
        return (dto, PlanDayRules.IsCoachFocus(plan?.FocusVocabularyFacts));
    }

    /// <summary>
    /// Takes a day's plan out of view for a regeneration, as <c>ProgressService.ClearCachedPlanAsync</c>
    /// does: the plan row in the target language is deleted (queued as <c>row.delete</c>) and its
    /// active items, Choose My Own included, are archived (queued as <c>row.upsert</c>), so their
    /// time stays in the history. Another language's plan stays. A regeneration makes the plan
    /// again under the same day ID and brings back an archived item it plans again.
    /// </summary>
    internal async Task<bool> ClearDayAsync(DateOnly day, CancellationToken ct)
    {
        var owner = scope.UserProfileId;
        var nowUtc = dateContext.UtcNow;
        var dateKey = PlanDayRules.ToDateKey(day);
        var database = await databases.ForOwnerAsync(owner, ct).ConfigureAwait(false);
        return await database.WriteAsync(async (connection, transaction) =>
        {
            var language = await LanguageInAsync(connection, transaction, owner, ct).ConfigureAwait(false);
            var plan = await PlanInAsync(connection, transaction, owner, dateKey, language, ct).ConfigureAwait(false);
            var active = await connection.QueryAsync(transaction,
                $"""
                SELECT {DevicePlanRows.CompletionColumns} FROM "DailyPlanCompletion"
                WHERE "UserProfileId" = @owner AND "Date" = @date AND "Language" IS @language AND "IsArchived" = 0
                """,
                DevicePlanRows.ReadCompletion, ct, ("@owner", owner), ("@date", dateKey), ("@language", language))
                .ConfigureAwait(false);
            if (plan is not null)
            {
                await connection.ExecuteAsync(transaction,
                    "DELETE FROM \"DailyPlan\" WHERE \"Id\" = @id AND \"UserProfileId\" = @owner", ct,
                    ("@id", plan.Id), ("@owner", owner)).ConfigureAwait(false);
                await DeviceOutbox.EnqueueDeleteAsync(connection, transaction, owner, DevicePlanRows.PlanTable,
                    plan.Id, nowUtc, ct).ConfigureAwait(false);
            }
            foreach (var row in active)
            {
                var before = DevicePlanRows.Fields(row);
                row.IsArchived = true;
                row.UpdatedAt = nowUtc;
                await DevicePlanRows.UpdateChangedAsync(connection, transaction, owner, DevicePlanRows.CompletionTable,
                    row.Id, before, DevicePlanRows.Fields(row), nowUtc, ct).ConfigureAwait(false);
            }
            return plan is not null || active.Count > 0;
        }, ct).ConfigureAwait(false);
    }

    /// <summary>Today's plan out of view, as <see cref="ClearDayAsync"/> clears any day.</summary>
    public Task ResetTodayAsync(CancellationToken ct = default) =>
        ClearDayAsync(dateContext.UserLocalDate, ct);

    public Task<TodaysPlanDto?> RegenerateTodayAsync(CancellationToken ct = default) =>
        throw new NotSupportedException(
            "Regenerate through GenerateNativeTodayAsync on the device; it merges in one transaction.");

    public Task<PlanPreviewResult> PreviewPlanAsync(PlanConstraints? constraints, CancellationToken ct = default) =>
        throw new NotSupportedException("Plan previews are the server's (coach) on the device build.");

    public Task<PlanPreviewResult> PreviewPlanAsync(
        PlanConstraints? constraints, IReadOnlyList<string>? focusVocabularyWordIds, CancellationToken ct = default) =>
        throw new NotSupportedException("Plan previews are the server's (coach) on the device build.");

    public Task<PlanRevisionResult> ApplyCoachConstraintsAsync(
        CoachPlanRevisionRequest request, CancellationToken ct = default) =>
        throw new NotSupportedException("Coach plan revisions are the server's on the device build.");

    public Task<PlanRevisionResult> UndoCoachRevisionAsync(CoachPlanUndoRequest request, CancellationToken ct = default) =>
        throw new NotSupportedException("Coach plan revisions are the server's on the device build.");

    private async Task<TodaysPlanDto> GenerateInAsync(SqliteConnection connection, SqliteTransaction transaction,
        string owner, DateOnly todayLocal, CancellationToken ct, bool keepResource = false)
    {
        var language = await LanguageInAsync(connection, transaction, owner, ct).ConfigureAwait(false);
        var todayKey = PlanDayRules.ToDateKey(todayLocal);
        var nowUtc = dateContext.UtcNow;
        var existing = await CompletionsInAsync(connection, transaction, owner, todayKey, language, ct)
            .ConfigureAwait(false);

        // The planner reads through its own connections; WAL lets them run beside this
        // transaction, which has written nothing yet.
        var skeleton = await deterministic.GenerateAsync(
                new PlanBuildRequest
                {
                    UserProfileId = owner, AllowWrites = false,
                    PinnedResourceId = keepResource ? PlanDayRules.KeptResource(existing) : null,
                }, ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException("Native plan generation produced no feasible plan.");

        var projected = PlanDayRules.ProjectSkeleton(skeleton, todayKey, language, priorityOffset: 0, logger);
        var existingBefore = existing.Select(DevicePlanRows.Fields).ToList();
        var planRow = await PlanInAsync(connection, transaction, owner, todayKey, language, ct).ConfigureAwait(false);
        var planBefore = planRow is null ? null : DevicePlanRows.Fields(planRow);

        var merge = PlanDayRules.MergeGenerated(
            planRow, existing, projected, skeleton, PlanDayRules.ResolveStrategy("deterministic"),
            owner, todayKey, language, nowUtc);

        // A plan and its items made here take the IDs every device makes for that day and item
        // (SyncIds), so two devices that plan the same day offline meet as one row on the server,
        // which keeps the first and sends it to the other (docs/sync-contract.md).
        if (merge.PlanIsNew)
        {
            merge.Plan.Id = SyncIds.DailyPlan(owner, todayKey, language);
            await DevicePlanRows.InsertAsync(connection, transaction, owner, DevicePlanRows.PlanTable,
                merge.Plan.Id, DevicePlanRows.Fields(merge.Plan), nowUtc, ct).ConfigureAwait(false);
        }
        else
            await DevicePlanRows.UpdateChangedAsync(connection, transaction, owner, DevicePlanRows.PlanTable,
                merge.Plan.Id, planBefore!, DevicePlanRows.Fields(merge.Plan), nowUtc, ct).ConfigureAwait(false);
        for (var i = 0; i < existing.Count; i++)
            await DevicePlanRows.UpdateChangedAsync(connection, transaction, owner, DevicePlanRows.CompletionTable,
                existing[i].Id, existingBefore[i], DevicePlanRows.Fields(existing[i]), nowUtc, ct).ConfigureAwait(false);
        foreach (var added in merge.Added)
        {
            added.Id = SyncIds.DailyPlanCompletion(owner, todayKey, added.PlanItemId);
            // An item the plan dropped earlier today and has again: its archived row has this ID,
            // and comes back with the time already logged on it.
            var archived = await connection.FirstOrDefaultAsync(transaction,
                $"""
                SELECT {DevicePlanRows.CompletionColumns} FROM "DailyPlanCompletion"
                WHERE "Id" = @id AND "UserProfileId" = @owner
                """,
                DevicePlanRows.ReadCompletion, ct, ("@id", added.Id), ("@owner", owner)).ConfigureAwait(false);
            if (archived is null)
            {
                await DevicePlanRows.InsertAsync(connection, transaction, owner, DevicePlanRows.CompletionTable,
                    added.Id, DevicePlanRows.Fields(added), nowUtc, ct).ConfigureAwait(false);
                continue;
            }
            var archivedBefore = DevicePlanRows.Fields(archived);
            archived.IsArchived = false;
            archived.ActivityType = added.ActivityType;
            archived.ResourceId = added.ResourceId;
            archived.SkillId = added.SkillId;
            archived.EstimatedMinutes = added.EstimatedMinutes;
            archived.Priority = added.Priority;
            archived.UpdatedAt = nowUtc;
            await DevicePlanRows.UpdateChangedAsync(connection, transaction, owner, DevicePlanRows.CompletionTable,
                archived.Id, archivedBefore, DevicePlanRows.Fields(archived), nowUtc, ct).ConfigureAwait(false);
        }

        var streak = await StreakInAsync(connection, transaction, owner, todayLocal, ct).ConfigureAwait(false);
        var final = await CompletionsInAsync(connection, transaction, owner, todayKey, language, ct).ConfigureAwait(false);
        return PlanDayRules.BuildDto(merge.Plan, final, streak, copy);
    }

    private async Task<TodaysPlanDto?> TodayInAsync(SqliteConnection connection, SqliteTransaction? transaction,
        string owner, DateOnly todayLocal, CancellationToken ct)
    {
        var language = await LanguageInAsync(connection, transaction, owner, ct).ConfigureAwait(false);
        var todayKey = PlanDayRules.ToDateKey(todayLocal);
        var plan = await PlanInAsync(connection, transaction, owner, todayKey, language, ct).ConfigureAwait(false);
        if (plan is null)
            return null;
        var completions = await CompletionsInAsync(connection, transaction, owner, todayKey, language, ct)
            .ConfigureAwait(false);
        var streak = await StreakInAsync(connection, transaction, owner, todayLocal, ct).ConfigureAwait(false);
        return PlanDayRules.BuildDto(plan, completions, streak, copy);
    }

    /// <summary>The owner's target language as plans are keyed (<see cref="PlanLanguage.CurrentAsync"/>).</summary>
    private static async Task<string?> LanguageInAsync(SqliteConnection connection, SqliteTransaction? transaction,
        string owner, CancellationToken ct) =>
        PlanLanguageRules.Normalize(await connection.FirstOrDefaultAsync(transaction,
            "SELECT \"TargetLanguage\" FROM \"UserProfile\" WHERE \"Id\" = @owner",
            reader => reader.StrOrNull("TargetLanguage"), ct, ("@owner", owner)).ConfigureAwait(false));

    /// <summary>The owner's plan row for a day in one language (<see cref="PlanLanguage.ForDay"/>).</summary>
    private static Task<DailyPlan?> PlanInAsync(SqliteConnection connection, SqliteTransaction? transaction,
        string owner, DateTime dateKey, string? language, CancellationToken ct) =>
        connection.FirstOrDefaultAsync(transaction,
            $"""
            SELECT {DevicePlanRows.PlanColumns} FROM "DailyPlan"
            WHERE "UserProfileId" = @owner AND "Date" = @date AND "Language" IS @language
            LIMIT 1
            """,
            DevicePlanRows.ReadPlan, ct, ("@owner", owner), ("@date", dateKey), ("@language", language));

    /// <summary>
    /// The day's active plan items in one language, by priority: Choose My Own ("adhoc-") rows
    /// are not plan items (PlanService.LoadCompletionsAsync).
    /// </summary>
    private static Task<List<DailyPlanCompletion>> CompletionsInAsync(SqliteConnection connection,
        SqliteTransaction? transaction, string owner, DateTime dateKey, string? language, CancellationToken ct) =>
        connection.QueryAsync(transaction,
            $"""
            SELECT {DevicePlanRows.CompletionColumns} FROM "DailyPlanCompletion"
            WHERE "UserProfileId" = @owner AND "Date" = @date AND "Language" IS @language
                AND "IsArchived" = 0 AND substr("PlanItemId", 1, 6) <> 'adhoc-'
            ORDER BY "Priority", "PlanItemId"
            """,
            DevicePlanRows.ReadCompletion, ct, ("@owner", owner), ("@date", dateKey), ("@language", language));

    private static DailyPlanCompletion Copy(DailyPlanCompletion row) => new()
    {
        Id = row.Id,
        UserProfileId = row.UserProfileId,
        Date = row.Date,
        PlanItemId = row.PlanItemId,
        MinutesSpent = row.MinutesSpent,
        IsCompleted = row.IsCompleted,
        CompletedAt = row.CompletedAt,
    };

    private static Task<DailyPlanCompletion?> ActiveItemAsync(SqliteConnection connection,
        SqliteTransaction transaction, string owner, DateOnly planDate, string planItemId, CancellationToken ct) =>
        connection.FirstOrDefaultAsync(transaction,
            $"""
            SELECT {DevicePlanRows.CompletionColumns} FROM "DailyPlanCompletion"
            WHERE "UserProfileId" = @owner AND "Date" = @date AND "PlanItemId" = @item AND "IsArchived" = 0
            LIMIT 1
            """,
            DevicePlanRows.ReadCompletion, ct,
            ("@owner", owner), ("@date", PlanDayRules.ToDateKey(planDate)), ("@item", planItemId));

    /// <summary>Archived rows count: they are practice history (PlanService.ComputeStreakAsync).</summary>
    private static async Task<StreakDto> StreakInAsync(SqliteConnection connection, SqliteTransaction? transaction,
        string owner, DateOnly todayLocal, CancellationToken ct)
    {
        var days = await connection.QueryAsync(transaction,
            """
            SELECT DISTINCT "Date" FROM "DailyPlanCompletion"
            WHERE "UserProfileId" = @owner AND "IsCompleted" = 1 AND "Date" >= @since
            """,
            reader => reader.Time("Date"), ct,
            ("@owner", owner),
            ("@since", PlanDayRules.ToDateKey(todayLocal.AddDays(-PlanDayRules.StreakLookbackDays))))
            .ConfigureAwait(false);
        return PlanDayRules.ComputeStreak(days, todayLocal);
    }
}
