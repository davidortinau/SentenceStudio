using System.Text.RegularExpressions;

namespace SentenceStudio.Shared.Services;

/// <summary>
/// Whether a sentence uses a German verb that comes apart: "Ich stehe um sieben auf" for aufstehen. The
/// grader names the form in its own way ("stehe auf", "stehe ... auf"), which is nowhere in the sentence as such.
/// </summary>
internal static partial class GermanSplitVerb
{
    // Longest first: "zurück" before "zu".
    private static readonly string[] Prefixes =
    [
        "zusammen", "entgegen", "herunter", "hinunter", "zurück", "vorbei", "weiter", "wieder", "herauf", "heraus", "herein", "hinauf",
        "hinaus", "hinein", "statt", "nach", "fest", "teil", "fern", "frei", "heim", "hoch", "los", "mit", "weg", "auf", "aus", "bei",
        "dar", "ein", "her", "hin", "vor", "ab", "an", "da", "um", "zu",
    ];

    /// <param name="sentence">In lower case, as <paramref name="usedForm"/> is.</param>
    public static bool IsUsed(string sentence, string term, string usedForm)
    {
        var verb = GermanAnswerMatcher.WithoutArticle(term.Trim()).ToLowerInvariant();
        if (verb.Contains(' ') || Prefixes.FirstOrDefault(prefix => verb.StartsWith(prefix, StringComparison.Ordinal) && verb.Length >= prefix.Length + 3) is not { } prefix)
            return false;
        var named = Spelled().Matches(usedForm).Select(word => word.Value).Where(word => word != prefix).ToArray();
        // The part that comes off stands at the end of its clause; "auf den Tisch" is another word.
        return Clauses().Split(sentence).Select(clause => Spelled().Matches(clause).Select(word => word.Value).ToArray())
            .Any(words => words.Length > 1 && words[^1] == prefix && words[..^1].Any(word =>
                named.Contains(word, StringComparer.Ordinal) || word.StartsWith(verb.AsSpan(prefix.Length, 3), StringComparison.Ordinal)));
    }

    [GeneratedRegex(@"\p{L}+")]
    private static partial Regex Spelled();

    [GeneratedRegex(@"[.,;:!?\n]|\b(?:und|oder|aber|denn|sondern)\b")]
    private static partial Regex Clauses();
}
