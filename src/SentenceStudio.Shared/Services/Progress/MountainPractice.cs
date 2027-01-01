namespace SentenceStudio.Services.Progress;

/// <summary>
/// The word quizzes the mountain starts. Both are the ordinary quiz on words named by their IDs, outside
/// the plan (docs/moeum.md, "Milestone 4: shared").
/// </summary>
public static class MountainPractice
{
    public const int BroughtBack = 10;

    /// <summary>"Practice it": not for a known word, which practice could only unmark, nor for one a quiz cannot ask.</summary>
    public static bool CanPractice(MountainWord word) => !word.IsKnown && word.Term.Length > 0 && word.Meaning.Length > 0;

    /// <summary>
    /// "Bring 10 old ones back up": the words practiced longest ago that are not known. Words never
    /// practiced are not old ones. Empty hides the button.
    /// </summary>
    public static IReadOnlyList<string> OldOnes(IEnumerable<MountainWord> words, int count = BroughtBack) =>
        words.Where(word => word.IsPracticed && CanPractice(word))
            .OrderBy(word => word.LastPracticedAt ?? DateTime.MinValue).ThenBy(word => word.Id, StringComparer.Ordinal)
            .Take(count).Select(word => word.Id).ToList();
}
