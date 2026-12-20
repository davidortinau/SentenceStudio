namespace SentenceStudio.Services;

public static class VocabularyClassificationRules
{
    /// <summary>
    /// Pure static classification heuristic. Exposed for unit testing without DB dependency.
    /// Classification priority:
    /// 1. Tags check: if Tags contains "sentence" → Sentence; "idiom" → Idiom; "phrase" → Phrase.
    /// 2. Terminal punctuation: if term ends with . ? ! 。 ？ ！ → Sentence.
    /// 3. Whitespace OR length threshold: if term contains whitespace OR length > 12 → Phrase.
    /// 4. Default: Word.
    /// 5. Conservative guard: if term is single non-ASCII char (length 1, CJK range), leave Unknown.
    /// </summary>
    public static LexicalUnitType ClassifyHeuristic(string term, string? tags)
    {
        if (string.IsNullOrWhiteSpace(term))
            return LexicalUnitType.Unknown;

        var trimmed = term.Trim();

        // Guard: single non-ASCII character (CJK ambiguous single chars) → Unknown
        if (trimmed.Length == 1 && trimmed[0] > 127)
            return LexicalUnitType.Unknown;

        // 1. Tags check (case-insensitive)
        if (!string.IsNullOrWhiteSpace(tags))
        {
            var tagsLower = tags.ToLowerInvariant();
            if (tagsLower.Contains("sentence"))
                return LexicalUnitType.Sentence;
            if (tagsLower.Contains("idiom"))
                return LexicalUnitType.Idiom;
            if (tagsLower.Contains("phrase"))
                return LexicalUnitType.Phrase;
        }

        // 2. Terminal punctuation → Sentence
        var lastChar = trimmed[trimmed.Length - 1];
        if (lastChar is '.' or '?' or '!' or '。' or '？' or '！')
            return LexicalUnitType.Sentence;

        // 3. Whitespace OR length threshold → Phrase
        // CJK ideographic space U+3000 is also considered whitespace
        if (trimmed.Any(c => char.IsWhiteSpace(c) || c == '\u3000') || trimmed.Length > PhraseLengthThreshold)
            return LexicalUnitType.Phrase;

        // 4. Default: Word
        return LexicalUnitType.Word;
    }

    /// <summary>
    /// Length threshold above which a term is considered a phrase (even without whitespace).
    /// Korean compounds like "공부하다" (4 chars) stay as Word; longer chunks become Phrase.
    /// </summary>
    internal const int PhraseLengthThreshold = 12;
}
