using System.Data;
using Microsoft.EntityFrameworkCore;
using SentenceStudio.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Native.Device.Plans;
using SentenceStudio.Services.Plans;

namespace SentenceStudio.Native.Adapters;

/// <summary>
/// Serializes the owner/local-day absence check and PlanService's first write on
/// the same SQLite connection. An existing plan is returned without invoking
/// generation, so competing create-if-absent calls cannot regenerate its cards.
/// On the device build the same compare-and-create is one write transaction of the owner's
/// device database (<see cref="DevicePlanService"/>).
/// </summary>
public sealed class NativePlanCreationAdapter(
    NativePlanLeaseFactory leases,
    IUserScopeProvider userScope,
    IPreferencesService preferences) : INativePlanCreation
{
    public async Task<NativePlanCreateResult> CreateIfAbsentAsync(
        string userId, DateOnly localDate, CancellationToken cancellationToken)
    {
        RequireActiveOwner(userId);
        cancellationToken.ThrowIfCancellationRequested();

        using var lease = leases.ForOwner(userId);
        if (lease.LocalDate != localDate)
            throw new InvalidOperationException("Plan creation requires the current user-local date.");
        if (lease.Service is DevicePlanService device)
        {
            var (plan, created) = await device.CreateIfAbsentAsync(
                localDate, () => RequireActiveOwner(userId), cancellationToken);
            return new NativePlanCreateResult(plan, created);
        }

        var db = lease.RequireDatabase();
        if (!db.Database.IsSqlite())
            throw new NotSupportedException("Native plan creation requires SQLite writer serialization.");

        // SQLite's non-deferred transaction acquires the writer reservation
        // before GetTodayAsync. Both competing callers must therefore re-read
        // under that reservation, not race a separate check against a later
        // GenerateTodayAsync call.
        await using var transaction = await db.Database
            .BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);

        RequireActiveOwner(userId);
        if (!await db.UserProfiles.AsNoTracking()
                .AnyAsync(profile => profile.Id == userId, cancellationToken))
            throw new UnauthorizedAccessException("Plan creation requires a local owner profile.");

        var existing = await lease.Service.GetTodayAsync(cancellationToken);
        RequireActiveOwner(userId);
        if (existing is { Items.Count: > 0 })
        {
            await transaction.CommitAsync(cancellationToken);
            return new NativePlanCreateResult(existing, Created: false);
        }

        // Older clients can leave active completion rows without their
        // DailyPlan parent. Archive-only days are safe to generate again, and
        // so are Choose My Own ("adhoc-") rows: PlanService never loads,
        // archives or rewrites them when it generates a plan.
        // Only this language's rows count. Another language's plan for the day is its own, and an
        // older client's rows with no language cannot collide: item IDs carry the language.
        var dateKey = localDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var language = await PlanLanguage.CurrentAsync(db, userId, cancellationToken);
        if (existing is null && await db.DailyPlanCompletions.AsNoTracking()
                .AnyAsync(row => row.UserProfileId == userId && row.Date == dateKey
                    && row.Language == language
                    && !row.IsArchived && !row.PlanItemId.StartsWith("adhoc-"),
                    cancellationToken))
            throw new NotSupportedException(
                "Plan creation refused existing activity rows without a plan.");

        var generated = await lease.GenerateNativeTodayAsync(cancellationToken);
        if (generated.GeneratedForDate != localDate)
            throw new InvalidOperationException("Generated plan has a different user-local date.");
        RequireActiveOwner(userId);

        // Created means the insert committed, not merely that the generator
        // returned a plan while a transaction was still in flight.
        await transaction.CommitAsync(cancellationToken);
        return new NativePlanCreateResult(generated, Created: true);
    }

    private void RequireActiveOwner(string userId)
    {
        if (string.IsNullOrWhiteSpace(userId)
            || !userScope.TryGetUserProfileId(out var activeOwner)
            || !string.Equals(activeOwner, userId, StringComparison.Ordinal)
            || !string.Equals(
                preferences.Get(SentenceStudio.Services.ActiveProfile.PreferenceKey, string.Empty),
                userId, StringComparison.Ordinal))
            throw new UnauthorizedAccessException("Plan creation requires the active owner.");
    }
}
