using SentenceStudio.Shared.Models;

namespace SentenceStudio.Shared.Services;

/// <summary>
/// Vocabulary filter scoped to the Writing activity. Writing practice is about producing
/// original sentences — phrases and full sentences from the user's vocabulary aren't
/// appropriate building blocks (they would short-circuit the productive task).
///
/// Per Captain directive (June 2026 — "the Write activity should not load full sentences or
/// even phrases. Filter to Word for now"), restrict to <see cref="LexicalUnitType.Word"/>.
/// Unclassified entries (<see cref="LexicalUnitType.Unknown"/>) are also excluded by design:
/// "for now" means strict — if the strict filter empties out a resource, the caller is
/// expected to log a diagnostic warning so the data quality issue surfaces.
/// </summary>
public static class WritingActivityVocabularyFilter
{
    /// <summary>
    /// Returns only entries whose <see cref="VocabularyWord.LexicalUnitType"/> equals
    /// <see cref="LexicalUnitType.Word"/>. Order is preserved.
    /// </summary>
    public static List<VocabularyWord> FilterToWordsOnly(IEnumerable<VocabularyWord> source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return source.Where(IsWordEntry).ToList();
    }

    /// <summary>
    /// Predicate form of <see cref="FilterToWordsOnly"/> for use in LINQ pipelines.
    /// </summary>
    public static bool IsWordEntry(VocabularyWord word) =>
        word is not null && word.LexicalUnitType == LexicalUnitType.Word;

    /// <summary>How many vocabulary blocks Writing offers at a time.</summary>
    public const int BlockCount = 4;

    /// <summary>
    /// True when <paramref name="pool"/> holds more words than fit on screen, so a shuffle can
    /// bring a word that is not showing. With no more than that, the caller says so.
    /// </summary>
    public static bool CanOfferNewBlocks(IReadOnlyCollection<VocabularyWord> pool) =>
        pool is not null && pool.Count > BlockCount;

    /// <summary>
    /// The blocks a shuffle shows next (issue 433: a shuffle that returned the blocks already
    /// showing looked like a button that does nothing). Whenever the pool holds more than
    /// <see cref="BlockCount"/> words the result differs from <paramref name="shown"/>.
    /// The plan's focus words (<paramref name="inPlanOrder"/>) are walked in the plan's order,
    /// starting after the last block showing and wrapping, so every focus word comes up before
    /// any repeats. Other pools draw at random from the words not showing first.
    /// </summary>
    public static List<VocabularyWord> NextBlocks(
        IReadOnlyList<VocabularyWord> pool, IReadOnlyList<VocabularyWord> shown, bool inPlanOrder)
    {
        ArgumentNullException.ThrowIfNull(pool);
        ArgumentNullException.ThrowIfNull(shown);
        if (inPlanOrder)
        {
            var take = Math.Min(BlockCount, pool.Count);
            if (take == 0)
                return [];
            var last = shown.Count == 0 ? -1 : IndexOf(pool, shown[^1].Id);
            return Enumerable.Range(last + 1, take).Select(i => pool[i % pool.Count]).ToList();
        }

        var showing = shown.Select(word => word.Id).ToHashSet();
        return pool
            .OrderBy(word => showing.Contains(word.Id) ? 1 : 0)
            .ThenBy(_ => Random.Shared.Next())
            .Take(BlockCount)
            .OrderBy(_ => Random.Shared.Next())
            .ToList();
    }

    private static int IndexOf(IReadOnlyList<VocabularyWord> pool, string id)
    {
        for (var i = 0; i < pool.Count; i++)
            if (pool[i].Id == id)
                return i;
        return -1;
    }
}
