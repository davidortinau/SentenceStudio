using System.Text.RegularExpressions;
using SentenceStudio.Services.DailyReview;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Shared.Services;

/// <summary>What there is to say about a sentence the learner wrote.</summary>
public enum SentenceVerdict
{
    /// <summary>Nothing to change.</summary>
    Right,

    /// <summary>Its corrected version says what to change.</summary>
    Change,

    /// <summary>The language is right, and the picture shows something else.</summary>
    Picture,

    /// <summary>There is no correction to mark, as from an older server, or the grade is too low to call it right.</summary>
    Compare,
}

/// <summary>What is true of the picture, beside the learner's sentence. <paramref name="Compared"/> is null when most of it differs.</summary>
public sealed record TrueSentence(string Text, string? Meaning, SentenceComparison? Compared);

/// <summary>
/// A sentence the learner wrote and what the grader made of it, the same in Writing, Translation and
/// Describe a Scene on every client.
/// </summary>
/// <param name="Meaning">What the sentence says, or was to say, in the learner's language.</param>
/// <param name="Reason">Why, in the grader's words.</param>
public sealed partial record WrittenSentence(
    string Wrote, SentenceCorrection Correction, SentenceVerdict Verdict, string? Meaning, string? Reason,
    double Accuracy, double Fluency, TrueSentence? True = null)
{
    /// <summary>A sentence graded lower than this is never called right.</summary>
    public const double RightFrom = 80;

    /// <param name="meaning">What the sentence was to say, when the activity knows it better than the grader.</param>
    /// <param name="ofPicture">It describes a picture, so it can be right and still not true.</param>
    public static WrittenSentence Of(string wrote, GradeResponse grade, string? meaning = null, bool ofPicture = false)
    {
        wrote = wrote.Trim();
        var correction = SentenceCorrection.Of(wrote, grade);
        var notes = grade.GrammarNotes?.Explanation;
        var asked = Text(meaning) ?? Text(grade.SentenceMeaning);
        if (correction.NeedsChange)
            return Make(SentenceVerdict.Change, correction, notes, grade.AccuracyExplanation, grade.FluencyExplanation);
        if (ofPicture && string.Equals(grade.LookAt?.Trim(), "picture", StringComparison.OrdinalIgnoreCase))
            return Make(SentenceVerdict.Picture, correction, grade.AccuracyExplanation, notes) with { True = TrueOf(wrote, grade) };
        // Without a correction, a recommendation that is the learner's own sentence says the same.
        var unchanged = correction.Compared is not null || IsOwn(wrote, grade.GrammarNotes?.RecommendedTranslation ?? grade.RecommendedTranslation);
        return unchanged && grade.Accuracy >= RightFrom
            ? Make(SentenceVerdict.Right, correction, notes, grade.FluencyExplanation, grade.AccuracyExplanation)
            : Make(SentenceVerdict.Compare, correction with { Suggested = correction.Suggested ?? correction.AnotherWay, AnotherWay = null },
                grade.AccuracyExplanation, notes, grade.FluencyExplanation);

        WrittenSentence Make(SentenceVerdict verdict, SentenceCorrection shown, params string?[] reasons) =>
            new(wrote, shown, verdict, asked, reasons.Select(Text).Where(reason => reason is not null).Select(Points!).FirstOrDefault(), grade.Accuracy, grade.Fluency);
    }

    /// <summary>The grader writes a list in one line ("- this. - that."); each point goes on its own.</summary>
    private static string Points(string reason) => !reason.StartsWith("- ", StringComparison.Ordinal) && !reason.StartsWith("• ", StringComparison.Ordinal) ? reason
        : string.Join('\n', Bullet().Split(reason).Select(point => point.Trim()).Where(point => point.Length > 0).Select(point => "• " + point));

    [GeneratedRegex(@"(?:^|(?<=[.!?)])\s|\n)\s*[-•]\s+")]
    private static partial Regex Bullet();

    private static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static bool IsOwn(string wrote, string? recommended) =>
        SentenceCorrection.Recommended(wrote, recommended) is { } own && SentenceComparison.Of(wrote, own).Places == 0;

    private static TrueSentence? TrueOf(string wrote, GradeResponse grade)
    {
        // The same care as with a correction: a note beside it, or a sentence in another language, is not one.
        if (SentenceCorrection.Recommended(wrote, grade.TrueSentence) is not { } text || SentenceComparison.Of(wrote, text) is not { Places: > 0 } compared)
            return null;
        return new(text, Text(grade.TrueSentenceMeaning), compared.IsAnother ? null : compared);
    }
}
