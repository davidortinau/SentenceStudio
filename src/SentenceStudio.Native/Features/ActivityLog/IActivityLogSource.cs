using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Data;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Features.ActivityLog;

/// <summary>What the Activity Log reads of one owner's plan history, from EF or from the device's own database.</summary>
internal sealed record ActivityLogRows(
    List<DailyPlanCompletion> Completions, bool HasMore,
    IReadOnlyDictionary<string, string?> ResourceNames, IReadOnlyDictionary<string, string?> SkillNames);

internal interface IActivityLogSource
{
    /// <summary>
    /// The owner's completions dated <paramref name="fromDate"/> to <paramref name="toDate"/> (oldest
    /// first, then by creation and ID); whether an earlier one of <paramref name="eligibleTypes"/>
    /// exists; and, for the rows found, the titles of the owner's resources and not archived skills.
    /// </summary>
    Task<ActivityLogRows> ReadAsync(
        string owner, DateTime fromDate, DateTime toDate, IReadOnlyCollection<string> eligibleTypes,
        CancellationToken cancellationToken);
}

internal sealed class EfActivityLogSource(IServiceProvider services) : IActivityLogSource
{
    public async Task<ActivityLogRows> ReadAsync(
        string userId, DateTime fromDate, DateTime toDate, IReadOnlyCollection<string> eligibleTypes,
        CancellationToken cancellationToken)
    {
        var db = services.GetRequiredService<ApplicationDbContext>();
        var completions = await db.DailyPlanCompletions.AsNoTracking()
            .Where(row => row.UserProfileId == userId
                && row.Date >= fromDate && row.Date <= toDate)
            .OrderBy(row => row.Date)
            .ThenBy(row => row.CreatedAt)
            .ThenBy(row => row.Id)
            .ToListAsync(cancellationToken);
        var hasMore = await db.DailyPlanCompletions.AsNoTracking()
            .AnyAsync(row => row.UserProfileId == userId
                && row.Date < fromDate
                && eligibleTypes.Contains(row.ActivityType), cancellationToken);
        if (completions.Count == 0)
            return new(completions, hasMore, new Dictionary<string, string?>(), new Dictionary<string, string?>());

        var resourceIds = completions
            .Where(row => !string.IsNullOrWhiteSpace(row.ResourceId))
            .Select(row => row.ResourceId!).Distinct(StringComparer.Ordinal)
            .ToArray();
        var skillIds = completions
            .Where(row => !string.IsNullOrWhiteSpace(row.SkillId))
            .Select(row => row.SkillId!).Distinct(StringComparer.Ordinal)
            .ToArray();
        var resourceNames = await db.LearningResources.AsNoTracking()
            .Where(resource => resource.UserProfileId == userId
                && resourceIds.Contains(resource.Id))
            .ToDictionaryAsync(resource => resource.Id,
                resource => resource.Title, cancellationToken);
        // The source uses SkillProfileRepository.ListAsync's default, which
        // excludes archived skills even when an older completion is retained.
        var skillNames = await db.SkillProfiles.AsNoTracking()
            .Where(skill => skill.UserProfileId == userId && !skill.IsArchived
                && skillIds.Contains(skill.Id))
            .ToDictionaryAsync(skill => skill.Id,
                skill => skill.Title, cancellationToken);
        return new(completions, hasMore, resourceNames, skillNames);
    }
}
