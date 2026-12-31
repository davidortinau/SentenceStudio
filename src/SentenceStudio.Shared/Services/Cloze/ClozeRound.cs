using System.Collections.Immutable;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Shared.Services;

/// <summary>
/// A sentence with a word taken out. <paramref name="Blanked"/> has <see cref="ClozureAnswerHelper.BlankMarker"/>
/// in every place the word was; <paramref name="Word"/> is the word as it stands in the sentence, and
/// <paramref name="Dictionary"/> as it is learned.
/// </summary>
public sealed record ClozeSentence(string Text, string Translation, string Word, string Blanked, string Dictionary)
{
    /// <summary>Null when the word is not in the sentence: shown without a blank, it would give the answer away.</summary>
    public static ClozeSentence? Of(string? text, string? translation, string? wordAsUsed, string? dictionaryForm) =>
        ClozureAnswerHelper.TryBlankSentence(text, wordAsUsed, dictionaryForm) is not { } blanked ? null
            : new(text!.Trim(), translation?.Trim() ?? string.Empty,
                (text.Contains(wordAsUsed!, StringComparison.Ordinal) ? wordAsUsed! : dictionaryForm!).Trim(), blanked.Trim(),
                (string.IsNullOrWhiteSpace(dictionaryForm) ? wordAsUsed! : dictionaryForm).Trim());

    /// <summary>What stands around the blanks, in order: a blank is between each two of them.</summary>
    public ImmutableArray<string> Around => [.. Blanked.Split(ClozureAnswerHelper.BlankMarker)];

    /// <summary>The sentence with something else in the blank.</summary>
    public string With(string word) => Blanked.Replace(ClozureAnswerHelper.BlankMarker, word.Trim(), StringComparison.Ordinal);
}

/// <summary>A sentence that was answered. <paramref name="Answer"/> is the first answer to it, the only one that counts.</summary>
public sealed record ClozeAnswered(ClozeSentence Sentence, bool IsRight, string Answer, bool Typed);

/// <summary>The rules of a round of Cloze that every client follows.</summary>
public static class ClozeRound
{
    /// <summary>
    /// Choices are explicit, so they match strictly. A typed answer that only has another particle is right,
    /// the first time and when it is typed again.
    /// </summary>
    public static bool IsRight(string? answer, string? word, bool typed) => typed
        ? ClozureAnswerHelper.AreAnswersEquivalent(answer, word)
        : string.Equals(answer?.Trim(), word?.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// How a choice is marked once the sentence is answered: by the rule it is graded with, so a choice that
    /// counted as right is never drawn as wrong.
    /// </summary>
    public static (bool Right, bool Wrong) MarkOf(string option, ClozeAnswered? answered)
    {
        var right = answered is not null && IsRight(option, answered.Sentence.Word, typed: false);
        return (right, !right && option.Trim() == answered?.Answer);
    }

    /// <summary>One mark for each sentence. Sentences are answered in order.</summary>
    public static ImmutableArray<VocabQuizMark> Marks(IReadOnlyList<ClozeAnswered> answered, int index, int total)
    {
        var marks = answered.Take(total).Select(answer => answer.IsRight ? VocabQuizMark.Right : VocabQuizMark.Wrong).ToList();
        if (index >= marks.Count && marks.Count < total)
            marks.Add(VocabQuizMark.Current);
        while (marks.Count < total)
            marks.Add(VocabQuizMark.Ahead);
        return [.. marks];
    }
}
