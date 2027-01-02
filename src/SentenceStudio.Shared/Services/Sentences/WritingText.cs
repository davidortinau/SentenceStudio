using System.Collections.Immutable;

namespace SentenceStudio.Shared.Services;

/// <summary>Where the words on offer are from.</summary>
/// <param name="Resource">The title of the resource they were drawn from; null when they were picked for this practice.</param>
/// <param name="New">How many of those on screen the learner never answered for.</param>
/// <param name="Plan">They are the words of today's plan.</param>
public sealed record WritingWordsFrom(string? Resource, int Shown, int New, bool Plan = false);

/// <summary>What Writing asks and how it ends, the same on every client.</summary>
public sealed class WritingText(Func<string, string> text)
{
    /// <summary>The finish can be reached from this many sentences on.</summary>
    public const int Sentences = 3;

    public SentenceText Sentence { get; } = new(text);

    public string this[string key] => text(key);

    /// <summary>Where the words come from and why these, in one line under the question. Null when there are none.</summary>
    public string? From(WritingWordsFrom? from) => from is not { Shown: > 0 } ? null
        : string.Join(' ', new[] { from.Resource is { } resource ? Format("Writing_FromResource", string.IsNullOrWhiteSpace(resource) ? this["NativeResources_Untitled"] : resource.Trim())
                : this[from.Plan ? "Writing_FromPlan" : "Writing_FromPicked"],
            from.New == 0 ? null : this[from.New == from.Shown ? "Writing_FromAllNew" : "Writing_FromSomeNew"] }.Where(part => part is not null));

    private string Format(string key, params object[] args) => Sentence.Format(key, args);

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
