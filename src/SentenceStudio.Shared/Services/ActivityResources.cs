using System.Collections.Immutable;
using SentenceStudio.Data.Stores;
using SentenceStudio.Services.Progress;
using SentenceStudio.Shared.Models;
using SentenceStudio.Shared.Reading;

namespace SentenceStudio.Services;

/// <summary>One of the learner's resources, as the picker of an activity lists it.</summary>
public sealed record ActivityResourceOption(string ResourceId, string Title, DateTime AddedAt);

/// <summary>
/// What Reading and Video Watching open outside a plan step, the same on every client: the first of the
/// focus's resources that works for the activity, or else one the learner picks from all of theirs that
/// do. Only the owner's own resources are offered.
/// </summary>
public static class ActivityResources
{
    /// <summary>From this many on, the picker has a search field.</summary>
    public const int SearchFrom = 9;

    /// <summary>Whether the activity asks which resource to use when none was chosen.</summary>
    public static bool Asks(string? route) => route is StudyBoardRules.ReadingRoute or StudyBoardRules.VideoWatchingRoute;

    /// <summary>The same test the activity makes when it opens: a text with sentences, or a video its player can open.</summary>
    public static bool Works(string route, LearningResource resource) => route switch
    {
        StudyBoardRules.ReadingRoute => !string.IsNullOrWhiteSpace(resource.Transcript) && ReadingLayout.Parse(resource.Transcript).Sentences.Length > 0,
        StudyBoardRules.VideoWatchingRoute => !string.IsNullOrWhiteSpace(resource.MediaUrl) && VideoWatchingService.TryExtractVideoId(resource.MediaUrl) is not null,
        _ => false,
    };

    /// <summary>The owner's resources in their target language that work for the activity, newest added first.</summary>
    public static async Task<ImmutableArray<ActivityResourceOption>> WorkingAsync(
        ILearningResourceStore resources, string owner, string route, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        cancellationToken.ThrowIfCancellationRequested();
        var owned = await resources.GetResourcesInTargetLanguageAsync(owner, cancellationToken: cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return [.. owned
            .Where(resource => resource.UserProfileId == owner && !resource.IsSmartResource && Works(route, resource))
            .OrderByDescending(resource => resource.CreatedAt)
            .Select(resource => new ActivityResourceOption(resource.Id, resource.Title ?? string.Empty, resource.CreatedAt))];
    }

    /// <summary>The first of <paramref name="preferredResourceIds"/> that works, or null.</summary>
    public static ActivityResourceOption? Preferred(
        IEnumerable<string> preferredResourceIds, IReadOnlyList<ActivityResourceOption> working) =>
        preferredResourceIds.Select(id => working.FirstOrDefault(option => option.ResourceId == id)).FirstOrDefault(match => match is not null);

    /// <summary>Those with the words of <paramref name="search"/> in their title.</summary>
    public static ImmutableArray<ActivityResourceOption> Found(ImmutableArray<ActivityResourceOption> options, string? search)
    {
        var words = (search ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return words.Length == 0 ? options
            : [.. options.Where(option => words.All(word => option.Title.Contains(word, StringComparison.CurrentCultureIgnoreCase)))];
    }

    /// <summary>The picker's texts for an activity: its title, and what it says when nothing works.</summary>
    public static (string Title, string None) Keys(string route) => route == StudyBoardRules.ReadingRoute
        ? ("Study_ChooseText", "Study_NoTexts") : ("Study_ChooseVideo", "Study_NoVideos");
}
