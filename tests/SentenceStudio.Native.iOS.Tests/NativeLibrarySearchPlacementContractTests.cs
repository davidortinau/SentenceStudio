namespace SentenceStudio.Native.iOS.Tests;

/// <summary>
/// The Library place pages (Vocabulary, Resources, Skills) keep their system search field in the
/// bottom bar (source BrowserPage.SingleColumn), but where a phone has its tab bar there. Beside the iPad sidebar the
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
    public void ALibraryPlacePageTakesTheSharedSearchPlacement(string file, int searches)
    {
        var source = File.ReadAllText(Path.Combine(HeadPath, file));

        Assert.Equal(searches, CountOf(source, "SearchPlacement ="));
        Assert.Equal(searches, CountOf(source, "SearchPlacement = controller.LibrarySearchPlacement,"));
    }

    [Theory]
    [InlineData(false, false, "bottomBar")]   // an iPad has its tab bar at the top
    [InlineData(true, true, "bottomBar")]     // a Duo, closed or open on its side
    [InlineData(true, false, "")]             // any other phone, and a Duo open and upright
    public void SearchIsInTheBottomBar_UnlessTheTabBarIsThere(bool isPhone, bool tabBarAtSide, string expected) =>
        Assert.Equal(expected, SentenceStudio.Native.iOS.App.SplitLayout.SearchPlacement(isPhone, tabBarAtSide));

    [Theory]
    [InlineData(0, 111, true)]    // a Duo
    [InlineData(0, 0, false)]     // a phone held upright, and a Duo open and upright
    [InlineData(62, 62, false)]   // a phone on its side
    public void AStripAtOneSide_IsWhereADuoHasItsBars(double leading, double trailing, bool expected) =>
        Assert.Equal(expected, SentenceStudio.Native.iOS.App.SplitLayout.ControlsAtSide(leading, trailing));

    [Theory]
    [InlineData(true, "all")]
    [InlineData(false, "detailOnly")]
    public void AnOpenedDuo_HasTheListBesideThePage_OrBehindItsButton(bool onItsSide, string expected) =>
        Assert.Equal(expected, SentenceStudio.Native.iOS.App.SplitLayout.ListBesidePage(onItsSide));

    private static int CountOf(string source, string value)
    {
        var count = 0;
        for (var at = source.IndexOf(value, StringComparison.Ordinal); at >= 0;
             at = source.IndexOf(value, at + value.Length, StringComparison.Ordinal))
            count++;
        return count;
    }
}
