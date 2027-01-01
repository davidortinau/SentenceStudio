using System.Collections.Immutable;
using Microsoft.Extensions.Logging;
using SentenceStudio.Data;
using SentenceStudio.Data.Stores;
using SentenceStudio.Services;

namespace SentenceStudio.Native;

/// <summary>
/// What an activity that needs a resource starts with: a launch when one that was chosen works for it,
/// or else the learner's resources to pick from (empty when none of theirs works).
/// </summary>
public sealed record NativeResourceChoice(NativeActivityLaunch? Launch, ImmutableArray<ActivityResourceOption> Offered);

/// <summary>
/// Starts Reading or Video Watching outside a plan step (<see cref="ActivityResources"/>): with the first of
/// the focus's resources that works for it, or with one the learner picks. Only the owner's own resources
/// are offered or opened.
/// </summary>
public sealed class NativeResourceChooser(
    NativeActivityOwner owner,
    NativePlanLeaseFactory plans,
    ILearningResourceStore resources,
    ILogger<NativeResourceChooser> logger)
{
    /// <summary>
    /// The launch for the first of <paramref name="preferredResourceIds"/> that works for the activity, or
    /// those to pick from when none does. Null when the owner is absent or changed.
    /// </summary>
    public async Task<NativeResourceChoice?> ChooseAsync(
        string userId, string route, IReadOnlyList<string> preferredResourceIds, CancellationToken cancellationToken = default)
    {
        if (!ActivityResources.Asks(route) || !owner.IsActive(userId))
        {
            logger.LogWarning("The resource choice for {Route} refused an absent or changed owner.", route);
            return null;
        }
        var working = await ActivityResources.WorkingAsync(resources, userId, route, cancellationToken);
        if (!owner.IsActive(userId))
            return null;
        return ActivityResources.Preferred(preferredResourceIds, working) is { } match
            ? new(Launch(userId, route, match.ResourceId), []) : new(null, working);
    }

    /// <summary>The launch for one of the owner's resources that works for the activity, or null when it is not one.</summary>
    public async Task<NativeActivityLaunch?> FromPickAsync(
        string userId, string route, string resourceId, CancellationToken cancellationToken = default)
    {
        if (!ActivityResources.Asks(route) || !owner.IsActive(userId) || string.IsNullOrWhiteSpace(resourceId))
            return null;
        var working = await ActivityResources.WorkingAsync(resources, userId, route, cancellationToken);
        if (!owner.IsActive(userId) || working.All(option => option.ResourceId != resourceId))
        {
            logger.LogWarning("A launch of {Route} refused a resource that does not work for it or is not the owner's.", route);
            return null;
        }
        return Launch(userId, route, resourceId);
    }

    private NativeActivityLaunch Launch(string userId, string route, string resourceId)
    {
        using var lease = plans.ForOwner(userId);
        return new NativeActivityLaunch(
            route, userId, lease.LocalDate, PlanItemId: null, [resourceId], SkillId: null, [], DueOnly: false,
            TimerResourceId: resourceId, ActivityType: NativeActivityCatalog.ForRoute(route)?.TimerType);
    }
}
