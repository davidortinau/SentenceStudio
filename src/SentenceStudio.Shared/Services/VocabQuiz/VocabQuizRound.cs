using System.Collections.Immutable;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Shared.Services;

/// <summary>What one question of the round came to.</summary>
public enum VocabQuizMark { Ahead, Current, Right, Wrong }

/// <summary>One word of a finished round.</summary>
/// <param name="Done">It leaves this quiz: it was answered often enough, or the learner knows it.</param>
/// <param name="Known">The learner marked it Known, so it is neither right nor missed.</param>
/// <param name="Missed">What was answered wrong is in <paramref name="Wrong"/>, when it is known.</param>
public sealed record VocabQuizRoundWord(string Word, string Meaning, bool Missed, bool Done, bool Known, VocabQuizWrongAnswer? Wrong);

/// <summary>The rules of a round that every client follows.</summary>
public static class VocabQuizRound
{
    /// <summary>What was answered wrong belongs to the round it was answered in.</summary>
    public static void Begin(IEnumerable<VocabularyQuizItem> words)
    {
        foreach (var word in words)
            word.WrongAnswer = null;
    }

    /// <summary>Keeps the first wrong answer to a word in this round.</summary>
    public static void Miss(VocabularyQuizItem word, string answer, bool typed)
    {
        if (!string.IsNullOrWhiteSpace(answer))
            word.WrongAnswer ??= new(answer.Trim(), typed);
    }

    /// <summary>
    /// A run saved by an app that does not keep the wrong answer has only whether the word was right,
    /// which stays true through later rounds.
    /// </summary>
    public static bool Missed(VocabularyQuizItem word) =>
        !word.MarkedKnownByLearner && (word.WrongAnswer is not null || !word.WasCorrectThisSession);

    /// <summary>A wrong choice is looked at for as long as the learner wants; everything else moves on by itself.</summary>
    public static bool WaitsForNext(string? mode, bool wasCorrect) => mode == "MultipleChoice" && !wasCorrect;

    /// <summary>One mark for each question the round began with.</summary>
    /// <param name="started">The words the round began with.</param>
    /// <param name="left">The word on screen and those after it.</param>
    /// <param name="answered">The word on screen is answered.</param>
    public static ImmutableArray<VocabQuizMark> Marks(
        IReadOnlyCollection<VocabularyQuizItem> started, IReadOnlyList<VocabularyQuizItem> left, bool answered)
    {
        var ahead = left.Skip(answered ? 1 : 0).Select(word => word.Word.Id).ToHashSet(StringComparer.Ordinal);
        var marks = started.Where(word => !ahead.Contains(word.Word.Id))
            .Select(word => Missed(word) ? VocabQuizMark.Wrong : VocabQuizMark.Right).ToList();
        if (!answered && left.Count > 0)
            marks.Add(VocabQuizMark.Current);
        while (marks.Count < started.Count)
            marks.Add(VocabQuizMark.Ahead);
        return [.. marks];
    }

    public static VocabQuizRoundWord Word(VocabularyQuizItem word) => new(
        word.Word.TargetLanguageTerm?.Trim() ?? string.Empty, word.Word.NativeLanguageTerm?.Trim() ?? string.Empty,
        Missed(word), word.ReadyToRotateOut, word.MarkedKnownByLearner, word.WrongAnswer);
}
