using System.Collections.Immutable;
using Microsoft.Extensions.Logging;
using SentenceStudio.Data;
using SentenceStudio.Services;

namespace SentenceStudio.Native;

/// <summary>One of the learner's videos, as the Video Watching picker lists it.</summary>
public sealed record NativeVideoOption(string ResourceId, string Title, DateTime AddedAt);

/// <summary>
/// What the Video Watching tile starts: a launch when the focus's content holds a video, or
/// else the learner's recently added videos to pick from (empty when they have none).
/// </summary>
public sealed record NativeVideoChoice(NativeActivityLaunch? Launch, ImmutableArray<NativeVideoOption> Recent);

/// <summary>
/// Starts Video Watching outside a plan step (Study dashboard redesign, 2026-12-15): with the
/// first of the focus's resources that is a playable video, or with a video the learner picks
/// from their recently added ones. Only the owner's own video resources are offered or opened.
/// </summary>
public sealed class NativeVideoChooser(
    NativeActivityOwner owner,
    NativePlanLeaseFactory plans,
    LearningResourceRepository resources,
    VideoWatchingService videos,
    ILogger<NativeVideoChooser> logger)
{
    /// <summary>How many recently added videos the picker offers.</summary>
    public const int RecentLimit = 10;

    /// <summary>
    /// The launch for the first of <paramref name="preferredResourceIds"/> that is a playable
    /// video, or the recent videos when none is. Null when the owner is absent or changed.
    /// </summary>
    public async Task<NativeVideoChoice?> ChooseAsync(
        string userId, IReadOnlyList<string> preferredResourceIds, CancellationToken cancellationToken = default)
    {
        if (!owner.IsActive(userId))
        {
            logger.LogWarning("Video Watching choice refused an absent or changed owner.");
            return null;
        }
        var playable = await PlayableAsync(userId, cancellationToken);
        if (!owner.IsActive(userId))
            return null;
        foreach (var id in preferredResourceIds)
        {
            if (playable.FirstOrDefault(video => video.ResourceId == id) is { } match)
                return new(Launch(userId, match.ResourceId), []);
        }
        return new(null, [.. playable.Take(RecentLimit)]);
    }

    /// <summary>The launch for one of the owner's playable videos, or null when it is not one.</summary>
    public async Task<NativeActivityLaunch?> FromVideoAsync(
        string userId, string resourceId, CancellationToken cancellationToken = default)
    {
        if (!owner.IsActive(userId) || string.IsNullOrWhiteSpace(resourceId))
            return null;
        var playable = await PlayableAsync(userId, cancellationToken);
        if (!owner.IsActive(userId) || playable.All(video => video.ResourceId != resourceId))
        {
            logger.LogWarning("Video Watching launch refused a resource that is not the owner's playable video.");
            return null;
        }
        return Launch(userId, resourceId);
    }

    // The owner's video resources in their target language (TargetLanguageScope) with a URL the
    // player can open, newest added first.
    private async Task<ImmutableArray<NativeVideoOption>> PlayableAsync(string userId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var owned = await resources.GetResourcesInTargetLanguageAsync(userId, "Video", cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return [.. owned
            .Where(resource => resource.UserProfileId == userId
                && !string.IsNullOrWhiteSpace(resource.MediaUrl)
                && videos.ExtractYouTubeVideoId(resource.MediaUrl) is not null)
            .OrderByDescending(resource => resource.CreatedAt)
            .Select(resource => new NativeVideoOption(resource.Id, resource.Title ?? string.Empty, resource.CreatedAt))];
    }

    private NativeActivityLaunch Launch(string userId, string resourceId)
    {
        var definition = NativeActivityCatalog.ForRoute(NativeActivityCatalog.VideoWatching);
        using var lease = plans.ForOwner(userId);
        return new NativeActivityLaunch(
            NativeActivityCatalog.VideoWatching, userId, lease.LocalDate, PlanItemId: null,
            [resourceId], SkillId: null, [], DueOnly: false,
            TimerResourceId: resourceId, ActivityType: definition?.TimerType);
    }
}
