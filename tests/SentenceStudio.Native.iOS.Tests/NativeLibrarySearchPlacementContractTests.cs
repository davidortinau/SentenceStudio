namespace SentenceStudio.Native.iOS.Tests;

/// <summary>
/// The Library place pages (Vocabulary, Resources, Skills) keep their system search field in the
/// bottom bar at every width (source BrowserPage.SingleColumn). Beside the iPad sidebar the
/// system's automatic placement is the navigation-bar drawer at the top of the list, which
/// scrolls away with the rows, so the field was out of reach once the learner scrolled
/// (issue 798, after issue 787 moved it there).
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
    public void ALibraryPlacePageKeepsItsSearchInTheBottomBarAtEveryWidth(string file, int searches)
    {
        var source = File.ReadAllText(Path.Combine(HeadPath, file));

        Assert.Equal(searches, CountOf(source, "SearchPlacement ="));
        Assert.Equal(searches, CountOf(source, "SearchPlacement = \"bottomBar\","));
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
