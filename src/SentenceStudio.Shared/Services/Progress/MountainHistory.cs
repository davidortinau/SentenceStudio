using SentenceStudio.Shared.Models;

namespace SentenceStudio.Services.Progress;

/// <summary>A change of a word's stage, as it was recorded (UTC).</summary>
public readonly record struct MountainChange(VocabularyStage From, VocabularyStage To, DateTime At);

/// <summary>A word with what is recorded of its past. Dates are UTC; one nobody recorded is null.</summary>
/// <param name="MetAt">The earlier of when it was added and when it was first seen in practice.</param>
/// <param name="DeclaredAt">When the learner made the mark the word has (<paramref name="Mark"/>).</param>
/// <param name="Changes">Every recorded change of its stage, oldest first.</param>
public sealed record MountainPast(MountainWord Word, DateTime? MetAt, DateTime? MasteredAt, DateTime? DeclaredAt,
    VerificationStatus Mark, IReadOnlyList<MountainChange> Changes)
{
    /// <summary>
    /// Since when it is known, without its changes: mastered, else declared. Practice again and Start over
    /// date the mark too, and say nothing of when the word became known.
    /// </summary>
    public DateTime? KnownSince => MasteredAt ?? (VocabularyKnownRule.IsResetMark(Mark) ? null : DeclaredAt);
}

/// <summary>The learner's words with their past.</summary>
/// <param name="ChangesKeptSince">
/// When the learner's first stage change was recorded, of any word: from then on a word that went back is
/// known to have. Null when none was.
/// </param>
public sealed record MountainHistory(IReadOnlyList<MountainPast> Words, DateTime? ChangesKeptSince)
{
    public static MountainHistory None { get; } = new([], null);

    /// <summary>Puts together what a store read (<see cref="MountainWords.From"/> made the words).</summary>
    public static MountainHistory From(IReadOnlyList<MountainWord> words, IEnumerable<MountainWords.Practice> practice,
        IEnumerable<(string WordId, MountainChange Change)> changes, DateTime? changesKeptSince)
    {
        var practiceOf = new Dictionary<string, MountainWords.Practice>(StringComparer.Ordinal);
        foreach (var row in practice)
            practiceOf[row.WordId] = row;
        var changesOf = new Dictionary<string, List<MountainChange>>(StringComparer.Ordinal);
        foreach (var (word, change) in changes)
        {
            if (MountainWords.Usable(change.At) is not { } at)
                continue;
            if (!changesOf.TryGetValue(word, out var own))
                changesOf[word] = own = [];
            own.Add(change with { At = at });
        }
        return new(words.Select(word =>
        {
            var seen = practiceOf.GetValueOrDefault(word.Id);
            var first = MountainWords.Usable(seen.FirstSeenAt);
            return new MountainPast(word, word.AddedAt is { } added && !(first < added) ? added : first ?? word.AddedAt,
                MountainWords.Usable(seen.MasteredAt), MountainWords.Usable(seen.DeclaredAt), seen.Mark,
                changesOf.TryGetValue(word.Id, out var own) ? own.OrderBy(change => change.At).ToList() : []);
        }).ToList(), MountainWords.Usable(changesKeptSince));
    }
}
