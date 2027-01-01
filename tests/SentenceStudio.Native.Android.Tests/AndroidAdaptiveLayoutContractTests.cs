using System.Reflection;

namespace SentenceStudio.Native.Android.Tests;

/// <summary>
/// Android tablet and foldable layouts (docs/parity-plan-2026-12.md, step 7) and Vocabulary on
/// wide screens. The Compose code needs the Android workload, so the drawing is read from
/// source; the window mapping and the shared rules are run as code.
/// </summary>
public sealed class AndroidAdaptiveLayoutContractTests
{
    [Fact]
    public void TheFoldIsReadFromWindowManager_InTheRootComposition()
    {
        var window = Source("AndroidSliceShell.Window.cs");
        Assert.Contains("composer.CollectWindowLayoutInfo(activity).Value", window);
        Assert.Contains("feature.JavaCast<IFoldingFeature>()", window);
        Assert.Contains("FoldingFeatureState.HalfOpened", window);
        Assert.Contains("FoldingFeatureOrientation.Vertical", window);
        var build = SourceSlice.Between(Source("AndroidSliceShell.Compose.cs"),
            "public ComposableNode Build(IComposer composer)", "if (photoViewer is not null)");
        // Before any early return, so the collector keeps its slot in every composition.
        Assert.Contains("CollectWindowFold(composer);", build);
        // No new package: WindowManager comes with the Compose package.
        Assert.DoesNotContain("Xamarin.AndroidX.Window", File.ReadAllText(Path.Combine(Root, "SentenceStudio.Native.Android.csproj")));
    }

    [Fact]
    public void WindowManagersFold_BecomesTheHeadNeutralPosture()
    {
        // Pixel 9 Pro Fold, unfolded (2076 x 2152 px, density 2.625), held as a book.
        var fold = new AndroidWindowPosture.Fold(HalfOpened: true, Vertical: true, 1037, 0, 1039, 2152);
        var posture = AndroidWindowPosture.From(791, 820, 791, fold, 2.625f);
        Assert.True(posture.IsBook);
        Assert.Equal(1037 / 2.625, posture.HingeBounds.Left, 3);
        Assert.Equal(2 / 2.625, posture.HingeBounds.Width, 3);
        Assert.Equal(NativeWindowWidthClass.Medium, posture.WidthClass);
        Assert.False(posture.IsPhone);

        var flat = AndroidWindowPosture.From(791, 820, 791, fold with { HalfOpened = false }, 2.625f);
        Assert.Equal(NativeFoldState.Flat, flat.Fold);
        Assert.False(flat.IsHalfOpen);
        var tabletop = AndroidWindowPosture.From(820, 791, 791, fold with { Vertical = false }, 2.625f);
        Assert.True(tabletop.IsTabletop);
        // A phone, or a folded foldable's outer screen: no fold in the window.
        var phone = AndroidWindowPosture.From(412, 915, 412, null, 2.625f);
        Assert.Equal(NativeFoldState.None, phone.Fold);
        Assert.True(phone.IsPhone);
    }

    [Fact]
    public void TheLibrarySplit_DrawsThePageBesideItsItem_AndKeepsTheTabBar()
    {
        var build = Source("AndroidSliceShell.Compose.cs");
        Assert.Contains("_ when IsLibrarySplitShown => RenderLibrarySplit(composer, page),", build);
        var split = Source("AndroidSliceShell.LibrarySplit.Compose.cs");
        Assert.Contains("NativeAdaptiveLayout.LibrarySplit(WindowPosture)", split);
        Assert.Contains("MorePage is MoreScreen.None or MoreScreen.Mountain or MoreScreen.Vocabulary or MoreScreen.Skills", split);
        foreach (var part in new[]
        {
            "list = VocabularyList(palette);", "detail = VocabularyDetail(palette);",
            "list = SkillsListPage(_skills, palette);", "detail = SkillsDetail(palette);",
            "list = ResourcesList(palette, formBeside: true);", "detail = ResourcesDetail(palette);",
            // While nothing is open the learner's mountain is beside the list, and Add Word over either.
            "adding ?? MountainPane(palette)", "adding ?? detail ?? LibraryPlaceholder(",
            "\"native.library.detail.placeholder\", \"Library_ChooseItem\"",
            "\"native.library.split\"", "\"native.library.split.list\"", "\"native.library.split.detail\"",
        })
            Assert.Contains(part, split);
        // iOS departure 74: an editor beside the list keeps the tab bar.
        var tabs = Source("AndroidSliceShell.Tabs.cs");
        Assert.Contains("private bool HasPageEditor => !IsLibrarySplitShown && (IsResourceFormOpen", tabs);
        // The page in its column is drawn for the column's width, not the window's.
        Assert.Contains("NativeAdaptiveLayout.VocabularyWide(LibraryPageWidthDp)", Source("AndroidSliceShell.Vocabulary.Compose.cs"));
        Assert.Contains("LibraryPageWidthDp < 768 ? 1", Source("AndroidSliceShell.Skills.Compose.cs"));
        // A resource row beside the form replaces it through the coordinator.
        Assert.Contains("Clickable(() => OpenResourceRow(resources, resource.Id))",
            Source("AndroidSliceShell.Resources.Compose.cs"));
        // Resources takes the Library list's place, so it has a way back to it.
        var resources = Source("AndroidSliceShell.Resources.Compose.cs");
        Assert.Contains("Modifier.TestTag(\"native.resources.back\")", resources);
        Assert.Contains("appBar.NavigationIcon = back;", resources);
        // Recent lookups is an icon, so the Vocabulary title fits a 380 dp column and a phone.
        var lookups = Source("AndroidSliceShell.Lookups.Compose.cs");
        Assert.Contains("new IconButton(() => UnderNewWord(OpenRecentLookups), enabled: enabled)", lookups);
        Assert.DoesNotContain("new TextButton(OpenRecentLookups", lookups);
    }

    [Fact]
    public void StudyInHalves_AndReadingAtTheHinge_SplitWhereTheHingeIs()
    {
        var dashboard = SourceSlice.Between(Source("AndroidSliceShell.Compose.cs"),
            "private ComposableNode RenderDashboard(", "private ComposableNode RenderNewLearner(");
        Assert.Contains("var halves = StudyHalves(appBar, viewport, top, palette);", dashboard);
        var halves = SourceSlice.Between(Source("AndroidSliceShell.StudyBoard.Compose.cs"),
            "private ComposableNode? StudyHalves(", "// ---- Header");
        Assert.Contains("NativeAdaptiveLayout.StudyInHalves(WindowPosture", halves);
        Assert.Contains("ContentFoldSplit() is not { } split", halves);
        Assert.Contains("StudyHeader(palette, firstWidth, cardsBelow: !book)", halves);
        Assert.Contains("StudyActivitiesCard(palette, Modifier.FillMaxWidth(), secondWidth)", halves);
        // Each half scrolls on its own.
        Assert.Contains("composer.Remember(() => new AndroidX.Compose.ScrollState())", halves);

        var reading = Source("AndroidSliceShell.Reading.Compose.cs");
        Assert.Contains("NativeAdaptiveLayout.ReadingSplitsAtHinge(WindowPosture)", reading);
        Assert.Contains("return ReadingFoldPanes(split, first, state, palette, sideScroll);", reading);
    }

    [Fact]
    public void Vocabulary_FiltersIsAnIcon_TheWidePageHasAColumnAndOneViewToggle()
    {
        var source = Source("AndroidSliceShell.Vocabulary.Compose.cs");
        var filters = SourceSlice.Between(source, "private ComposableNode VocabularyFiltersButton(",
            "private ComposableNode VocabularyViewToggle(");
        Assert.Contains("vocabulary.OpenPhoneFilters", filters);
        Assert.Contains("vocabulary.ToggleFilterPanel()", filters);
        Assert.Contains("semantics.Selected(shown)", filters);
        Assert.Contains("Resource.Drawable.ic_filter_list", filters);
        Assert.Contains("\"native.vocabulary.view.toggle\"", source);
        Assert.Contains("\"native.vocabulary.filters.panel\"", source);
        Assert.Contains("!state.FilterPanelHidden", source);
        // Sort is first in the column (applied at once) and in the phone sheet (applied by Apply).
        Assert.Contains("vocabulary.SetSort, palette)", source);
        Assert.Contains("state.SheetSortField, state.SheetSortDescending,\n            vocabulary.SetSheetSort, palette)", source);
        // The earlier wide controls and their IDs are gone (iOS replaced them too).
        foreach (var gone in new[] { "\"native.vocabulary.wide.controls\"", "\"native.vocabulary.view\"",
                     "\"native.vocabulary.wide.filters\"", "VocabularyWideControls" })
            Assert.DoesNotContain(gone, source);
    }

    private static string Root => typeof(AndroidAdaptiveLayoutContractTests).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(attribute => attribute.Key == "NativeAndroidHeadRoot").Value!;

    private static string Source(string name) => File.ReadAllText(Path.Combine(Root, name));
}
