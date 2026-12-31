namespace SentenceStudio.Shared.Services;

/// <summary>What Describe a Scene asks and how it ends, the same on every client.</summary>
public sealed class SceneText(Func<string, string> text)
{
    public SentenceText Sentence { get; } = new(text);

    public string this[string key] => text(key);

    public string Progress(int sentence) => Sentence.Format("Sentence_Number", sentence);

    public SentenceFinishText Finish(IReadOnlyCollection<WrittenSentence> sentences) => Sentence.Finish(
        this["Scene_FinishedLabel"], Sentence.Answers.Count("Scene_DescribedIn", sentences.Count), sentences, countsRight: true);
}
