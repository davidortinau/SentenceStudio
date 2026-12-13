using System.Reflection;

namespace SentenceStudio.Native.Android.Tests;

/// <summary>
/// The Compose evidence card must draw its words from NativeSamEvidenceText, not from the API's
/// English Label and Summary (issue 766). The head cannot be built here, so the call site is read.
/// </summary>
public sealed class AndroidSamEvidenceCardContractTests
{
    [Fact]
    public void SamEvidence_draws_the_card_from_the_localized_description()
    {
        var root = typeof(AndroidSamEvidenceCardContractTests).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "NativeAndroidHeadRoot").Value!;
        var source = File.ReadAllText(Path.Combine(root, "AndroidSliceShell.Sam.Compose.cs"));
        var from = source.IndexOf("private ComposableNode SamEvidence(", StringComparison.Ordinal);
        Assert.True(from >= 0, "SamEvidence was renamed or moved: update this test");
        var to = source.IndexOf("private ComposableNode SamLimitation(", from, StringComparison.Ordinal);
        Assert.True(to > from, "SamLimitation no longer follows SamEvidence: update this test");
        var card = source[from..to];

        Assert.Contains("NativeSamEvidenceText.Describe(evidence, Localize", card);
        Assert.DoesNotContain("evidence.Label", card);
        Assert.DoesNotContain("evidence.Summary", card);
        Assert.DoesNotContain("value.Label", card);
    }
}
