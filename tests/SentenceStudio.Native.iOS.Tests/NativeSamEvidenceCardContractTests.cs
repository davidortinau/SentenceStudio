using System.Runtime.CompilerServices;

namespace SentenceStudio.Native.iOS.Tests;

/// <summary>
/// The SwiftUI evidence card must draw its words from NativeSamEvidenceText, not from the API's
/// English Label and Summary (issue 766). The head cannot be built here, so the call site is read.
/// </summary>
public sealed class NativeSamEvidenceCardContractTests
{
    [Fact]
    public void Evidence_draws_the_card_from_the_localized_description()
    {
        var path = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(CurrentFile())!,
            "../../src/SentenceStudio.Native.iOS/Views/Sam/SamComponent.cs"));
        var card = SourceSlice.FromTo(File.ReadAllText(path),
            "private static Surface Evidence(", "private static string FormatValue(");

        Assert.Contains("NativeSamEvidenceText.Describe(evidence, Text", card);
        Assert.DoesNotContain("evidence.Label", card);
        Assert.DoesNotContain("evidence.Summary", card);
        Assert.DoesNotContain("value.Label", card);
    }

    private static string CurrentFile([CallerFilePath] string path = "") => path;
}
