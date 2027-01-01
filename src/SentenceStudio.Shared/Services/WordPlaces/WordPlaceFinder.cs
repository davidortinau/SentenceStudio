using System.Text;
using SentenceStudio.Shared.Models;
using SentenceStudio.Shared.Reading;

namespace SentenceStudio.Services.WordPlaces;

/// <summary>One of a learner's words, as the finder needs it. <paramref name="Meaning"/> tells words of one spelling apart.</summary>
public sealed record WordToFind(
    string Id, string? Term, string? Lemma, VocabularyPartOfSpeech? PartOfSpeech, string? Meaning)
{
    public static WordToFind Of(VocabularyWord word) =>
        new(word.Id, word.TargetLanguageTerm, word.Lemma, word.PartOfSpeech, word.NativeLanguageTerm);
}

/// <summary>
/// Where a word stands first in a text: the sentence as <see cref="ReadingLayout"/> shows it, its
/// number there and its start in the transcript, and the form's place in <paramref name="Sentence"/>.
/// </summary>
public readonly record struct WordPlace(
    string WordId, string Sentence, int SentenceIndex, int TranscriptStart, int Start, int Length);

/// <summary>
/// Finds which of a learner's words are in a text (docs/word-places.md). Pure: no AI, no storage. Words
/// it cannot be sure of are left out, since a wrong place is worse than a missing one.
/// </summary>
/// <remarks>
/// A finder holds the words' forms and reads any number of texts. The words are all of one language,
/// which the caller decides (<c>TargetLanguageScope</c>).
/// </remarks>
public abstract class WordPlaceFinder
{
    /// <summary>A term longer than this is a sentence or a note, and is not looked for.</summary>
    protected const int LongestTerm = 60;

    public static WordPlaceFinder For(IEnumerable<WordToFind> words, string? language) =>
        string.Equals(language?.Trim(), "Korean", StringComparison.OrdinalIgnoreCase)
            ? new KoreanWordPlaceFinder(words) : new WholeWordPlaceFinder(words, language);

    /// <summary>The first place of each word that is in the text, in the order of the text.</summary>
    public IReadOnlyList<WordPlace> Find(string? transcript)
    {
        var places = new List<WordPlace>();
        if (IsEmpty)
            return places;
        var layout = ReadingLayout.Parse(transcript);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var tokens = new List<Token>();
        var found = new List<(string WordId, int Start, int Length)>();
        for (var index = 0; index < layout.Sentences.Length; index++)
        {
            var sentence = layout.Sentences[index];
            // Korean typed on a Mac can arrive as separate letters, which no stored word is.
            var text = sentence.Text.IsNormalized(NormalizationForm.FormC)
                ? sentence.Text : sentence.Text.Normalize(NormalizationForm.FormC);
            tokens.Clear();
            Tokenize(text, tokens);
            found.Clear();
            Match(text, tokens, found);
            foreach (var (wordId, start, length) in found.OrderBy(place => place.Start))
                if (seen.Add(wordId))
                    places.Add(new(wordId, text, index, sentence.Start, start, length));
        }
        return places;
    }

    protected abstract bool IsEmpty { get; }

    /// <summary>A run of letters and digits, and whether only white space or a hyphen parts it from the one before.</summary>
    protected readonly record struct Token(int Start, int Length, bool FollowsPrevious)
    {
        public int End => Start + Length;

        public ReadOnlySpan<char> In(string text) => text.AsSpan(Start, Length);
    }

    protected abstract void Match(string text, List<Token> tokens, List<(string WordId, int Start, int Length)> found);

    protected virtual bool IsInWord(string text, int index) =>
        char.IsLetterOrDigit(text[index]) || char.GetUnicodeCategory(text[index])
            is System.Globalization.UnicodeCategory.NonSpacingMark or System.Globalization.UnicodeCategory.SpacingCombiningMark;

    protected void Tokenize(string text, List<Token> tokens)
    {
        var start = -1;
        var together = false;
        for (var index = 0; index <= text.Length; index++)
        {
            if (index < text.Length && IsInWord(text, index))
            {
                if (start < 0)
                    start = index;
                continue;
            }
            if (start >= 0)
            {
                tokens.Add(new(start, index - start, together));
                start = -1;
                together = true;
            }
            if (index < text.Length && !char.IsWhiteSpace(text[index]) && text[index] is not ('-' or '‐' or '–'))
                together = false;
        }
    }

    /// <summary>
    /// A term as it is looked for: without the note in brackets after it. Null for one that is not a word
    /// or phrase to find: a pattern (-고 싶다, ~에서), two terms in one (보다/봐요), an over-long one.
    /// </summary>
    protected static string? Searchable(string? term)
    {
        var text = term?.Trim().Normalize(NormalizationForm.FormC) ?? string.Empty;
        var note = text.IndexOfAny(['(', '[', '（']);
        if (note > 0)
            text = text[..note];
        text = text.Trim().TrimEnd('.', '!', '?', '…', ',', '。').TrimEnd();
        return text.Length is 0 or > LongestTerm || text[0] is '-' or '~' or '–' or '(' or '[' or '…'
            || text.AsSpan().IndexOfAny("/,;~=+…") >= 0 || !char.IsLetterOrDigit(text[^1]) ? null : text;
    }

    /// <summary>
    /// Of several words that one form could be: all of them when they are copies of one word, none when
    /// they are different words.
    /// </summary>
    protected static bool AreOneWord(WordToFind one, WordToFind other) =>
        string.Equals(Searchable(one.Term), Searchable(other.Term), StringComparison.OrdinalIgnoreCase)
        && ShareAMeaning(one.Meaning, other.Meaning);

    private static bool ShareAMeaning(string? one, string? other)
    {
        if (string.Equals(one?.Trim() ?? string.Empty, other?.Trim() ?? string.Empty, StringComparison.OrdinalIgnoreCase))
            return true;
        var words = Glosses(one);
        words.IntersectWith(Glosses(other));
        return words.Count > 0;
    }

    private static HashSet<string> Glosses(string? meaning)
    {
        var words = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var token in ReadingText.Tokenize(meaning ?? string.Empty))
            if (ReadingText.IsWord(token) && !EmptyGlosses.Contains(token))
                words.Add(token);
        return words;
    }

    private static readonly HashSet<string> EmptyGlosses = new(
        ["to", "be", "a", "an", "the", "of", "in", "on", "at", "for", "with", "and", "or", "not", "is", "it", "up", "out", "off",
            "one", "one's", "someone", "something", "do", "get", "go", "have", "make", "take", "put"], StringComparer.OrdinalIgnoreCase);
}
