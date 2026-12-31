using System.Collections.Immutable;

namespace SentenceStudio.Shared.Services;

/// <summary>What Writing asks and how it ends, the same on every client.</summary>
public sealed class WritingText(Func<string, string> text)
{
    /// <summary>The finish can be reached from this many sentences on.</summary>
    public const int Sentences = 3;

    public SentenceText Sentence { get; } = new(text);

    public string this[string key] => text(key);

    public string Progress(int sentence) => Sentence.Format("Sentence_Number", sentence);

    /// <summary>A mark for each sentence of the first three, and for each one after that.</summary>
    public static ImmutableArray<VocabQuizMark> Marks(int written, bool writing) =>
        [.. Enumerable.Range(0, Math.Max(Sentences, written + (writing ? 1 : 0)))
            .Select(at => at < written ? VocabQuizMark.Right : at == written && writing ? VocabQuizMark.Current : VocabQuizMark.Ahead)];

    /// <param name="language">The language the learner reads, or the one being learned when the text was the learner's own.</param>
    public string SeeIn(string language) => Sentence.Format("Writing_SeeIn", language);

    public string Says(string language) => Sentence.Format("Writing_Says", language);

    public SentenceFinishText Finish(IReadOnlyCollection<WrittenSentence> sentences) => Sentence.Finish(
        this["Writing_FinishedLabel"], Sentence.Answers.Count("Writing_YouWrote", sentences.Count), sentences, countsRight: true);
}
