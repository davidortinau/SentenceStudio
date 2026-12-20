using System.Text.RegularExpressions;
namespace SentenceStudio.Data;

public static class ExampleSentenceRules
{
    internal static bool ContainsTerm(string sentence, string? term)
    {
        return !string.IsNullOrWhiteSpace(term) &&
            sentence.Contains(term.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    internal static bool SentenceContainsWordTerm(VocabularyWord word, string sentence)
    {
        // A conjugated Korean verb or adjective is found from its dictionary form (먹다 in
        // 먹었어요, 가다 in 갔어요, 모르다 in 몰라요; KoreanPredicateMatcher). A word with no lemma
        // (an imported word) is its own lemma, as a transcript word is.
        return ContainsTerm(sentence, word.TargetLanguageTerm) ||
            ContainsTerm(sentence, word.Lemma) ||
            KoreanPredicateMatcher.Contains(sentence,
                string.IsNullOrWhiteSpace(word.Lemma) ? word.TargetLanguageTerm : word.Lemma);
    }

    internal static bool IsWrappingQuotePair(char first, char last)
    {
        return (first == '"' && last == '"') ||
            (first == '\'' && last == '\'') ||
            (first == '“' && last == '”') ||
            (first == '‘' && last == '’') ||
            (first == '「' && last == '」') ||
            (first == '『' && last == '』');
    }

    internal static string StripWrappingQuotes(string value)
    {
        while (value.Length >= 2 && IsWrappingQuotePair(value[0], value[^1]))
        {
            value = value[1..^1].Trim();
        }

        return value;
    }

    /// <summary>
    /// How the app decides two sentences are the same: spacing, wrapping quotes and case ignored.
    /// Public so the coach's example-sentence handlers use the same rule.
    /// </summary>
    public static string NormalizeForDedup(string sentence)
    {
        if (string.IsNullOrWhiteSpace(sentence))
            return string.Empty;

        var normalized = Regex.Replace(sentence.Trim(), @"\s+", " ");
        normalized = StripWrappingQuotes(normalized);

        return normalized.ToUpperInvariant();
    }

    public static ExampleSentence NewReadingSentence(string owner, string wordId, string? learningResourceId,
        string trimmedTargetSentence, string? nativeSentence, ExampleSentenceStatus status, SpeechRegister register)
    {
        var now = DateTime.UtcNow;
        return new ExampleSentence
        {
            UserProfileId = owner,
            VocabularyWordId = wordId,
            LearningResourceId = learningResourceId,
            TargetSentence = trimmedTargetSentence,
            NativeSentence = ClampNativeSentence(nativeSentence),
            IsCore = false,
            Source = ExampleSentenceSource.FromReading,
            Status = status,
            Register = register,
            CreatedAt = now,
            UpdatedAt = now
        };
    }

    /// <summary>The word already has the sentence, or the resource already gave it its cap of reading sentences.</summary>
    public static bool HasOrIsCapped(IEnumerable<ExampleSentence> sentencesForWord,
        string normalizedTargetSentence, string? learningResourceId, int capPerWordPerResource)
    {
        var fromReadingForResource = 0;
        foreach (var existing in sentencesForWord)
        {
            if (NormalizeForDedup(existing.TargetSentence) == normalizedTargetSentence)
                return true;
            if (learningResourceId != null && existing.Source == ExampleSentenceSource.FromReading
                && existing.LearningResourceId == learningResourceId)
                fromReadingForResource++;
        }
        return learningResourceId != null && fromReadingForResource >= capPerWordPerResource;
    }

    /// <summary>
    /// The trimmed and normalized form of a harvested sentence, or null when it is blank, too long,
    /// or (when required) does not contain the word.
    /// </summary>
    public static (string Trimmed, string Normalized)? ReadingSentence(
        VocabularyWord? word, string? targetSentence, bool requireTermInSentence)
    {
        if (word == null || string.IsNullOrWhiteSpace(word.Id) || string.IsNullOrWhiteSpace(targetSentence))
            return null;

        var trimmedTargetSentence = targetSentence.Trim();
        if (requireTermInSentence && !SentenceContainsWordTerm(word, trimmedTargetSentence))
            return null;

        // ExampleSentence.TargetSentence is [StringLength(500)] — enforced as varchar(500) on the
        // Postgres (WebApp/API) provider. An overlong segment (e.g. a long newline-delimited
        // transcript line with no sentence-final punctuation) would throw on insert, aborting a
        // whole harvest run. Such a run-on is a poor example anyway, so skip it rather than truncate.
        if (trimmedTargetSentence.Length > MaxSentenceLength)
            return null;

        var normalizedTargetSentence = NormalizeForDedup(trimmedTargetSentence);
        return string.IsNullOrWhiteSpace(normalizedTargetSentence)
            ? null
            : (trimmedTargetSentence, normalizedTargetSentence);
    }

    internal const int MaxSentenceLength = 500;

    public static string? ClampNativeSentence(string? nativeSentence)
    {
        if (string.IsNullOrWhiteSpace(nativeSentence))
            return null;

        var trimmed = nativeSentence.Trim();
        // Drop an over-long translation rather than throw on the varchar(500) column; the target
        // sentence is still worth keeping even without its native gloss.
        return trimmed.Length > MaxSentenceLength ? null : trimmed;
    }
}
