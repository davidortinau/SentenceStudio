using AndroidX.Compose;
using AndroidX.Compose.Runtime;

namespace SentenceStudio.Native.Android;

/// <summary>
/// The Library as a list-detail split view on a wide window (iOS SplitLayout, departures 72-75):
/// on a tablet or an unfolded foldable from 678 dp, the Library list sits beside the learner's
/// mountain while nothing is open; once Resources, Vocabulary or Skills is open, its page
/// takes the list column (380 dp, down to 300) and the open resource, word or skill fills the
/// rest, or "Choose an item to see it here" while none is. An editor beside the list keeps the
/// tab bar. Back closes the editor first, then the page, as on a phone. A foldable held as a book
/// splits at its hinge. Import Content, YouTube import and Minimal Pairs stay full width (iOS
/// opens them in the detail column alone).
/// </summary>
internal sealed partial class AndroidSliceShell
{
    /// <summary>The Library is drawn as a split view at this window size (not on a phone).</summary>
    private bool IsLibrarySplit => _tab == ShellTab.Library && NativeAdaptiveLayout.LibrarySplit(WindowPosture);

    /// <summary>The split view draws the current Library screen: its root, or Resources, Vocabulary or Skills.</summary>
    private bool IsLibrarySplitShown => IsLibrarySplit && Destination switch
    {
        NativeDestination.Dashboard or NativeDestination.TodaysPlan =>
            MorePage is MoreScreen.None or MoreScreen.Mountain or MoreScreen.Vocabulary or MoreScreen.Skills,
        NativeDestination.Resources => !IsMoreScreenOpen,
        _ => false,
    };

    /// <summary>The width the open place's page is drawn at: its column in the split view, else the window.</summary>
    private int LibraryPageWidthDp => IsLibrarySplitShown && (IsMoreScreenOpen || Destination == NativeDestination.Resources)
        ? (int)LibraryColumns().Content : WindowWidthDp;

    /// <summary>The list column's width and the room the hinge takes after it (none but on a foldable held as a book).</summary>
    private (double Content, double Gap) LibraryColumns()
    {
        var window = WindowPosture;
        if (window.IsBook && ContentFoldSplit() is { } split)
            return (split.FirstDp, split.GapDp);
        return (NativeAdaptiveLayout.LibraryContentWidth(window), 0);
    }

    /// <summary>The Library's own list: as wide as it needs, or up to the hinge of a foldable held as a book.</summary>
    private (double Width, double Gap) LibraryListColumn() =>
        WindowPosture.IsBook && ContentFoldSplit() is { } split ? (split.FirstDp, split.GapDp) : (NativeAdaptiveLayout.LibrarySidebarWidth, 0);

    private ComposableNode RenderLibrarySplit(IComposer composer, AndroidVisualPalette palette)
    {
        // Add Word is over the item, or over the mountain.
        var adding = IsLevelsShown ? LevelsPage(_levels!, palette) : IsNewWordShown ? VocabularyWordPage(NewWord!, palette) : null;
        if (Destination is NativeDestination.Dashboard or NativeDestination.TodaysPlan && MorePage is MoreScreen.None or MoreScreen.Mountain)
        {
            var (width, hinge) = LibraryListColumn();
            return WithMoreToast(composer, LibrarySplitRow(width, hinge, RenderLibrary(palette), adding ?? MountainPane(palette), palette));
        }
        ComposableNode list;
        ComposableNode? detail;
        switch (MorePage)
        {
            case MoreScreen.Vocabulary:
                list = VocabularyList(palette);
                detail = VocabularyDetail(palette);
                break;
            case MoreScreen.Skills:
                list = SkillsListPage(_skills, palette);
                detail = SkillsDetail(palette);
                break;
            default:
                list = ResourcesList(palette, formBeside: true);
                detail = ResourcesDetail(palette);
                break;
        }
        var (content, gap) = LibraryColumns();
        var row = LibrarySplitRow(content, gap, list,
            adding ?? detail ?? LibraryPlaceholder("native.library.detail.placeholder", "Library_ChooseItem", palette),
            palette);
        return WithMoreToast(composer, row);
    }

    private static ComposableNode LibrarySplitRow(double listWidth, double gap, ComposableNode list,
        ComposableNode detail, AndroidVisualPalette palette)
    {
        var row = new Row
        {
            Modifier.FillMaxSize().TestTag("native.library.split"),
            new Box { Modifier.Width((int)Math.Round(listWidth)).FillMaxHeight().TestTag("native.library.split.list"), list },
        };
        // A book-held foldable's hinge is the divider; elsewhere a line.
        if (gap >= 1)
            row.Add(new Spacer(Modifier.Width((int)Math.Round(gap)).FillMaxHeight()));
        else
            row.Add(new VerticalDivider { Color = palette.Border });
        row.Add(new Box { Modifier.Weight(1f).FillMaxHeight().TestTag("native.library.split.detail"), detail });
        return row;
    }

    private ComposableNode LibraryPlaceholder(string id, string key, AndroidVisualPalette palette)
    {
        var text = Body(Localize(key), palette, secondary: true,
            modifier: Modifier.Align(Alignment.Center).Padding(AndroidVisualTheme.PagePadding));
        text.Align = TextAlign.Center;
        return new Box
        {
            Modifier.FillMaxSize().TestTag(id),
            text,
        };
    }

    /// <summary>
    /// A resource row. Beside an open form (the split view) it replaces that form, so the list
    /// stays when the next one closes, rather than returning to where the first was opened from.
    /// </summary>
    private void OpenResourceRow(AndroidResourcesCoordinator resources, string id)
    {
        if (IsLibrarySplitShown && resources.IsFormOpen && !resources.IsNavigationBlocked)
        {
            _resourceFormFromDashboard = false;
            _resourceFormReturn = NativeDestination.Dashboard;
        }
        resources.Open(id);
    }
}
