namespace SentenceStudio.WebUI.Shared.Activities;

/// <summary>
/// Text that takes the room of another one without saying it, for keeping a place before there is an answer: the page
/// must not hold the answer, or tell how long it is.
/// </summary>
internal static class KeptRoom
{
    /// <summary>The longest of them, in letters that only stand for it.</summary>
    public static string Longest(IEnumerable<string> texts) =>
        string.Concat((texts.MaxBy(Width) ?? string.Empty).Select(letter => char.IsWhiteSpace(letter) ? letter : IsWide(letter) ? '가' : 'n'));

    private static int Width(string text) => text.Sum(letter => IsWide(letter) ? 2 : 1);

    // Hangul, kana and Chinese characters.
    private static bool IsWide(char letter) => letter is >= '\u1100' and <= '\u11FF' or >= '\u2E80' and <= '\uD7FF' or >= '\uF900' and <= '\uFAFF';
}
