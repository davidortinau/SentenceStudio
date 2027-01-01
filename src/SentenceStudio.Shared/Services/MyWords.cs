using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Services;

/// <summary>
/// My Words: the list a word goes into when it would otherwise be in none of the learner's
/// resources (smart lists do not count), so the daily plan still reaches it. One per learner and
/// language (docs/sync-contract.md, "My Words"). This is the rule alone; the device
/// (<c>DeviceMyWords</c>) and the server (<c>MyWordsLinks</c>) each carry it out in the caller's
/// transaction.
/// </summary>
public static class MyWords
{
    public const string Title = "My Words";

    public const string Tag = "my-words";

    public const string MediaType = "Vocabulary List";

    /// <summary>Whether a resource is a My Words list. Its ID says so: a learner can edit its title and tags.</summary>
    public static bool Is(string? resourceId) =>
        resourceId?.StartsWith(SyncIds.MyWordsPrefix, StringComparison.Ordinal) == true;

    /// <summary>
    /// The language of the list a word belongs in: its own, else that of the resource it is
    /// leaving (a word without a language is studied in its resource's), else the learner's target
    /// language.
    /// </summary>
    public static string LanguageFor(string? wordLanguage, string? leavingLanguage, string? targetLanguage)
    {
        foreach (var language in new[] { wordLanguage, leavingLanguage, targetLanguage })
            if (!IsUnknown(language))
                return LearnerProfileOptions.NormalizeLanguage(language)!;
        return "Other";
    }

    public static bool SameLanguage(string? one, string? other) =>
        string.Equals(one?.Trim(), other?.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>The list as it is made on every client.</summary>
    public static LearningResource NewList(string id, string owner, string language, DateTime now) => new()
    {
        Id = id, UserProfileId = owner, Title = Title, Tags = Tag, MediaType = MediaType, Language = language,
        CreatedAt = now, UpdatedAt = now,
    };

    public readonly record struct Word(string Id, string? Language);

    /// <summary>A word's link to one of the learner's resources that is not a smart list.</summary>
    public readonly record struct Link(string WordId, string ResourceId, string? ResourceLanguage);

    /// <summary>Words to put in the My Words list of a language, and links to a My Words list of another language to remove.</summary>
    public sealed record Changes(
        IReadOnlyList<(string Language, IReadOnlyList<string> WordIds)> Join, IReadOnlyList<Link> Leave);

    /// <summary>
    /// What must change so that each of <paramref name="words"/> is in at least one resource. A word
    /// with a language of its own also leaves a My Words list of another language. When
    /// <paramref name="relabelledList"/>, a My Words list, was just given another language,
    /// <paramref name="leavingLanguage"/> is the one it had, and a word without a language leaves it
    /// with that one.
    /// </summary>
    public static Changes Plan(IReadOnlyCollection<Word> words, IReadOnlyCollection<Link> links,
        string? leavingLanguage, string? targetLanguage, string? relabelledList = null)
    {
        var byWord = links.ToLookup(link => link.WordId, StringComparer.Ordinal);
        var leave = new List<Link>();
        var join = new List<(string Language, string WordId)>();
        foreach (var word in words)
        {
            var unknown = IsUnknown(word.Language);
            var wrong = byWord[word.Id].Where(link => Is(link.ResourceId)
                && (!unknown || link.ResourceId == relabelledList && !IsUnknown(leavingLanguage))
                && !SameLanguage(link.ResourceLanguage, unknown ? leavingLanguage : word.Language)).ToList();
            leave.AddRange(wrong);
            if (byWord[word.Id].Count() == wrong.Count)
                join.Add((LanguageFor(word.Language, leavingLanguage, targetLanguage), word.Id));
        }
        return new Changes(
            join.GroupBy(item => item.Language, StringComparer.OrdinalIgnoreCase)
                .Select(group => (group.Key, (IReadOnlyList<string>)group.Select(item => item.WordId).ToArray())).ToArray(),
            leave);
    }

    private static bool IsUnknown(string? language) =>
        VocabularyDuplicatePolicy.IsUnknownLanguage(language) || SameLanguage(language, "Other");
}
