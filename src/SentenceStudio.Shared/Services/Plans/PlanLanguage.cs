using Microsoft.EntityFrameworkCore;
using SentenceStudio.Data;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Services.Plans;

/// <summary>
/// One plan per learner, day and target language (the product owner's rule): switching language keeps
/// each language's plan and its progress for the day. A plan's items have IDs that include the
/// language (<see cref="SentenceStudio.Services.PlanGeneration.PlanConverter.GeneratePlanItemId"/>),
/// so a lookup by item ID never crosses languages; these helpers find the plan row itself.
/// </summary>
public static class PlanLanguage
{
    /// <summary>
    /// The language a plan is stored under: the target language, trimmed and in the app's own
    /// spelling when it is one of the app's languages ("korean" is "Korean"), so a difference in
    /// letter case never splits a day's plan; null when blank.
    /// </summary>
    public static string? Normalize(string? targetLanguage)
    {
        if (string.IsNullOrWhiteSpace(targetLanguage))
            return null;
        var trimmed = targetLanguage.Trim();
        return SentenceStudio.Contracts.Profiles.LearnerProfileOptions.TargetLanguages
            .FirstOrDefault(known => string.Equals(known, trimmed, StringComparison.OrdinalIgnoreCase)) ?? trimmed;
    }

    /// <summary>The owner's current target language, as plans are keyed. Null with no owner or none set.</summary>
    public static async Task<string?> CurrentAsync(ApplicationDbContext db, string? userId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(userId))
            return null;
        var target = await db.UserProfiles.AsNoTracking()
            .Where(profile => profile.Id == userId)
            .Select(profile => profile.TargetLanguage)
            .FirstOrDefaultAsync(ct)
            .ConfigureAwait(false);
        return Normalize(target);
    }

    /// <summary>The owner's plan rows for a day in one language.</summary>
    public static IQueryable<DailyPlan> ForDay(
        this IQueryable<DailyPlan> plans, string userId, DateTime dateKey, string? language) =>
        plans.Where(plan => plan.UserProfileId == userId && plan.Date == dateKey && plan.Language == language);

    /// <summary>
    /// The plan a day's item belongs to: the owner's plan for that day in the item's language.
    /// </summary>
    /// <remarks>
    /// At most one row: plans with no language (older clients') are not held to one per day by
    /// the unique key, so the newest is taken.
    /// </remarks>
    public static IQueryable<DailyPlan> PlanOfItem(
        this ApplicationDbContext db, string userId, DateTime dateKey, string planItemId) =>
        db.DailyPlans.Where(plan => plan.UserProfileId == userId && plan.Date == dateKey
                && db.DailyPlanCompletions.Any(item => item.UserProfileId == userId && item.Date == dateKey
                    && item.PlanItemId == planItemId && item.Language == plan.Language))
            .OrderByDescending(plan => plan.GeneratedAtUtc)
            .Take(1);
}
