using System.Collections.Immutable;

namespace SentenceStudio.Services.DailyReview;

/// <summary>A word of a compared sentence, in parts that are marked or not. It has none where only the other sentence has a word.</summary>
public sealed record SentenceWord(ImmutableArray<AnswerCell> Parts)
{
    public string Text => string.Concat(Parts.Select(part => part.Text));
}

/// <summary>
/// A sentence the learner wrote beside the right one, word by word, with only what changed marked:
/// the 을 and 에 of 약속을 and 약속에. Both have the same number of words. Every sentence the app
/// corrects is marked by this.
/// </summary>
/// <param name="Places">How many separate places are marked. Whole words that changed side by side are one.</param>
/// <param name="NewWords">How many words are another word altogether, or are only in one of the two.</param>
public sealed record SentenceComparison(ImmutableArray<SentenceWord> Wrote, ImmutableArray<SentenceWord> Correct, int Places, int NewWords)
{
    public static SentenceComparison Of(string? wrote, string? correct)
    {
        var words = AnswerComparison.OfSentences(wrote, correct);
        List<SentenceWord> left = [], right = [];
        int places = 0, newWords = 0;
        var afterNewWord = false;
        foreach (var (from, to) in words.Wrote.Zip(words.Correct))
        {
            var (wroteWord, correctWord) = (AnswerComparison.Bare(from.Text), AnswerComparison.Bare(to.Text));
            var inside = from.Differs && from.Text.Length > 0 && to.Text.Length > 0 ? AnswerComparison.Of(wroteWord, correctWord) : null;
            // Marks all over a word are harder to read than a marked word.
            if (inside is not null && inside.Differences * 2 > Math.Max(Length(inside.Wrote), Length(inside.Correct)))
                inside = null;
            var (wroteParts, correctParts) = inside is null
                ? ([new AnswerCell(wroteWord, from.Differs)], [new AnswerCell(correctWord, to.Differs)]) : (inside.Wrote, inside.Correct);
            var newWord = inside is null && from.Differs;
            newWords += newWord ? 1 : 0;
            if (!(newWord && afterNewWord))
                places += correctParts.Where((part, at) => part.Differs && (at == 0 || !correctParts[at - 1].Differs)).Count();
            afterNewWord = newWord;
            left.Add(Word(wroteParts, from.Text[wroteWord.Length..]));
            right.Add(Word(correctParts, to.Text[correctWord.Length..]));
        }
        // Words written together or apart are one thing to change, however many marks that takes.
        if (places > 1 && Joined(words.Wrote) == Joined(words.Correct))
            places = 1;
        return new([.. left], [.. right], places, newWords);

        static string Joined(ImmutableArray<AnswerCell> cells) => string.Concat(cells.Select(cell => AnswerComparison.Bare(cell.Text)));
    }

    private static int Length(ImmutableArray<AnswerCell> cells) => cells.Count(cell => cell.Text.Length > 0);

    /// <summary>The parts marked alike joined into one, and the full stop after them, which is never marked.</summary>
    private static SentenceWord Word(ImmutableArray<AnswerCell> cells, string stop)
    {
        var parts = new List<AnswerCell>();
        foreach (var cell in cells.Add(new(stop, false)).Where(cell => cell.Text.Length > 0))
            if (parts.Count > 0 && parts[^1].Differs == cell.Differs)
                parts[^1] = cell with { Text = parts[^1].Text + cell.Text };
            else
                parts.Add(cell);
        return new([.. parts]);
    }
}
