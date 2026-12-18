using System.Collections.Immutable;
using SentenceStudio.Data;

namespace SentenceStudio.Services;

/// <summary>One of the learner's videos, as the Video Watching picker lists it.</summary>
public sealed record StudyVideoOption(string ResourceId, string Title, DateTime AddedAt);

/// <summary>
/// What the Study page's Video Watching tile opens outside a plan step, the same on every client:
/// the first of the focus's resources that is one of the owner's playable videos, or else a video
/// the learner picks from their recently added ones. Only the owner's own videos are offered.
/// </summary>
public static class StudyVideos
{
    /// <summary>How many recently added videos the picker offers.</summary>
    public const int RecentLimit = 10;

    /// <summary>
    /// The owner's video resources in their target language (TargetLanguageScope) with a URL the
    /// player can open, newest added first.
    /// </summary>
    public static async Task<ImmutableArray<StudyVideoOption>> PlayableAsync(
        LearningResourceRepository resources, VideoWatchingService videos, string owner,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        cancellationToken.ThrowIfCancellationRequested();
        var owned = await resources.GetResourcesInTargetLanguageAsync(owner, "Video", cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return [.. owned
            .Where(resource => resource.UserProfileId == owner
                && !string.IsNullOrWhiteSpace(resource.MediaUrl)
                && videos.ExtractYouTubeVideoId(resource.MediaUrl) is not null)
            .OrderByDescending(resource => resource.CreatedAt)
            .Select(resource => new StudyVideoOption(resource.Id, resource.Title ?? string.Empty, resource.CreatedAt))];
    }

    /// <summary>The first of <paramref name="preferredResourceIds"/> that is a playable video, or null.</summary>
    public static StudyVideoOption? Preferred(
        IEnumerable<string> preferredResourceIds, IReadOnlyList<StudyVideoOption> playable)
    {
        foreach (var id in preferredResourceIds)
        {
            if (playable.FirstOrDefault(video => video.ResourceId == id) is { } match)
                return match;
        }
        return null;
    }
}
