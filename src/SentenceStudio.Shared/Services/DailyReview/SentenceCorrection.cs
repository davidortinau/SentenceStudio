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
        recommended = Recommended(wrote, recommended);
        if (SentenceComparison.Of(wrote, recommended).Places == 0)
            recommended = null;
        if (string.IsNullOrWhiteSpace(corrected) || corrected.Contains(" / ") && !wrote.Contains(" / ") || HasNote(wrote, corrected)
            || SentenceComparison.Of(wrote, corrected) is not { IsAnother: false } compared)
            return new(null, null, recommended, null);
        return new(compared, corrected.Trim(), null, compared.Places == 0 ? recommended : null);
    }

    /// <summary>
    /// The one sentence of a recommendation. The grader may offer several ("A / B"): the nearest to what the
    /// learner wrote.
    /// </summary>
    public static string? Recommended(string wrote, string? recommended) =>
        (recommended ?? string.Empty).Split(" / ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(sentence => !HasNote(wrote, sentence))
            .MinBy(sentence => AnswerComparison.OfSentences(wrote, sentence).Differences);

    /// <summary>A note beside the sentence, or a sentence in the learner's own language, is nothing to learn from.</summary>
    private static bool HasNote(string wrote, string sentence) => sentence.Contains('(') && !wrote.Contains('(')
        || wrote.Any(DailyReviewSentenceGrade.IsHangul) && !wrote.Any(char.IsAsciiLetter) && sentence.Any(char.IsAsciiLetter);
}
