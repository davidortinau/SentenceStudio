namespace SentenceStudio.Native.iOS.Tests;

/// <summary>
/// The Library place pages (Vocabulary, Resources, Skills) are the split view's content column on
/// an iPad, and the floating tab bar covers that column's bottom edge. A search field placed in
/// the bottom bar there could not be seen or tapped, so no search could be typed (issue 787).
/// Each page asks <c>SplitLayout.SearchPlacement</c> with the current width instead.
/// </summary>
public sealed class NativeLibrarySearchPlacementContractTests
{
    private static string HeadPath => Path.Combine(RepoRoot(), "src", "SentenceStudio.Native.iOS");

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AGENTS.md")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repo root not found.");
    }

    [Theory]
    [InlineData("Views/Library/VocabularyListComponent.cs", 1)]
    [InlineData("Views/Library/ResourcesListComponent.cs", 2)]
    [InlineData("Views/Library/SkillsComponents.cs", 1)]
    public void ALibraryPlacePageKeepsItsSearchClearOfTheTabBarBesideTheSidebar(string file, int searches)
    {
        var source = File.ReadAllText(Path.Combine(HeadPath, file));

        Assert.DoesNotContain("SearchPlacement = \"bottomBar\"", source);
        Assert.Equal(searches, CountOf(source,
            "SearchPlacement = SplitLayout.SearchPlacement(controller.IsRegularWidth)"));
    }

    [Fact]
    public void OnlyACompactWidthPutsTheSearchInTheBottomBar()
    {
        var source = File.ReadAllText(Path.Combine(HeadPath, "App/SplitLayout.cs"));

        Assert.Contains(
            "internal static string SearchPlacement(bool regular) => regular ? \"automatic\" : \"bottomBar\";",
            source);
    }

    private static int CountOf(string source, string value)
    {
        var count = 0;
        for (var at = source.IndexOf(value, StringComparison.Ordinal); at >= 0;
             at = source.IndexOf(value, at + value.Length, StringComparison.Ordinal))
            count++;
        return count;
    }
}
