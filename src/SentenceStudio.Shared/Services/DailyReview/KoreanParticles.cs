using System.Text.RegularExpressions;

namespace SentenceStudio.Services.DailyReview;

/// <summary>
/// Settles the particles a Korean text leaves open for a word put into it: 잊다을(를) becomes 잊다를.
/// After anything but a Hangul syllable the text keeps both, since how it is read is not known.
/// </summary>
internal static partial class KoreanParticles
{
    private const int Finals = 28, Rieul = 8;

    public static string Settle(string text) => !text.Contains('(', StringComparison.Ordinal) ? text
        : Open().Replace(text, match =>
        {
            var last = match.Groups["last"].Value;
            var final = (last[0] - '가') % Finals;
            return last + match.Groups["open"].Value switch
            {
                "을(를)" => final > 0 ? "을" : "를",
                "은(는)" => final > 0 ? "은" : "는",
                "이(가)" => final > 0 ? "이" : "가",
                "(이)라고" => final > 0 ? "이라고" : "라고",
                "(이)에요" => final > 0 ? "이에요" : "예요",
                var by => final > 0 && final != Rieul ? "으로" : by == "(으)로" ? "로" : by,
            };
        });

    [GeneratedRegex("(?<last>[가-힣])(?<open>을\\(를\\)|은\\(는\\)|이\\(가\\)|\\(이\\)라고|\\(이\\)에요|\\(으\\)로)")]
    private static partial Regex Open();
}
