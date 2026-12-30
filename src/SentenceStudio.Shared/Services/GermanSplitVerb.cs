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
        "auseinander", "gegenüber", "zusammen", "entgegen", "herüber", "hinüber", "vorwärts", "herbei", "nieder", "durch", "unter", "herunter", "hinunter", "spazieren", "vorüber", "zurück", "vorbei", "voraus", "weiter", "wieder", "herauf",
        "heraus", "herein", "hinauf", "hinaus", "hinein", "kennen", "über", "dazu", "fort", "raus", "rein", "herab", "heran", "herum", "hinzu", "voran", "statt", "nach", "fest", "teil", "fern", "frei", "heim", "hoch", "los", "mit", "weg", "auf", "aus", "bei",
        "dar", "ein", "her", "hin", "vor", "ab", "an", "da", "um", "zu",
    ];

    /// <param name="sentence">In lower case, as <paramref name="verb"/> and <paramref name="usedForm"/> are.</param>
    public static bool IsUsed(string sentence, string verb, string usedForm)
    {
        if (verb.Contains(' ') || Prefixes.FirstOrDefault(prefix => verb.StartsWith(prefix, StringComparison.Ordinal) && verb.Length >= prefix.Length + 3) is not { } prefix)
            return false;
        var named = Spelled().Matches(usedForm).Select(word => word.Value).Where(word => word != prefix).ToArray();
        // The part that comes off stands at the end of its clause; "auf den Tisch" is another word.
        // The verb is anywhere before it: "Ich kaufe Brot und Milch ein".
        return Sentences().Split(sentence).Any(part => Spelled().Matches(part) is var words && words.Index().Any(end =>
            end.Item.Value == prefix && EndsClause().IsMatch(part[(end.Item.Index + prefix.Length)..])
            && words.Take(end.Index).Any(word => named.Contains(word.Value, StringComparer.Ordinal)
                || word.Value.StartsWith(verb.AsSpan(prefix.Length, 3), StringComparison.Ordinal))));
    }

    [GeneratedRegex(@"\p{L}+")]
    private static partial Regex Spelled();

    [GeneratedRegex(@"[.;:!?\n]")]
    private static partial Regex Sentences();

    [GeneratedRegex(@"^(?:\P{L}*$|\s*[,–—]|\s+(?:und|oder|aber|denn|sondern|als|wie|zu)\b|\s+-)")]
    private static partial Regex EndsClause();
}
