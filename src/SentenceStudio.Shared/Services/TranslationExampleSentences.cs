using SentenceStudio.Data.Stores;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Services;

/// <summary>
/// Saving a graded Translate sentence as an example sentence of the learner's own words it uses
/// (every client: the native presenter and the web page). The store resolves the owner and
/// refuses another learner's word; the caller passes only the learner's owned words.
/// </summary>
public static class TranslationExampleSentences
{
    /// <summary>The learner's answer is kept only when it was graded this accurate; else the suggestion.</summary>
    public const double KeepLearnersAnswerAtAccuracy = 90;

    /// <summary>
    /// The target-language sentence to save: the learner's own answer when it was graded accurate,
    /// otherwise the grader's suggestion, falling back to the sentence the exercise was built on.
    /// Empty when nothing usable exists.
    /// </summary>
    public static (string Sentence, ExampleSentenceSource Source) Choose(
        string? learnersAnswer, double accuracy, string? suggested, string? exerciseSentence)
    {
        var answer = learnersAnswer?.Trim() ?? string.Empty;
        if (accuracy >= KeepLearnersAnswerAtAccuracy && answer.Length > 0)
            return (answer, ExampleSentenceSource.UserAuthored);
        var suggestion = !string.IsNullOrWhiteSpace(suggested) ? suggested.Trim() : exerciseSentence?.Trim() ?? string.Empty;
        return (suggestion, ExampleSentenceSource.AiGenerated);
    }

    /// <summary>
    /// Adds the sentence, with its native translation, to each word that does not already hold it
    /// (same target text, ignoring case and surrounding space). Returns how many words gained it.
    /// A failure on one word stops the save and is thrown: nothing is reported as saved.
    /// </summary>
    public static async Task<int> SaveAsync(IExampleSentenceStore store, IEnumerable<VocabularyWord> words,
        string targetSentence, string? nativeSentence, ExampleSentenceSource source)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(words);
        var target = targetSentence?.Trim() ?? string.Empty;
        if (target.Length == 0)
            return 0;
        var native = string.IsNullOrWhiteSpace(nativeSentence) ? null : nativeSentence.Trim();
        var added = 0;
        foreach (var word in words.DistinctBy(word => word.Id, StringComparer.Ordinal))
        {
            var existing = await store.GetByVocabularyWordIdAsync(word.Id).ConfigureAwait(false);
            if (existing.Any(sentence => string.Equals(sentence.TargetSentence?.Trim(), target,
                    StringComparison.OrdinalIgnoreCase)))
                continue;
            await store.CreateAsync(new ExampleSentence
            {
                VocabularyWordId = word.Id,
                TargetSentence = target,
                NativeSentence = native,
                Source = source,
                Status = ExampleSentenceStatus.Curated,
            }).ConfigureAwait(false);
            added++;
        }
        return added;
    }
}
