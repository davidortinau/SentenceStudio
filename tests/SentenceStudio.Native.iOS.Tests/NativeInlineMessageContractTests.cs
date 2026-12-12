using System.Runtime.CompilerServices;

namespace SentenceStudio.Native.iOS.Tests;

/// <summary>
/// Source contracts for messages that stay on a screen and for the app's log (Captain,
/// 2026-11-30: "I want a better looking design for any inline messages ... surely it's not
/// just red text", and "make sure you have appropriate logging for this error that we
/// missed").
/// </summary>
public sealed class NativeInlineMessageContractTests
{
    /// <summary>
    /// The only places that still draw red text, and why each is not a message block: a count
    /// or a mark beside its number, the line under one password field, one row's own reason,
    /// and Sam's cards (which have their own failure presentation, issue 249).
    /// </summary>
    private static readonly string[] RedTextAllowed =
    [
        "Styling/SourceUiStyle.cs",
        "Features/Authentication/AccountViews.cs",
        "Features/Import/ImportContentView.cs",
        "Features/Sam/SamView.cs",
        "Features/Activities/VocabularyMatchingCompleteView.cs",
        "Features/Activities/MinimalPairsScreen.cs",
        "Features/Activities/FlashcardScreen.cs",
        "Features/Activities/ConversationScreen.cs",
        "Features/Activities/ClozeScreen.cs",
    ];

    [Fact]
    public void AFailureOnAScreenIsTheMessageBlockAndNeverPlainRedText()
    {
        var offenders = Directory.EnumerateFiles(HeadPath, "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains("/obj/", StringComparison.Ordinal)
                && !path.Contains("/bin/", StringComparison.Ordinal))
            .Where(path => File.ReadAllText(path).Contains("SourceTextTone.Danger", StringComparison.Ordinal))
            .Select(path => Path.GetRelativePath(HeadPath, path).Replace('\\', '/'))
            .Except(RedTextAllowed)
            .Order()
            .ToArray();
        Assert.True(offenders.Length == 0,
            "Draw a failure with style.InlineMessage (or EmptyOrError), not red text: "
            + string.Join(", ", offenders));
    }

    private static string Source(string relative) => File.ReadAllText(Path.Combine(HeadPath, relative));

    private static string HeadPath => Path.GetFullPath(Path.Combine(
        Path.GetDirectoryName(CurrentFile())!, "../../src/SentenceStudio.Native.iOS"));

    private static string CurrentFile([CallerFilePath] string path = "") => path;
}
