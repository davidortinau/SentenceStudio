using System.Text;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Shared.Reading;

/// <summary>
/// The Reading rules every client shares: how a sentence splits into tappable words, which of
/// them are the resource's own words, the language the passage is spoken in, and how line
/// translations are asked for and matched to their sentences.
/// </summary>
public static class ReadingText
{
    /// <summary>Word runs (letters, digits, apostrophes) and the text between them.</summary>
    public static List<string> Tokenize(string sentence)
    {
        var tokens = new List<string>();
        var current = new StringBuilder();
        var inWord = false;
        foreach (var c in sentence)
        {
            var isWordChar = char.IsLetterOrDigit(c) || c == '\'' || c == '’';
            if (isWordChar != inWord && current.Length > 0)
            {
                tokens.Add(current.ToString());
                current.Clear();
            }
            inWord = isWordChar;
            current.Append(c);
        }
        if (current.Length > 0)
            tokens.Add(current.ToString());
        return tokens;
    }

    /// <summary>A token that can be tapped: it has a letter or a digit.</summary>
    public static bool IsWord(string token) =>
        !string.IsNullOrWhiteSpace(token) && token.Any(char.IsLetterOrDigit);

    /// <summary>
    /// The resource's words by the term a passage word is matched with. A term can be stored with
    /// white space around it (a line break after it, a space before it), so it is matched without
    /// it; a word stored clean keeps its place over one stored with white space (issue 482).
    /// </summary>
    public static Dictionary<string, VocabularyWord> VocabularyByTerm(IEnumerable<VocabularyWord> vocabulary)
    {
        var byTerm = new Dictionary<string, VocabularyWord>(StringComparer.OrdinalIgnoreCase);
        foreach (var word in vocabulary)
        {
            var term = word.TargetLanguageTerm?.Trim() ?? string.Empty;
            if (term.Length == 0)
                continue;
            if (term.Length == word.TargetLanguageTerm!.Length)
                byTerm[term] = word;
            else
                byTerm.TryAdd(term, word);
        }
        return byTerm;
    }

    /// <summary>
    /// The resource word a tapped word is: the one whose stored term is the word, or only when
    /// there is none, the one whose term equals it without the white space it is stored with.
    /// </summary>
    public static VocabularyWord? FindOwned(IEnumerable<VocabularyWord> vocabulary, string cleanWord)
    {
        var words = vocabulary as IReadOnlyCollection<VocabularyWord> ?? vocabulary.ToList();
        return words.FirstOrDefault(word =>
                string.Equals(word.TargetLanguageTerm, cleanWord, StringComparison.OrdinalIgnoreCase))
            ?? words.FirstOrDefault(word =>
                string.Equals(word.TargetLanguageTerm?.Trim(), cleanWord, StringComparison.OrdinalIgnoreCase));
    }

    private static readonly char[] TrailingPunctuation = ['.', ',', '!', '?', ':', ';', '"', '\''];

    /// <summary>A tapped word as it is looked up: no surrounding space or closing punctuation.</summary>
    public static string CleanWord(string token) => token.Trim().TrimEnd(TrailingPunctuation);

    /// <summary>BCP 47 tag for a resource's language name; null keeps the system language.</summary>
    public static string? SpeechLanguageTag(string? language) => language?.Trim() switch
    {
        "English" => "en-US",
        "Korean" => "ko-KR",
        "French" => "fr-FR",
        "German" => "de-DE",
        "Spanish" => "es-ES",
        "Japanese" => "ja-JP",
        "Chinese" => "zh-CN",
        _ => null
    };

    /// <summary>
    /// The language the passage is spoken in. Hangul is written only in Korean, so a Hangul
    /// passage is Korean even when its resource language is mislabeled (the Reading audio voice is
    /// Korean as well); otherwise the resource language decides.
    /// </summary>
    public static string? PassageLanguageTag(string? resourceLanguage, string? passage)
    {
        if (!string.IsNullOrEmpty(passage) && passage.Any(character => character is >= '가' and <= '힣'))
            return "ko-KR";
        return SpeechLanguageTag(resourceLanguage);
    }

    /// <summary>The voice language for a word of the passage: Korean for Hangul, as the passage audio.</summary>
    public static string SpokenLanguage(string? resourceLanguage, string? passage) =>
        PassageLanguageTag(resourceLanguage, passage) == "ko-KR" ? "Korean"
        : string.IsNullOrWhiteSpace(resourceLanguage) ? "Korean" : resourceLanguage.Trim();

    /// <summary>The short label of the translations control ("EN"), from the learner's own language.</summary>
    public static string LanguageCode(string? language) => language?.Trim() switch
    {
        "Korean" => "KO",
        "French" => "FR",
        "German" => "DE",
        "Spanish" => "ES",
        "Japanese" => "JA",
        "Chinese" => "ZH",
        _ => "EN",
    };

    public static string FormatTime(double seconds)
    {
        if (seconds < 0 || double.IsNaN(seconds) || double.IsInfinity(seconds))
            seconds = 0;
        var time = TimeSpan.FromSeconds(seconds);
        return time.TotalHours >= 1 ? time.ToString(@"h\:mm\:ss") : time.ToString(@"m\:ss");
    }

    /// <summary>How many sentences one translation request carries.</summary>
    public const int TranslationBatch = 30;

    /// <summary>
    /// The reply's translations by sentence: by the sentence's own text, or by position when the
    /// reply has one answer per sentence but did not return the text exactly.
    /// </summary>
    public static Dictionary<int, string> MatchTranslations(
        IReadOnlyList<int> indexes, IReadOnlyList<string> sentences, BulkTranslationResponse? reply)
    {
        var result = new Dictionary<int, string>();
        var pairs = reply?.Translations;
        if (pairs is null || pairs.Count == 0)
            return result;
        var byText = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in pairs)
            if (Usable(pair.NativeLanguageTerm) && !string.IsNullOrWhiteSpace(pair.TargetLanguageTerm))
                byText.TryAdd(pair.TargetLanguageTerm.Trim(), pair.NativeLanguageTerm.Trim());
        for (var position = 0; position < indexes.Count; position++)
        {
            if (byText.TryGetValue(sentences[position], out var text))
                result[indexes[position]] = text;
            else if (pairs.Count == indexes.Count && Usable(pairs[position].NativeLanguageTerm))
                result[indexes[position]] = pairs[position].NativeLanguageTerm.Trim();
        }
        return result;

        static bool Usable(string? translation) =>
            !string.IsNullOrWhiteSpace(translation)
            && !translation.Contains("[unknown]", StringComparison.OrdinalIgnoreCase);
    }

    public static string TranslationPrompt(
        IReadOnlyList<string> sentences, string? sourceLanguage, string nativeLanguage)
    {
        var from = string.IsNullOrWhiteSpace(sourceLanguage) ? "target-language" : sourceLanguage.Trim();
        var prompt = new StringBuilder();
        prompt.Append("Translate each of these ").Append(from).Append(" sentences into ")
            .Append(nativeLanguage).AppendLine(" for a language learner who is reading the text.");
        prompt.AppendLine("They are consecutive sentences of one text: translate each in that context, "
            + "naturally and faithfully, one translation per sentence.");
        prompt.AppendLine("Give every sentence back exactly as it is written here, with its translation, in the same order.");
        prompt.AppendLine();
        prompt.AppendLine("Sentences:");
        foreach (var sentence in sentences)
            prompt.Append("- ").AppendLine(sentence);
        return prompt.ToString();
    }

    /// <summary>
    /// The blocks to translate, split into requests of whole blocks up to
    /// <see cref="TranslationBatch"/> sentences, so a long text arrives part by part.
    /// </summary>
    public static IEnumerable<(List<int> Blocks, List<int> Sentences)> TranslationBatches(
        ReadingLayout layout, IReadOnlyList<int> blocks)
    {
        var next = 0;
        while (next < blocks.Count)
        {
            var batch = new List<int>();
            var indexes = new List<int>();
            while (next < blocks.Count && (batch.Count == 0 || indexes.Count < TranslationBatch))
            {
                var entry = layout.Blocks[blocks[next]];
                batch.Add(blocks[next++]);
                for (var index = entry.FirstSentence; index < entry.FirstSentence + entry.SentenceCount; index++)
                    indexes.Add(index);
            }
            yield return (batch, indexes);
        }
    }
}
