using System.Globalization;

namespace SentenceStudio.Services.Progress;

/// <summary>
/// What Study's header says about the learner's words, the same on every client: how many they have
/// met (drawn with an open ring), how many they know (a filled dot), and on the next line how well
/// the last seven days went. Built with a client's own lookup of a text key.
/// </summary>
/// <param name="Met">"1,284 met".</param>
/// <param name="Known">"376 known".</param>
/// <param name="Accuracy">"84% accuracy over 7 days"; null when nothing was answered right in that time.</param>
/// <param name="Spoken">All of it as one sentence, for a screen reader.</param>
public sealed record StudySummaryText(string Met, string Known, string? Accuracy, string Spoken)
{
    public static StudySummaryText From(VocabProgressSummary summary, Func<string, string> text, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        string Format(string key, params object[] args) => string.Format(culture, text(key), args);
        var met = summary.Met.ToString("N0", culture);
        var known = summary.Known.ToString("N0", culture);
        var percent = (int)Math.Round(summary.SuccessRate7d * 100);
        var accuracy = percent > 0 ? Format("Study_Accuracy", percent) : null;
        var words = Format(summary.Met == 1 ? "Study_SummarySpokenOne" : "Study_SummarySpoken", met, known);
        return new(Format("Study_Met", met), Format("Study_Known", known), accuracy,
            accuracy is null ? words : $"{words}, {accuracy}");
    }
}
