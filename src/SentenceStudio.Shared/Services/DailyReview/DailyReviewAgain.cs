using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using SentenceStudio.Services.WordPlaces;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Services.DailyReview;

/// <summary>A text the learner met a word in, and the sentence it stands in there.</summary>
/// <param name="Source">The text's <see cref="WordSources"/> kind, for the color of its ring.</param>
/// <param name="Meaning">The sentence in the learner's own language, once they asked for it.</param>
public sealed record DailyReviewPlace(string ResourceId, string Title, string? Source, string Sentence, string? Meaning = null);

/// <summary>A word met in several texts and not yet used in a sentence of the learner's own ("You again").</summary>
/// <param name="Count">In how many texts it was found; <paramref name="Places"/> holds the newest of them.</param>
public sealed record DailyReviewAgain(string WordId, string Target, string Meaning, ImmutableArray<DailyReviewPlace> Places, int Count);

/// <summary>One text that is linked to a word. A store reads these, the newest text first.</summary>
public sealed record DailyReviewLink(string WordId, string ResourceId, string? Title, string? Source);

/// <summary>What the word for "You again" is chosen from (docs/daily-review-plan.md, "You again").</summary>
public sealed record DailyReviewAgainFacts
{
    public string Language { get; init; } = string.Empty;
    public DateOnly Day { get; init; }

    /// <summary>All of the learner's words in the language: a form is told apart only among all of them.</summary>
    public IReadOnlyList<VocabularyWord> Words { get; init; } = [];
    public IReadOnlyList<DailyReviewLink> Links { get; init; } = [];

    /// <summary>Words that are Known, are in Daily Review, were used in a sentence, or were put off lately.</summary>
    public IReadOnlySet<string> LeftOut { get; init; } = ImmutableHashSet<string>.Empty;
}

/// <summary>Chooses the day's word for "You again". The same on every device for one day and the same words.</summary>
public static class DailyReviewAgainRules
{
    public const int MostPlaces = 3;

    /// <summary>"Later", and a sentence that was not right, rest the word this many days.</summary>
    public const int RestDays = 4;

    /// <summary><c>DailyReviewAnswer.Step</c> for a word put off. Not a question, so no reader counts it as work on the word.</summary>
    public const string LaterStep = "Later";

    private const int WordsInBatch = 10;
    private const int Batches = 3;
    private const int TextsOfWord = 4;

    /// <summary>A longer "sentence" is a text without punctuation, and shows nothing.</summary>
    private const int LongestSentence = 120;

    /// <summary>Whether a saved answer keeps the word from coming up on <paramref name="day"/>.</summary>
    public static bool LeavesOut(string step, bool? right, string answeredOn, DateOnly day) => step switch
    {
        nameof(DailyReviewStepKind.Sentence) when right == true => true,
        nameof(DailyReviewStepKind.Sentence) or LaterStep =>
            DailyReviewRules.ParseDay(answeredOn) is { } on && day.DayNumber - on.DayNumber < RestDays,
        _ => false,
    };

    /// <param name="readTexts">The transcripts of the texts with these IDs.</param>
    public static async Task<DailyReviewAgain?> ChooseAsync(DailyReviewAgainFacts facts,
        Func<IReadOnlyList<string>, Task<IReadOnlyDictionary<string, string>>> readTexts)
    {
        var words = facts.Words.DistinctBy(word => word.Id).ToDictionary(word => word.Id, StringComparer.Ordinal);
        var linked = facts.Links.Where(link => !facts.LeftOut.Contains(link.WordId) && words.TryGetValue(link.WordId, out var word)
                && word.LexicalUnitType != LexicalUnitType.Sentence && !string.IsNullOrWhiteSpace(word.NativeLanguageTerm))
            .GroupBy(link => link.WordId, StringComparer.Ordinal)
            .Select(word => (Id: word.Key, Texts: word.DistinctBy(link => link.ResourceId).ToArray()))
            .Where(word => word.Texts.Length > 1)
            .OrderBy(word => Order(facts.Day, word.Id), StringComparer.Ordinal)
            .Take(WordsInBatch * Batches).ToList();
        if (linked.Count == 0)
            return null;
        var finder = WordPlaceFinder.For(facts.Words.Select(WordToFind.Of), facts.Language);
        var found = new Dictionary<string, IReadOnlyDictionary<string, WordPlace>>(StringComparer.Ordinal);
        foreach (var batch in linked.Chunk(WordsInBatch))
        {
            string[] unread = [.. batch.SelectMany(word => word.Texts.Take(TextsOfWord)).Select(link => link.ResourceId)
                .Distinct(StringComparer.Ordinal).Where(id => !found.ContainsKey(id))];
            foreach (var (id, text) in unread.Length == 0 ? ImmutableDictionary<string, string>.Empty : await readTexts(unread).ConfigureAwait(false))
                found[id] = finder.Find(text).ToDictionary(place => place.WordId, StringComparer.Ordinal);
            // The word met in the most places, of the first that have any.
            var best = batch.Select(word => Places(words[word.Id], word.Texts, found)).OfType<DailyReviewAgain>()
                .OrderByDescending(word => word.Count).FirstOrDefault();
            if (best is not null)
                return best;
        }
        return null;
    }

    private static DailyReviewAgain? Places(VocabularyWord word, DailyReviewLink[] texts,
        Dictionary<string, IReadOnlyDictionary<string, WordPlace>> found)
    {
        var places = texts.Take(TextsOfWord)
            .Select(link => found.TryGetValue(link.ResourceId, out var text) && text.TryGetValue(word.Id, out var place)
                && place.Sentence.Length <= LongestSentence
                    ? new DailyReviewPlace(link.ResourceId, link.Title?.Trim() ?? string.Empty, link.Source, place.Sentence) : null)
            .OfType<DailyReviewPlace>()
            // One text kept twice is one place.
            .DistinctBy(place => string.Concat(place.Sentence.Where(char.IsLetterOrDigit)), StringComparer.Ordinal).ToArray();
        return places.Length < 2 ? null
            : new(word.Id, word.TargetLanguageTerm!.Trim(), word.NativeLanguageTerm!.Trim(), [.. places.Take(MostPlaces)], places.Length);
    }

    private static string Order(DateOnly day, string wordId) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{DailyReviewRules.DayKey(day)}\u001fagain\u001f{wordId}")));
}
