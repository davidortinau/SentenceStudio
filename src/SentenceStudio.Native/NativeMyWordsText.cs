using System.Globalization;

namespace SentenceStudio.Native;

/// <summary>The texts that name a My Words list (<see cref="SentenceStudio.Services.MyWords"/>) by its title.</summary>
internal static class NativeMyWordsText
{
    internal const string WordLastResource = "MyWords_WordLastResource";

    internal const string DeleteRefused = "MyWords_DeleteRefused";

    /// <summary>The key's text, with the list's title where the text has a place for it.</summary>
    internal static string Of(Func<string, string> text, string key, string? listTitle) =>
        key.StartsWith("MyWords_", StringComparison.Ordinal)
            ? string.Format(CultureInfo.CurrentCulture, text(key), listTitle)
            : text(key);
}
