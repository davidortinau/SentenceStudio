using System.Text;
using System.Text.RegularExpressions;
using SentenceStudio.Data;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Shared.Services;

/// <summary>
/// Grades a typed German word. <see cref="FuzzyMatcher"/> allows two wrong letters and any one of the
/// words, which in German accepts another word (sehen for gehen, schon for schön) and the wrong gender
/// (die Hund). Here a wrong article, a changed ending, a lost umlaut and another word are misses. A
/// missing article and a plain typing slip are right, and the full form is shown.
/// </summary>
public static partial class GermanAnswerMatcher
{
    // One letter of a pair away from another common word, so the slip cannot be told from the word. As folded.
    private static readonly HashSet<string> Confusable = new(StringComparer.Ordinal)
    {
        "beten", "betten", "fliesen", "fliessen", "hasen", "hassen", "kamen", "kaemen", "kaemmen", "lasen", "lassen", "ofen", "offen",
        "polen", "pollen", "rasen", "rassen", "raten", "ratte", "ratten", "reisen", "reissen", "schafe", "schafen", "schaffe", "schaffen",
        "schal", "schall", "still", "wesen", "wessen", "weise", "weisse", "weisen", "weissen",
    };

    private static readonly HashSet<string> Definite = new(StringComparer.Ordinal) { "der", "die", "das" };
    private static readonly HashSet<string> Articles = new(StringComparer.Ordinal)
        { "der", "die", "das", "den", "dem", "des", "ein", "eine", "einen", "einem", "einer", "eines" };

    private const int LeastForASlip = 5;
    private const int Beginning = 3;
    private const int Ending = 2;

    public static bool Applies(string? language) => TargetLanguageScope.Matches(language, "German");

    /// <param name="others">Other German words the learner has: one of them is never taken for a slip.</param>
    public static FuzzyMatchResult Evaluate(string input, string expected, IEnumerable<string>? others = null)
    {
        var typed = Words(input);
        if (typed.Length == 0)
            return new();
        if (Plain(input) == Plain(expected))
            return new() { IsCorrect = true, MatchType = "Exact" };
        var rest = others?.ToArray() ?? [];
        // "der Hund" for a word saved as "Hund" has nothing left out.
        return Entries(expected).Any(entry => Matches(typed, Words(entry), rest, again: false))
            ? new() { IsCorrect = true, MatchType = "Fuzzy", CompleteForm = Plain(input).EndsWith(' ' + Plain(expected), StringComparison.Ordinal) ? null : expected.Trim() }
            : new();
    }

    /// <summary>
    /// Whether a missed word is now written right: with its article, which may be what was missed, and
    /// without a slip. Any of the forms the entry lists will do, and so will "schoen" for schön.
    /// </summary>
    public static bool IsWrittenRight(string input, string expected) =>
        Plain(input) == Plain(expected) || Words(input) is { Length: > 0 } typed && Entries(expected).Any(entry => Matches(typed, Words(entry), [], again: true));

    /// <summary>The word without its article or "sich", as a dictionary lists it: "Hund" for "der Hund".</summary>
    internal static string WithoutArticle(string term)
    {
        var words = term.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return words.Length > 1 && (Definite.Contains(words[0].ToLowerInvariant()) || words[0].Equals("sich", StringComparison.OrdinalIgnoreCase))
            ? string.Join(' ', words[1..]) : term;
    }

    private static bool Matches(string[] typed, string[] wanted, string[] others, bool again)
    {
        if (wanted.Length == 0)
            return false;
        if (wanted.Length > 1 && Definite.Contains(wanted[0]))
        {
            var hasArticle = typed.Length > 1 && Articles.Contains(typed[0]);
            if (again ? typed[0] != wanted[0] : hasArticle && !Agrees(typed[0], wanted[0]))
                return false;
            (typed, wanted) = (hasArticle ? typed[1..] : typed, wanted[1..]);
        }
        else if (wanted.Length > 1 && wanted[0] == "sich")
            wanted = !again && typed[0] != "sich" ? wanted[1..] : wanted;
        // Saved without its article, the word does not say which one is right.
        else if (typed.Length == wanted.Length + 1 && (Articles.Contains(typed[0]) || typed[0] == "sich"))
            typed = typed[1..];
        if (typed.Length != wanted.Length)
            return false;
        var slips = 0;
        for (var i = 0; i < wanted.Length; i++)
            if (Fold(typed[i]) != Fold(wanted[i]) && (again || ++slips > 1 || !IsSlip(typed[i], wanted[i])))
                return false;
        // Masse is not a way to write Maße for someone who has both.
        var word = string.Join(' ', typed);
        return word == string.Join(' ', wanted) || !others.SelectMany(Entries).Select(entry => WithoutArticle(string.Join(' ', Words(entry))))
            .Any(other => slips > 0 ? Fold(other) == Fold(word) : other == word);
    }

    // "ein Hund" does not say the gender but does not get it wrong either; "eine Hund" does.
    private static bool Agrees(string typed, string wanted) =>
        typed == wanted || typed == "ein" && wanted != "die" || typed == "eine" && wanted == "die";

    /// <summary>
    /// One letter of a pair (Fahrad for Fahrrad) or two neighbours swapped. Any other wrong letter makes
    /// too many other words: verlieben for verlieren, Kirche for Kirsche, machten for machen.
    /// </summary>
    private static bool IsSlip(string typed, string wanted)
    {
        var (a, b) = (Fold(typed), Fold(wanted));
        // Lost dots make another letter (schon, schön), and the ending is grammar.
        if (Undotted(typed) == Undotted(wanted) || b.Length < LeastForASlip || a.Length < LeastForASlip - 1 || Confusable.Contains(a) || a[^Ending..] != b[^Ending..])
            return false;
        var at = 0;
        while (at < a.Length && at < b.Length && a[at] == b[at])
            at++;
        if (a.Length == b.Length)
            return at >= Beginning && at + 1 < a.Length && a[at] == b[at + 1] && a[at + 1] == b[at] && a[(at + 2)..] == b[(at + 2)..];
        var (shorter, longer) = a.Length < b.Length ? (a, b) : (b, a);
        return longer.Length - shorter.Length == 1 && at > 0 && longer[at] == longer[at - 1] && shorter[at..] == longer[(at + 1)..];
    }

    /// <summary>
    /// What an entry accepts: each side of a "/", where "der/die Angestellte" shares its noun, and each
    /// part of "Samstag, Sonnabend"; but only the word itself of "der Hund, die Hunde" or "gehen, ging, gegangen".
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
            if (head.Length == 1 && Definite.Contains(head[0]) && sides.Length > 1 && Words(sides[^1]) is { Length: > 1 } last)
                yield return $"{head[0]} {string.Join(' ', last[1..])}";
            else if (parts.Length == 1 || head.Length != 1 && !(head.Length == 2 && (Definite.Contains(head[0]) || head[0] == "sich")))
                yield return side;
            else if (AreForms(parts))
                yield return parts[0];
            else
                foreach (var part in parts)
                    yield return part;
        }
    }

    /// <summary>Whether what follows the word are its own forms: "-e", "die Hunde", "ging, gegangen".</summary>
    private static bool AreForms(string[] parts)
    {
        static string Start(string part) => Undotted(WithoutArticle(string.Join(' ', Words(part)))) is var word && word.Length > 3 ? word[..3] : word;
        var start = Start(parts[0]);
        return parts[1..].All(part => part[0] is '-' or '–' || Start(part) == start)
            || parts.Length > 2 && Words(parts[0])[^1].EndsWith('n') && Words(parts[^1]) is { Length: > 0 } participle && participle[^1].Contains("ge", StringComparison.Ordinal);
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
