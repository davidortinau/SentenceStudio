using System.Collections.Immutable;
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
/// <param name="Asked"><paramref name="Meaning"/> is what the sentence was asked to say, which it may not.</param>
public sealed partial record WrittenSentence(
    string Wrote, SentenceCorrection Correction, SentenceVerdict Verdict, string? Meaning, string? Reason,
    double Accuracy, double Fluency, TrueSentence? True = null, bool Asked = false)
{
    /// <summary>The words that were offered for it, when none of them is in it; otherwise empty.</summary>
    public ImmutableArray<string> NotUsed { get; init; } = [];

    /// <summary>
    /// Notes the words that were <paramref name="offered"/>, when it uses none of them. Anything that looks like one
    /// counts as used, also what only the grader recognizes: better to say nothing than to say it wrongly.
    /// </summary>
    public WrittenSentence Offered(IEnumerable<string?> offered, GradeResponse grade)
    {
        var words = offered.Select(Text).OfType<string>().Distinct(StringComparer.Ordinal).ToImmutableArray();
        return words.Any(Uses) ? this : this with { NotUsed = words };

        bool Uses(string word) => Wrote.Contains(word, StringComparison.OrdinalIgnoreCase) || KoreanPredicateMatcher.Contains(Wrote, word)
            // A word saved with its article (der Hund) is named without it.
            || (grade.VocabularyAnalysis ?? []).Any(used => Text(used.DictionaryForm) is { } form
                && (word.Equals(form, StringComparison.OrdinalIgnoreCase) || word.EndsWith(" " + form, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>A sentence graded lower than this is never called right.</summary>
    public const double RightFrom = 80;

    /// <summary>Asked to say something, a sentence graded lower than this says something else, however right its language is.</summary>
    private const double SaysItFrom = 50;

    /// <param name="meaning">What the sentence was to say, when the activity knows it better than the grader.</param>
    /// <param name="ofPicture">It describes a picture, so it can be right and still not true.</param>
    public static WrittenSentence Of(string wrote, GradeResponse grade, string? meaning = null, bool ofPicture = false)
    {
        wrote = wrote.Trim();
        var recommended = Text(grade.GrammarNotes?.RecommendedTranslation) ?? grade.RecommendedTranslation;
        var correction = SentenceCorrection.Of(wrote, grade.CorrectedSentence, recommended);
        var notes = grade.GrammarNotes?.Explanation;
        var asked = Text(meaning) ?? Text(grade.SentenceMeaning);
        // Its correction would only put the language right, and stand there as the translation.
        if (Text(meaning) is not null && grade.Accuracy < SaysItFrom && SentenceCorrection.Of(wrote, null, recommended).Suggested is { } better)
            return Make(SentenceVerdict.Compare, new(null, null, better, null), notes, grade.AccuracyExplanation, grade.FluencyExplanation);
        if (correction.NeedsChange)
        {
            var change = Make(SentenceVerdict.Change, correction, notes, grade.AccuracyExplanation, grade.FluencyExplanation);
            // Wrong in the language and about the picture: the correction says only the first.
            return ofPicture && grade.Accuracy < SaysItFrom && Text(grade.AccuracyExplanation) is { } said && Points(said) is var picture && change.Reason != picture
                ? change with { Reason = $"{change.Reason}\n{picture}" } : change;
        }
        if (ofPicture && string.Equals(grade.LookAt?.Trim(), "picture", StringComparison.OrdinalIgnoreCase))
            return Make(SentenceVerdict.Picture, correction, grade.AccuracyExplanation, notes) with { True = TrueOf(wrote, grade) };
        // Without a correction, a recommendation that is the learner's own sentence says the same.
        var unchanged = correction.Compared is not null || IsOwn(wrote, recommended);
        return unchanged && grade.Accuracy >= RightFrom
            ? Make(SentenceVerdict.Right, correction, notes, grade.FluencyExplanation, grade.AccuracyExplanation)
            : Make(SentenceVerdict.Compare, correction with { Suggested = correction.Suggested ?? correction.AnotherWay, AnotherWay = null },
                grade.AccuracyExplanation, notes, grade.FluencyExplanation);

        WrittenSentence Make(SentenceVerdict verdict, SentenceCorrection shown, params string?[] reasons) =>
            new(wrote, shown, verdict, asked, reasons.Select(Text).Where(reason => reason is not null).Select(Points!).FirstOrDefault(), grade.Accuracy, grade.Fluency, Asked: Text(meaning) is not null);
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
