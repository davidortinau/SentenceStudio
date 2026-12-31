using System.Collections.Immutable;
using SentenceStudio.Services.DailyReview;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Shared.Services;

/// <summary>Whether a round is the best one so far.</summary>
public enum AssociationBest { None, Week, Ever }

/// <summary>An answer that was checked against the word.</summary>
/// <param name="Text">As it is written right.</param>
/// <param name="Marked">What was put right in it; null when nothing was.</param>
/// <param name="Why">What it means and how it goes with the word, and what was written when that was put right.</param>
public sealed record AssociationLine(string Text, ImmutableArray<SentenceWord>? Marked, int Points, string? Why, string Said)
{
    public bool IsRelated => Points > 0;
}

/// <summary>A word of the round with the answers that went with it.</summary>
public sealed record AssociationWord(string Word, string? Meaning, ImmutableArray<ClueGrade> Answers)
{
    public int Points => Answers.Sum(AssociationText.Points);
}

public sealed record AssociationWordLine(string Word, string Points, string Answers);

public sealed record AssociationFinishText(string Label, string Title, string? Body, string? ListTitle, ImmutableArray<AssociationWordLine> Words);

/// <summary>What Word Association says and counts, the same on every client.</summary>
public sealed class AssociationText(Func<string, string> text)
{
    public DailyReviewText Answers { get; } = new(text);

    public string this[string key] => text(key);

    /// <summary>A related answer is worth 1 point, a related full sentence 2.</summary>
    public static int Points(ClueGrade answer) => !answer.Related ? 0 : answer.IsCloze ? 2 : 1;

    public string Progress(int word, int words) => Answers.Format("WordAssoc_Word", word, words);

    /// <param name="waiting">The answers not checked yet, with the one still being typed.</param>
    public string Check(int waiting) => Answers.Count("WordAssoc_Check", waiting);

    /// <summary>"3 of 4 go with it."</summary>
    public string Checked(IReadOnlyCollection<ClueGrade> answers) =>
        Answers.Format(answers.Count(answer => answer.Related) == 1 ? "WordAssoc_GoWithItOne" : "WordAssoc_GoWithIt", answers.Count(answer => answer.Related), answers.Count);

    public string PointCount(int points) => points == 0 ? this["WordAssoc_NoLink"] : Answers.Count("WordAssoc_Points", points);

    public AssociationLine Line(ClueGrade answer)
    {
        var wrote = answer.Text.Trim();
        // A correction is a model's: one that is mostly something else is not shown as one.
        var compared = string.IsNullOrWhiteSpace(answer.CorrectedText) ? null : SentenceComparison.Of(wrote, answer.CorrectedText);
        if (compared is not { Places: > 0, IsAnother: false })
            compared = null;
        var why = string.Join(' ', new[] { Text(answer.Explanation), compared is null ? null : Answers.Format("DailyReview_YouWroteSpoken", Bare(wrote)) }.Where(part => part is not null));
        var shown = compared is null ? wrote : answer.CorrectedText!.Trim();
        return new(shown, compared?.Correct, Points(answer), why.Length == 0 ? null : why, $"{Bare(shown)}. {PointCount(Points(answer))}. {why}".Trim());

        static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim() is var said && char.IsLetterOrDigit(said[^1]) ? said + "." : value.Trim();
    }

    /// <param name="words">The words that were answered; one that was skipped is not among them.</param>
    public AssociationFinishText Finish(IReadOnlyCollection<AssociationWord> words, AssociationBest best)
    {
        var answers = words.SelectMany(word => word.Answers).ToList();
        var (points, related, sentences) = (answers.Sum(Points), answers.Count(answer => answer.Related), answers.Count(answer => answer is { Related: true, IsCloze: true }));
        var title = points == 0 ? this[answers.Count == 0 ? "WordAssoc_NothingWritten" : "WordAssoc_NoPoints"] : best switch
        {
            AssociationBest.Ever => Answers.Count("WordAssoc_BestEver", points),
            AssociationBest.Week => Answers.Count("WordAssoc_BestWeekPoints", points),
            _ => Answers.Count("WordAssoc_Points", points),
        };
        var body = answers.Count == 0 ? null
            : related == answers.Count ? this[related == 1 ? "WordAssoc_ItWentWith" : "WordAssoc_AllWentWith"]
            : Answers.Format("WordAssoc_WentWith", related, answers.Count);
        if (body is not null && sentences > 0)
            body += ' ' + Answers.Count("WordAssoc_Sentences", sentences);
        return new(this["WordAssoc_FinishedLabel"], title, body, words.Count == 0 ? null : this["WordAssoc_WhatYouLinked"],
            [.. words.Select(word => new AssociationWordLine(word.Word, PointCount(word.Points),
                string.Join(", ", word.Answers.Where(answer => answer.Related).DefaultIfEmpty().Select(answer => answer is null ? string.Join(", ", word.Answers.Select(wrote => Bare(wrote.Text.Trim()))) : Bare(Line(answer).Text)))))]);
    }

    /// <summary>A sentence without its full stop, where a mark of the list follows it.</summary>
    private static string Bare(string sentence) => sentence.TrimEnd('.', '。');

    public string More(int words) => Answers.Count("WordAssoc_MoreWords", words);
}
