using System.Collections.Immutable;
using System.Text.RegularExpressions;

namespace SentenceStudio.Shared.Services;

/// <summary>What Translation asks and how it ends, the same on every client.</summary>
public sealed partial class TranslationText(Func<string, string> text)
{
    public SentenceText Sentence { get; } = new(text);

    public string this[string key] => text(key);

    /// <summary>The lines of a skill's description to show before the start, up to its examples. The hyphen of an ending (-지 않다) is no bullet.</summary>
    public static ImmutableArray<string> Grammar(string? description)
    {
        const int most = 8;
        var lines = ImmutableArray.CreateBuilder<string>();
        foreach (var raw in (description ?? string.Empty).Split('\n'))
        {
            var line = Bullet().Replace(raw.Trim(), string.Empty);
            if (line.Length == 0)
                continue;
            if (line.StartsWith("###", StringComparison.Ordinal) || line.StartsWith("Examples", StringComparison.OrdinalIgnoreCase)
                || line.StartsWith("Example:", StringComparison.OrdinalIgnoreCase) || lines.Count == most)
                break;
            lines.Add(line);
        }
        return lines.ToImmutable();
    }

    [GeneratedRegex(@"^(?:[-*•]+(?:\s+|$))+")]
    private static partial Regex Bullet();

    /// <param name="language">The language being learned.</param>
    public string Start(int sentences, string language) => Sentence.Answers.Count("Translation_StartTitle", sentences, language);

    public string Progress(int sentence, int sentences) => Sentence.Format("Cloze_SentenceOf", sentence, sentences);

    public string Instruction(bool tiles, string language) => tiles ? this["Translation_TapInOrder"] : Sentence.Format("Translation_WriteItIn", language);

    /// <summary>A mark for each sentence. One that was passed stays unmarked.</summary>
    /// <param name="graded">Whether each sentence so far was graded.</param>
    public static ImmutableArray<VocabQuizMark> Marks(int count, int current, Func<int, bool> graded) =>
        [.. Enumerable.Range(0, count).Select(at => graded(at) ? VocabQuizMark.Right : at == current ? VocabQuizMark.Current : VocabQuizMark.Ahead)];

    public SentenceFinishText Finish(IReadOnlyCollection<WrittenSentence> sentences)
    {
        var right = sentences.Count(sentence => sentence.Verdict == SentenceVerdict.Right);
        return Sentence.Finish(this["Translation_FinishedLabel"], sentences.Count == 0 ? this["Translation_NoneChecked"]
            : right == sentences.Count ? this[right == 1 ? "Translation_ItNeededNoChange" : "Translation_NoneNeededChange"]
            : right == 0 ? Sentence.Answers.Count("Translation_ToLearnFrom", sentences.Count)
            : Sentence.Format("Translation_NeededNoChange", right, sentences.Count), sentences, countsRight: false);
    }

    public string More(int sentences) => Sentence.Answers.Count("Translation_NewSentences", sentences);

    public string Again(int sentences) => Sentence.Answers.Count("Translation_SameAgain", sentences);
}

/// <summary>
/// The word tiles of a sentence. Which ones are used follows from what stands on the line, so editing the
/// line and tapping a tile never disagree.
/// </summary>
public static class TranslationTiles
{
    /// <param name="tapped">The tiles that were tapped, for telling two tiles with the same word apart.</param>
    public static ImmutableArray<bool> Used(IReadOnlyList<string> tiles, string? line, IReadOnlyCollection<int> tapped)
    {
        var used = new bool[tiles.Count];
        foreach (var word in TranslationSentenceBlocks.SentenceWords(line))
        {
            var at = Enumerable.Range(0, tiles.Count).Where(i => !used[i] && string.Equals(tiles[i], word, StringComparison.OrdinalIgnoreCase))
                .OrderBy(i => tapped.Contains(i) ? 0 : 1).Cast<int?>().FirstOrDefault();
            if (at is { } found)
                used[found] = true;
        }
        return [.. used];
    }

    /// <summary>
    /// The line with the tile's word put at its end, or, for a used tile, with that word taken out again, and
    /// the tiles that are now tapped.
    /// </summary>
    public static (string Line, ImmutableArray<int> Tapped) Tap(IReadOnlyList<string> tiles, int index, string? line, ImmutableArray<int> tapped)
    {
        var text = (line ?? string.Empty).Trim();
        if (!Used(tiles, text, tapped)[index])
            // Its place in the list may be left from a line that was erased since.
            return (text.Length == 0 ? tiles[index] : $"{text} {tiles[index]}", [.. tapped.Remove(index), index]);
        var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).ToList();
        words.RemoveAt(words.FindLastIndex(word => TranslationSentenceBlocks.SentenceWords(word) is [var bare] && string.Equals(bare, tiles[index], StringComparison.OrdinalIgnoreCase)));
        return (string.Join(' ', words), tapped.Remove(index));
    }
}
