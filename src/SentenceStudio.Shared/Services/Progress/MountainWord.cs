using SentenceStudio.Shared.Models;

namespace SentenceStudio.Services.Progress;

/// <summary>One of the words the learner has met, as the mountain shows it.</summary>
/// <param name="Source">Where it came from (<see cref="WordSources"/>); null is not sorted.</param>
/// <param name="IsKnown">By <see cref="VocabularyKnownRule"/> in the learner's own mode.</param>
/// <param name="AddedAt">When it was added, in UTC; null when nobody recorded a usable date.</param>
/// <param name="LastPracticedAt">When it was last practiced, in UTC; null without an attempt, or without a usable date.</param>
/// <param name="Attempts">How often it was practiced. None means never, whatever its dates say: a lookup sets one too.</param>
public sealed record MountainWord(
    string Id, string Term, string Meaning, string? Source, bool IsKnown, DateTime? AddedAt, DateTime? LastPracticedAt, int Attempts)
{
    public bool IsPracticed => Attempts > 0;

    /// <summary>It was answered on the learner's day. Said of today's words only (<see cref="TodaysMountain"/>).</summary>
    public bool IsPracticedToday { get; init; }
}

/// <summary>
/// The learner's met words put together from the rows a store read: the same on a device and on the
/// server, so their mountains are the same.
/// </summary>
public static class MountainWords
{
    public readonly record struct Word(string Id, string? Term, string? Meaning, DateTime AddedAt);

    public readonly record struct Practice(string WordId, VerificationStatus Mark, float MasteryScore, int ProductionInStreak,
        int Attempts, DateTime? LastPracticedAt)
    {
        // Read for Over time only.
        public DateTime? FirstSeenAt { get; init; }
        public DateTime? MasteredAt { get; init; }
        public DateTime? DeclaredAt { get; init; }
    }

    public static IReadOnlyList<MountainWord> From(IEnumerable<Word> words, IEnumerable<Practice> practice,
        IEnumerable<WordSources.Resource> resources, IEnumerable<(string WordId, string ResourceId)> links, LearningMode mode)
    {
        var resourceById = resources.ToDictionary(resource => resource.Id, StringComparer.Ordinal);
        var resourcesOf = new Dictionary<string, List<WordSources.Resource>>(StringComparer.Ordinal);
        foreach (var (wordId, resourceId) in links)
        {
            if (!resourceById.TryGetValue(resourceId, out var resource))
                continue;
            if (!resourcesOf.TryGetValue(wordId, out var own))
                resourcesOf[wordId] = own = [];
            own.Add(resource);
        }
        var practiceOf = new Dictionary<string, Practice>(StringComparer.Ordinal);
        foreach (var row in practice)
            practiceOf[row.WordId] = row;
        return words.Select(word =>
        {
            var done = practiceOf.GetValueOrDefault(word.Id);
            return new MountainWord(word.Id, word.Term?.Trim() ?? string.Empty, word.Meaning?.Trim() ?? string.Empty,
                resourcesOf.TryGetValue(word.Id, out var own) ? WordSources.OfWord(own) : null,
                done.WordId is not null
                    && VocabularyKnownRule.IsKnown(mode, done.Mark, done.MasteryScore, done.ProductionInStreak, done.Attempts),
                Usable(word.AddedAt), done.Attempts > 0 ? Usable(done.LastPracticedAt) : null, done.Attempts);
        }).ToList();
    }

    // PostgreSQL's -infinity and infinity read as the smallest and the largest date; a date never given is the
    // smallest. Its columns with a time zone are read as this machine's local time, the others and a device's as UTC.
    internal static DateTime? Usable(DateTime? date) => date is not { Year: > 1 and < 9999 } usable ? null
        : usable.Kind == DateTimeKind.Local ? usable.ToUniversalTime() : usable;
}
