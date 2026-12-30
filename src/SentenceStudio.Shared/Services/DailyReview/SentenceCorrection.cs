using SentenceStudio.Shared.Models;

namespace SentenceStudio.Services.DailyReview;

/// <summary>
/// What to show of a sentence the learner wrote and a grader answered, the same in every activity.
/// The grader is a model: a correction that is not one is not shown as one.
/// </summary>
/// <param name="Compared">
/// The learner's sentence beside the corrected one. Null when no correction can be used, as from a
/// server that does not send one.
/// </param>
/// <param name="Corrected">The learner's own sentence, put right; the same sentence when nothing needs changing.</param>
/// <param name="Suggested">The recommended sentence, to show with nothing marked in place of a correction.</param>
/// <param name="AnotherWay">The recommended sentence, when the learner's needs no change and it says it differently.</param>
public sealed record SentenceCorrection(SentenceComparison? Compared, string? Corrected, string? Suggested, string? AnotherWay)
{
    public bool NeedsChange => Compared is { Places: > 0 };

    public static SentenceCorrection Of(string wrote, GradeResponse grade) =>
        Of(wrote, grade.CorrectedSentence, grade.GrammarNotes?.RecommendedTranslation ?? grade.RecommendedTranslation);

    public static SentenceCorrection Of(string wrote, string? corrected, string? recommended)
    {
        recommended = SentenceComparison.Of(wrote, recommended).Places > 0 && !string.IsNullOrWhiteSpace(recommended) ? recommended.Trim() : null;
        if (string.IsNullOrWhiteSpace(corrected))
            return new(null, null, recommended, null);
        var compared = SentenceComparison.Of(wrote, corrected);
        // Most of the words are others, so it is another sentence. In a short one two may have to change.
        if (compared.NewWords > Math.Max(2, compared.Wrote.Length / 2))
            return new(null, null, recommended, null);
        return new(compared, corrected.Trim(), null, compared.Places == 0 ? recommended : null);
    }
}
