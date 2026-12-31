using System.Collections.Immutable;
using SentenceStudio.Services.DailyReview;

namespace SentenceStudio.Shared.Services;

/// <summary>A missed sentence to read once more, and what was answered.</summary>
public sealed record ClozeMissedLine(string Sentence, string Translation, string Answered);

/// <summary>What the end of a round says.</summary>
public sealed record ClozeSummaryText(
    string Label, string Title, string? Body, ImmutableArray<ClozeMissedLine> Missed, ImmutableArray<string> Right);

/// <summary>What Cloze says, the same on every client. Built with a client's own lookup of a text key.</summary>
public sealed class ClozeText(Func<string, string> text)
{
    private readonly VocabQuizText _quiz = new(text);

    /// <summary>The wording shared with Daily Review.</summary>
    public DailyReviewText Answers => _quiz.Answers;

    public string this[string key] => text(key);

    private string Format(string key, params object[] args) => Answers.Format(key, args);

    public string Progress(int sentence, int sentences) => Format("Cloze_SentenceOf", sentence, sentences);

    public string Question(bool typed) => this[typed ? "Cloze_WriteMissing" : "Cloze_ChooseMissing"];

    /// <summary>
    /// The verdict on the first answer. A typed answer with another particle is right, and the sentence's own
    /// form is shown for it; a wrong choice is shown in the sentence.
    /// </summary>
    public VocabQuizVerdict Verdict(ClozeAnswered answered)
    {
        var (sentence, answer) = (answered.Sentence, answered.Answer.Trim());
        if (!answered.IsRight)
            return new(false, Format("Cloze_MissingWordIs", sentence.Word), answered.Typed ? null : this["Cloze_YouChose"],
                answered.Typed ? null : sentence.With(answer));
        return AnswerComparison.Of(answer, sentence.Word).Differences == 0
            ? new(true, this["DailyReview_Correct"], null, null)
            : new(true, this["DailyReview_Correct"], this["Cloze_SentenceHas"], sentence.Word);
    }

    /// <summary>The one syllable that differs, for a typed miss; null when more do.</summary>
    public string? Difference(ClozeAnswered answered) => answered is { IsRight: false, Typed: true }
        ? Answers.Difference(AnswerComparison.Of(answered.Answer, answered.Sentence.Word)) : null;

    public ClozeSummaryText Summary(IReadOnlyList<ClozeAnswered> answered)
    {
        var missed = answered.Where(answer => !answer.IsRight).ToImmutableArray();
        var right = answered.Where(answer => answer.IsRight).Select(answer => answer.Sentence.Word).ToImmutableArray();
        return new(
            this["Cloze_FinishedLabel"], Format("VocabQuiz_RoundRight", right.Length, answered.Count),
            missed.IsEmpty ? null : _quiz.NeedAnotherTry([.. missed.Select(answer => answer.Sentence.Dictionary).Distinct()]),
            [.. missed.Select(answer => new ClozeMissedLine(answer.Sentence.Text, answer.Sentence.Translation,
                Format(answer.Typed ? "VocabQuiz_YouWrote" : "Cloze_YouChoseWord", answer.Answer.Trim())))],
            right);
    }

    /// <summary>"6 right", over the words in one line.</summary>
    public string RightCount(int count) => Format("VocabQuiz_RightCount", count);

    public string More(int count) => Format("Cloze_MoreSentences", count);
}
