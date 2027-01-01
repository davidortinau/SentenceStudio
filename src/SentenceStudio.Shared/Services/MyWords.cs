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
    public const string Tag = "my-words";

    public const string MediaType = "Vocabulary List";

    /// <summary>
    /// A list's title, the same on every device whatever its display language: "My Words (Korean)".
    /// </summary>
    public static string TitleFor(string language) =>
        $"My Words ({LearnerProfileOptions.NormalizeLanguage(language) ?? "Other"})";

    /// <summary>
    /// Whether a resource is a My Words list. Its ID says so: a learner can edit its title and tags.
    /// Its language is fixed: every save keeps the stored one.
    /// </summary>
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
        Id = id, UserProfileId = owner, Title = TitleFor(language), Tags = Tag, MediaType = MediaType, Language = language,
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
    /// with a language of its own also leaves a My Words list of another language.
    /// </summary>
    public static Changes Plan(IReadOnlyCollection<Word> words, IReadOnlyCollection<Link> links,
        string? leavingLanguage, string? targetLanguage)
    {
        var byWord = links.ToLookup(link => link.WordId, StringComparer.Ordinal);
        var leave = new List<Link>();
        var join = new List<(string Language, string WordId)>();
        foreach (var word in words)
        {
            var wrong = byWord[word.Id].Where(link => !Fits(link.ResourceId, link.ResourceLanguage, word.Language)).ToList();
            leave.AddRange(wrong);
            if (byWord[word.Id].Count() == wrong.Count)
                join.Add((LanguageFor(word.Language, leavingLanguage, targetLanguage), word.Id));
        }
        return new Changes(
            join.GroupBy(item => item.Language, StringComparer.OrdinalIgnoreCase)
                .Select(group => (group.Key, (IReadOnlyList<string>)group.Select(item => item.WordId).ToArray())).ToArray(),
            leave);
    }

    /// <summary>Whether a word can be in the resource: a My Words list holds words of its language alone.</summary>
    public static bool Fits(string resourceId, string? resourceLanguage, string? wordLanguage) =>
        !Is(resourceId) || IsUnknown(wordLanguage) || SameLanguage(resourceLanguage, wordLanguage);

    /// <summary>
    /// The resources a word leaves at once, the one whose language counts for a word without one
    /// last: the stores and the word form's note must agree on it.
    /// </summary>
    public static IEnumerable<T> LeavingOrder<T>(IEnumerable<T> resources, Func<T, string> id, Func<T, string?> language) =>
        resources.OrderBy(resource => IsUnknown(language(resource)) ? 0 : 1)
            .ThenByDescending(id, StringComparer.Ordinal);

    /// <summary>A resource as a word form lists it.</summary>
    public readonly record struct Choice(string Id, string? Title, string? Language, bool IsSmart);

    /// <summary>
    /// What a word form says under its resources: null when one is chosen (a smart list does not
    /// count), else the My Words list the word goes into when saved, or (Stays) the one it is
    /// being taken out of, which keeps it until it has another resource.
    /// </summary>
    public static (bool Stays, string ListTitle)? Note(IReadOnlyCollection<Choice> available,
        IReadOnlyCollection<string> chosen, IReadOnlyCollection<string> stored, string? wordLanguage, string? targetLanguage)
    {
        var byId = available.ToDictionary(resource => resource.Id, StringComparer.Ordinal);
        if (chosen.Any(id => !byId.TryGetValue(id, out var resource) || !resource.IsSmart))
            return null;
        var left = LeavingOrder(stored.Where(byId.ContainsKey).Select(id => byId[id]).Where(resource => !resource.IsSmart),
            resource => resource.Id, resource => resource.Language).ToList();
        foreach (var list in left.Where(resource => Is(resource.Id)))
            return (true, list.Title ?? TitleFor(list.Language ?? string.Empty));
        var language = LanguageFor(wordLanguage, left.LastOrDefault().Language, targetLanguage);
        var made = available.FirstOrDefault(resource => Is(resource.Id) && SameLanguage(resource.Language, language));
        return (false, made.Title ?? TitleFor(language));
    }

    private static bool IsUnknown(string? language) =>
        VocabularyDuplicatePolicy.IsUnknownLanguage(language) || SameLanguage(language, "Other");
}
