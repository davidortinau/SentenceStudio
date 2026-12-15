using Microsoft.EntityFrameworkCore;
using SentenceStudio.Data;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Services.Plans;

/// <summary>
/// One plan per learner, day and target language (Captain 2026-12-15): switching language keeps
/// each language's plan and its progress for the day. A plan's items have IDs that include the
/// language (<see cref="SentenceStudio.Services.PlanGeneration.PlanConverter.GeneratePlanItemId"/>),
/// so a lookup by item ID never crosses languages; these helpers find the plan row itself.
/// </summary>
public static class PlanLanguage
{
    /// <summary>The language a plan is stored under: the target language, trimmed; null when blank.</summary>
    public static string? Normalize(string? targetLanguage) =>
        string.IsNullOrWhiteSpace(targetLanguage) ? null : targetLanguage.Trim();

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
    public static IQueryable<DailyPlan> PlanOfItem(
        this ApplicationDbContext db, string userId, DateTime dateKey, string planItemId) =>
        db.DailyPlans.Where(plan => plan.UserProfileId == userId && plan.Date == dateKey
            && db.DailyPlanCompletions.Any(item => item.UserProfileId == userId && item.Date == dateKey
                && item.PlanItemId == planItemId && item.Language == plan.Language));
}
