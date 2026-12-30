using System.Text;
using System.Text.RegularExpressions;
using SentenceStudio.Data;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Shared.Services;

/// <summary>
/// Grades a typed German word. <see cref="FuzzyMatcher"/> allows two wrong letters and any one of the
/// words, which in German accepts another word (sehen for gehen, schon for schön) and the wrong gender
/// (die Hund). Here a wrong article, a changed ending, a lost umlaut and another word are misses. A
/// missing article and a slip that leaves the word recognizable are right, and the full form is shown.
/// </summary>
public static partial class GermanAnswerMatcher
{
    // One typing slip away from another common word, so the slip cannot be told from the word.
    private static readonly HashSet<string> Confusable = new(StringComparer.Ordinal)
    {
        "beten", "betten", "bieten", "bitten", "hasen", "hassen", "hüte", "hütte", "lasen", "lassen", "miete", "mieten", "mitte",
        "mitten", "ofen", "offen", "quälen", "quellen", "rasen", "rassen", "rate", "raten", "ratte", "ratten", "schal", "schall",
        "schiessen", "schliessen", "schiff", "schief", "stahl", "stall", "stil", "still", "wider", "wieder",
    };

    private static readonly HashSet<string> Definite = new(StringComparer.Ordinal) { "der", "die", "das" };
    private static readonly HashSet<string> Articles = new(StringComparer.Ordinal)
        { "der", "die", "das", "den", "dem", "des", "ein", "eine", "einen", "einem", "einer", "eines" };

    private const int LeastForASlip = 5;
    private const int LeastForAWrongLetter = 8;
    private const int Beginning = 3;
    private const int Ending = 2;

    public static bool Applies(string? language) => TargetLanguageScope.Matches(language, "German");

    /// <param name="others">Other German words the learner has: one of them is never taken for a slip.</param>
    public static FuzzyMatchResult Evaluate(string input, string expected, IEnumerable<string>? others = null)
    {
        var typed = Words(input);
        if (typed.Length == 0)
            return new();
        foreach (var entry in Entries(expected))
        {
            var wanted = Words(entry);
            if (wanted.Length == 0 || !Matches(typed, wanted, others))
                continue;
            var exact = Plain(input) == Plain(expected);
            return new() { IsCorrect = true, MatchType = exact ? "Exact" : "Fuzzy", CompleteForm = exact ? null : expected.Trim() };
        }
        return new();
    }

    /// <summary>The word without its article or "sich", as a dictionary lists it: "Hund" for "der Hund".</summary>
    internal static string WithoutArticle(string term)
    {
        var words = term.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return words.Length > 1 && (Definite.Contains(words[0].ToLowerInvariant()) || words[0].Equals("sich", StringComparison.OrdinalIgnoreCase))
            ? string.Join(' ', words[1..]) : term;
    }

    private static bool Matches(string[] typed, string[] wanted, IEnumerable<string>? others)
    {
        if (wanted.Length > 1 && Definite.Contains(wanted[0]))
        {
            if (typed.Length > 1 && Articles.Contains(typed[0]))
            {
                if (!Agrees(typed[0], wanted[0]))
                    return false;
                typed = typed[1..];
            }
            wanted = wanted[1..];
        }
        else if (wanted.Length > 1 && wanted[0] == "sich" && typed[0] != "sich")
            wanted = wanted[1..];
        if (typed.Length != wanted.Length)
            return false;
        var slips = 0;
        for (var i = 0; i < wanted.Length; i++)
            if (Fold(typed[i]) != Fold(wanted[i]) && (++slips > 1 || !IsSlip(typed[i], wanted[i])))
                return false;
        return slips == 0 || others?.Any(other => Entries(other).Any(entry =>
            Fold(WithoutArticle(string.Join(' ', Words(entry)))) == Fold(string.Join(' ', typed)))) != true;
    }

    // "ein Hund" does not say the gender but does not get it wrong either; "eine Hund" does.
    private static bool Agrees(string typed, string wanted) =>
        typed == wanted || typed == "ein" && wanted != "die" || typed == "eine" && wanted == "die";

    private static bool IsSlip(string typed, string wanted)
    {
        // Lost dots make another letter: schon and schön are two words.
        if (Undotted(typed) == Undotted(wanted))
            return false;
        var (a, b) = (Fold(typed), Fold(wanted));
        if (b.Length < LeastForASlip || Confusable.Contains(a) || Confusable.Contains(typed) || Math.Abs(a.Length - b.Length) > 1
            || a.Length < Ending || a[^Ending..] != b[^Ending..])
            return false;
        var at = 0;
        while (at < a.Length && at < b.Length && a[at] == b[at])
            at++;
        if (a.Length != b.Length)
        {
            var (shorter, longer) = a.Length < b.Length ? (a, b) : (b, a);
            // Fahrad for Fahrrad: one letter of a pair, wherever it is.
            return shorter[at..] == longer[(at + 1)..] && (at >= Beginning || at > 0 && longer[at] == longer[at - 1]);
        }
        if (at < Beginning)
            return false;
        if (at + 1 < a.Length && a[at] == b[at + 1] && a[at + 1] == b[at])
            return a[(at + 2)..] == b[(at + 2)..];
        return b.Length >= LeastForAWrongLetter && a[(at + 1)..] == b[(at + 1)..];
    }

    /// <summary>
    /// What an entry accepts: each side of a "/", where "der/die Angestellte" shares its noun, and
    /// only the word itself of "der Hund, die Hunde" or "gehen, ging, gegangen".
    /// </summary>
    private static IEnumerable<string> Entries(string expected)
    {
        expected = Parenthetical().Replace(expected.Split('~')[0], " ");
        var sides = expected.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var side in sides)
        {
            var parts = side.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length == 0)
                continue;
            var head = Words(parts[0]);
            var isList = parts.Length > 1 && (head.Length == 1 || head.Length == 2 && (Definite.Contains(head[0]) || head[0] == "sich"));
            var entry = isList ? parts[0] : side;
            yield return head.Length == 1 && Definite.Contains(head[0]) && sides.Length > 1 && Words(sides[^1]) is { Length: > 1 } last
                ? $"{head[0]} {string.Join(' ', last[1..])}" : entry;
        }
    }

    private static string[] Words(string text) => Plain(text).Split(' ', StringSplitOptions.RemoveEmptyEntries);

    private static string Plain(string text)
    {
        var plain = new StringBuilder(text.Length);
        foreach (var letter in Parenthetical().Replace(text.Normalize(NormalizationForm.FormC), " ").ToLowerInvariant())
            if (char.IsLetterOrDigit(letter))
                plain.Append(letter);
            else if (char.IsWhiteSpace(letter) && plain.Length > 0 && plain[^1] != ' ')
                plain.Append(' ');
        return plain.ToString().Trim();
    }

    // How German is written without its own letters: schoen, Strasse.
    private static string Fold(string word) =>
        word.Replace("ä", "ae").Replace("ö", "oe").Replace("ü", "ue").Replace("ß", "ss");

    private static string Undotted(string word) => word.Replace('ä', 'a').Replace('ö', 'o').Replace('ü', 'u').Replace("ß", "ss");

    [GeneratedRegex(@"\([^)]*\)")]
    private static partial Regex Parenthetical();
}
