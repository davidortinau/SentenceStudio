using System.Reflection;

namespace SentenceStudio.Native.Android.Tests;

/// <summary>
/// Import Content and YouTube Import carry the iOS automation IDs (docs/native-review-backlog.md,
/// "Import automation IDs" and "YouTube Import review leftovers"): the card IDs iOS dropped with
/// its Form are gone, the target choice is one "target.mode" control, warnings are numbered, and
/// the YouTube tabs are one "tabs" control. This reads the source of both heads.
/// </summary>
public sealed class AndroidImportAutomationIdsContractTests
{
    [Theory]
    [InlineData("native.import.content.source")]
    [InlineData("native.import.content.format")]
    [InlineData("native.import.content.preview.card")]
    [InlineData("native.import.content.target")]
    [InlineData("native.import.content.target.new")]
    [InlineData("native.import.content.target.existing")]
    [InlineData("native.import.content.dedup")]
    [InlineData("native.import.content.stats")]
    [InlineData("native.import.content.warnings")]
    public void TheImportIdsIosDroppedAreGone(string id)
    {
        Assert.DoesNotContain($"\"{id}\"", Android("AndroidSliceShell.ImportContent.Compose.cs"));
        Assert.DoesNotContain($"\"{id[Prefix.Length..]}\"", Ios("ImportContentComponent.cs"));
    }

    [Theory]
    [InlineData(".target.mode")]
    [InlineData(".results")]
    [InlineData(".chooser")]
    [InlineData(".harvest")]
    public void TheImportControlsHaveTheIosIds(string suffix)
    {
        Assert.Contains($"\"{Prefix}{suffix}", Android("AndroidSliceShell.ImportContent.Compose.cs"));
        Assert.Contains($"Prefix + \"{suffix}\"", Ios("ImportContentComponent.cs"));
    }

    [Fact]
    public void EachImportWarningIsNumberedAsOnIos()
    {
        Assert.Contains("$\"native.import.content.warning.{index}\"", Android("AndroidSliceShell.ImportContent.Compose.cs"));
        Assert.Contains("$\"{Prefix}.warning.{index}\"", Ios("ImportContentComponent.cs"));
    }

    [Fact]
    public void TheYouTubeTabsAreOneControlAsOnIos()
    {
        var android = Android("AndroidSliceShell.YouTubeImport.Compose.cs");
        Assert.Contains("TestTag(\"native.import.youtube.tabs\")", android);
        Assert.Contains("$\"native.import.youtube.tabs.{id}\"", android);
        Assert.DoesNotContain("native.import.youtube.tab.", android);
        Assert.Contains("new(Prefix + \".tabs\")", Ios("YouTubeImportComponent.cs"));
    }

    private const string Prefix = "native.import.content";

    private static string Android(string name) => File.ReadAllText(Path.Combine(Root, name));

    private static string Ios(string name) =>
        File.ReadAllText(Path.Combine(Root, "..", "SentenceStudio.Native.iOS", "Views", "Library", name));

    private static string Root => typeof(AndroidImportAutomationIdsContractTests).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(attribute => attribute.Key == "NativeAndroidHeadRoot").Value!;
}
