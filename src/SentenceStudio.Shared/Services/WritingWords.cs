using SentenceStudio.Data.Stores;
using SentenceStudio.Services.Plans;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Shared.Services;

/// <summary>
/// The words Writing offers, in order: the ones the learner has practiced, today's first, and then the new
/// ones. So it goes on from Daily Review and the quiz, and a word is seldom written before it was ever asked.
/// </summary>
/// <param name="Words">In the order they are offered.</param>
/// <param name="Practiced">Those the learner answered for, ever.</param>
/// <param name="Today">Those of them answered today.</param>
public sealed record WritingWords(IReadOnlyList<VocabularyWord> Words, IReadOnlySet<string> Practiced, IReadOnlySet<string> Today)
{
    public static WritingWords None { get; } = new([], new HashSet<string>(), new HashSet<string>());

    /// <summary>After so many practiced words the new ones have their turn.</summary>
    public const int MostPracticed = 20;

    /// <summary>Words the learner or Sam picked, which stay as they were picked.</summary>
    public static WritingWords Picked(IReadOnlyList<VocabularyWord> words, IReadOnlyDictionary<string, VocabularyProgress> progress) =>
        new(words, words.Where(word => HasAnswers(progress, word.Id)).Select(word => word.Id).ToHashSet(StringComparer.Ordinal), new HashSet<string>());

    /// <param name="offered">The plan's words in its order, or the resource's.</param>
    /// <param name="practicedFrom">Where practiced words are taken from: all of the learner's for the plan, the resource's for a resource.</param>
    /// <param name="reviewed">The words answered in today's Daily Review, in that order. It keeps answers of its own.</param>
    /// <param name="startUtc">When the learner's day began.</param>
    public static WritingWords Choose(IEnumerable<VocabularyWord> offered, IEnumerable<VocabularyWord> practicedFrom,
        IReadOnlyDictionary<string, VocabularyProgress> progress, IReadOnlyList<string> reviewed, DateTime startUtc, LearningMode mode)
    {
        var turn = reviewed.Distinct(StringComparer.Ordinal).Select((id, at) => (id, at)).ToDictionary(word => word.id, word => word.at, StringComparer.Ordinal);
        bool IsToday(string id) => turn.ContainsKey(id) || HasAnswers(progress, id) && progress[id].LastPracticedAt >= startUtc;
        var practiced = practicedFrom
            .Where(word => FocusVocabularySelection.IsUsableVocabularyWord(word) && WritingActivityVocabularyFilter.IsWordEntry(word)
                && (HasAnswers(progress, word.Id) || turn.ContainsKey(word.Id)) && !VocabularyKnownRule.IsKnown(progress.GetValueOrDefault(word.Id), mode))
            .DistinctBy(word => word.Id)
            .OrderBy(word => turn.GetValueOrDefault(word.Id, int.MaxValue))
            .ThenByDescending(word => progress.GetValueOrDefault(word.Id)?.LastPracticedAt ?? default).ThenBy(word => word.Id, StringComparer.Ordinal)
            .Take(MostPracticed).ToList();
        var words = practiced.Concat(WritingActivityVocabularyFilter.FilterToWordsOnly(offered)).DistinctBy(word => word.Id).ToList();
        return new(words,
            words.Where(word => HasAnswers(progress, word.Id) || turn.ContainsKey(word.Id)).Select(word => word.Id).ToHashSet(StringComparer.Ordinal),
            words.Where(word => IsToday(word.Id)).Select(word => word.Id).ToHashSet(StringComparer.Ordinal));
    }

    /// <summary>The words answered in today's Daily Review, in the order they came up.</summary>
    public static async Task<IReadOnlyList<string>> ReviewedTodayAsync(IDailyReviewStore store, string owner, IPlanDateContext date, CancellationToken cancellationToken = default) =>
        [.. ((await store.ReadDayAsync(owner, date, cancellationToken).ConfigureAwait(false))?.Session?.Given ?? []).Select(given => given.WordId).Distinct(StringComparer.Ordinal)];

    /// <summary>Where the words on screen are from.</summary>
    /// <param name="resource">The title of the resource they are from; null for the plan's and for picked ones.</param>
    public WritingWordsFrom From(IReadOnlyCollection<VocabularyWord> shown, string? resource, bool plan) =>
        new(resource, shown.Count, shown.Count(word => !Practiced.Contains(word.Id)), plan, shown.Count > 0 && shown.All(word => Today.Contains(word.Id)));

    private static bool HasAnswers(IReadOnlyDictionary<string, VocabularyProgress> progress, string id) =>
        progress.TryGetValue(id, out var of) && of is { TotalAttempts: > 0 };
}
