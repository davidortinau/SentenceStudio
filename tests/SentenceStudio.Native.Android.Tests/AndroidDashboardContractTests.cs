using System.Reflection;
using System.Text.RegularExpressions;

namespace SentenceStudio.Native.Android.Tests;

public sealed class AndroidDashboardContractTests
{
    [Fact]
    public void DashboardHasFixedNativeBarAndOnlyRealMenuActions()
    {
        var visual = Source("AndroidSliceShell.Visual.cs");
        var compose = Source("AndroidSliceShell.Compose.cs");
        var shell = Source("AndroidSliceShell.cs");

        Assert.Contains("new TopAppBar", visual);
        // Study's header has History and Regenerate (no More menu, no Refresh: the Captain moved
        // the forced sync to Settings' Sync now); Sign out is the Settings tab's last row.
        var header = SourceSlice.From(visual, "private ComposableNode DashboardAppBar(");
        header = SourceSlice.Until(header, "\n    }\n");
        Assert.DoesNotContain("PopupMenu(", header);
        Assert.True(header.IndexOf("\"native.study.history\"", StringComparison.Ordinal)
            < header.IndexOf("\"native.dashboard.regenerate\"", StringComparison.Ordinal));
        Assert.DoesNotContain("native.dashboard.refresh", visual);
        Assert.DoesNotContain("Common_Refresh", header);
        Assert.Contains("RegeneratePlan,", header);
        Assert.Contains("new OutlinedButton(SignOut,", Source("AndroidSliceShell.Tabs.Compose.cs"));
        Assert.Contains("_dashboard.RegenerateAsync(cancellationToken)", shell);
        Assert.Contains("await _dashboard.GenerateAsync(cancellationToken);", shell);
        Assert.Contains("_auth.SignOutAsync(cancellationToken)", shell);
        Assert.Contains("page.Add(appBar);\n            page.Add(viewport);", compose);
        Assert.Contains(".VerticalScroll(_dashboardScroll)", compose);
        // The Study board replaced the two modes, Today's Insight, the plan cards and the
        // statistics (Study redesign, as on iOS and the web).
        Assert.Contains("AddStudyBoard(viewport, palette);", compose);
        foreach (var gone in new[] { "SelectedPlanMode()", "AddLearningProgress(", "StudyInsight(",
                     "RenderPlanCard(", "Dashboard_ChooseMyOwn", "native.dashboard.mode." })
            Assert.DoesNotContain(gone, compose);
        Assert.False(File.Exists(Path.Combine(Root, "AndroidSliceShell.Dashboard.Progress.Compose.cs")));
        Assert.False(File.Exists(Path.Combine(Root, "AndroidSliceShell.Dashboard.Insight.Compose.cs")));
        Assert.Contains("_preview && Destination is not (NativeDestination.Dashboard",
            compose);
        Assert.Contains("viewport.Add(StatusAlert(\"Debug preview - isolated sample",
            compose);
        Assert.Contains("viewport.Add(StatusAlert(Error.Value, palette, error: true",
            compose);
        Assert.DoesNotContain("BottomNavigation", compose);
    }

    [Fact]
    public void SelfStudyChoosersPersistOnlyForTheAuthenticatedOwner()
    {
        var composition = Source("AndroidSliceShell.Compose.cs");
        var board = Source("AndroidSliceShell.StudyBoard.Compose.cs");
        var controls = Source("AndroidSliceShell.Dashboard.Compose.cs");
        var selection = Source("AndroidSliceShell.Dashboard.cs");

        Assert.Contains("HasDashboardOwner(Auth.UserId)", selection);
        Assert.Contains("_dashboard.SelectChooseOwn(", selection);
        // The Self study card's word counts follow the choice.
        Assert.Equal(2, Regex.Matches(selection,
            @"await _dashboard\.RefreshResourceStatsAsync\(cancellationToken\);").Count);
        Assert.DoesNotContain("SelectDashboardMode", selection);
        Assert.DoesNotContain("SetChooseOwnExpanded", selection);
        Assert.Contains("private readonly MutableState<int> _chooseSelector",
            controls);
        Assert.Contains("if (_chooseSelector.Value != (int)ChooseSelector.None && CanChooseSelfStudy)",
            composition);
        Assert.Contains("!_preview && HasDashboardOwner(Auth.UserId) && Dashboard.ChooseOwn is not null", board);
        Assert.Contains("ChooseSelector.Resources, palette)", board);
        Assert.Contains("ChooseSelector.Skills, palette)", board);
        Assert.Contains("_chooseSelector.Value = (int)chooser", board);
        Assert.Contains("new LazyColumn<NativeChooseOwnOption>", controls);
        Assert.DoesNotContain("RenderChooseOwn(", controls);
        Assert.DoesNotContain("OpenQuiz(", controls);
    }

    [Fact]
    public void ConfirmedNewLearnerOffersStarterAndAddThroughTheSharedResourcePath()
    {
        var compose = Source("AndroidSliceShell.Compose.cs");
        var visual = Source("AndroidSliceShell.Visual.cs");
        var start = compose.IndexOf("if (!_preview && state.IsNewUser)",
            StringComparison.Ordinal);
        var modes = compose.IndexOf("AddStudyBoard(viewport, palette);",
            start, StringComparison.Ordinal);
        Assert.True(start >= 0 && modes > start);
        Assert.Contains("viewport.Add(RenderNewLearner(palette))",
            compose[start..modes]);
        Assert.Contains("return new Column", compose[start..modes]);
        var welcome = SourceSlice.Between(compose,
            "private ComposableNode RenderNewLearner(",
            "private ComposableNode RenderQuiz(");
        // The title and the description name the language when it is one with nothing in it yet.
        Assert.Contains("NativeStudyStart.Title(state, Localize)", welcome);
        Assert.Contains("NativeStudyStart.Description(state, Localize)", welcome);
        Assert.Contains("Dashboard_QuickStart", welcome);
        Assert.Contains("Dashboard_CreateYourOwn", welcome);
        Assert.Contains("native.dashboard.newuser.starter", welcome);
        Assert.Contains("native.dashboard.newuser.add", welcome);
        Assert.Contains("CreateDashboardStarter", welcome);
        Assert.Contains("OpenResourceAddFromDashboard", welcome);
        Assert.DoesNotContain("CreateStarterAsync", welcome);
        var wiring = Source("AndroidSliceShell.Resources.cs");
        Assert.Contains(".CreateStarterAsync(cancellationToken)", wiring);
        Assert.Contains("HasDashboardOwner(owner)", wiring);
        Assert.Contains("Localize(NativeStudyStart.PageTitleKey(Dashboard))", visual);
        Assert.Contains("if (!Dashboard.IsNewUser || _preview)", visual);
    }

    [Fact]
    public void StaleSelfStudyChoiceKeepsTheCardButDisablesTheChoosersUntilRetry()
    {
        var board = Source("AndroidSliceShell.StudyBoard.Compose.cs");
        var controls = Source("AndroidSliceShell.Dashboard.Compose.cs");
        var commands = Source("AndroidSliceShell.Dashboard.cs");
        var expanded = SourceSlice.Between(board, "private ComposableNode SelfStudyExpanded(",
            "private ComposableNode SelfStudyRow(");
        Assert.Contains("if (choice.ErrorKey is { } error)", expanded);
        Assert.Contains("StatusAlert(Localize(error), palette, error: true, automationId: key + \".error\")", expanded);
        Assert.Contains("key + \".retry\", RetryChooseOwn", expanded);
        Assert.Contains("var enabled = StudyCommandsEnabled && Dashboard.ChooseOwn is { ErrorKey: null };", board);
        Assert.Contains("enabled: Dashboard.ChooseOwn is { ErrorKey: null }", controls);
        Assert.Contains("Dashboard.ChooseOwn is not { ErrorKey: null } selection", commands);
        Assert.Contains("await dashboard.LoadChooseOwnAsync(cancellationToken);",
            Source("AndroidSliceShell.StudyBoard.cs"));
    }

    [Fact]
    public void ThemeColoursComeFromTheSharedWebTable()
    {
        var compose = Source("AndroidSliceShell.Compose.cs");
        // Palette roles live in AndroidThemeTokens.cs since Settings themes (W2).
        var theme = Source("AndroidVisualTheme.cs") + Source("AndroidThemeTokens.cs");
        Assert.Contains("MaterialTheme.IsSystemInDarkTheme(composer)", compose);
        // Theme colours come from the shared web table for the selected mode (decision 8b).
        Assert.Contains("NativeThemeColorTable.For(id, dark)", theme);
        Assert.Contains("darkSurface ? \"#FFD77A\" : \"#855900\"", theme);
        Assert.Contains("Color.FromHex(tokens.WarningText)", theme);
    }

    [Fact]
    public void DashboardIconsSupplyModifiersRequiredByTheComposeImageVectorBridge()
    {
        var sources = Source("AndroidSliceShell.Compose.cs")
            + Source("AndroidSliceShell.Visual.cs");
        var icons = Regex.Matches(sources, @"new Icon\(").Count;
        Assert.True(icons >= 3);
        Assert.Equal(icons, Regex.Matches(sources,
            @"new Icon\((?:(?!new Icon\().)*?\)\s*\{\s*Modifier\s*=\s*Modifier\.Size\(",
            RegexOptions.Singleline).Count);
    }

    [Fact]
    public void VocabularyMatchingBoardFillsHeightAndKeepsHiddenSlots()
    {
        var matching = Source("AndroidSliceShell.Matching.Compose.cs");
        // The Ready board is not scrolled, so weighted rows share the height.
        Assert.Contains("if (!board)\n            viewportModifier = viewportModifier.VerticalScroll(_quizScroll);",
            matching);
        Assert.Contains("Modifier.WidthIn(max: 1100).FillMaxWidth().Weight(1f)", matching);
        Assert.Contains("Modifier.FillMaxWidth().Weight(1f),", matching);
        // Hidden native tiles and short-row fillers keep a full tile slot.
        Assert.Contains("new Box { Modifier.Weight(1f).FillMaxHeight(1f) };", matching);
        Assert.Contains("if (!tile.IsVisible && !tile.IsMatched)\n            return MatchingPlaceholder();",
            matching);
        Assert.Contains("Modifier.Weight(1f).FillMaxHeight(1f).HeightIn(min: 44)", matching);
        Assert.Contains(".Alpha(tile.IsMatched ? 0.3f : 1f)", matching);
    }

    [Fact]
    public void ReturningFromAnActivityOrTheQuizKeepsTheLoadedStudyBoard()
    {
        // Issue 847: LoadAsync clears the cards to a loading indicator; every passive return
        // goes through ReturnToStudyAsync and so ReturnAsync, which keeps the same owner's loaded board.
        var activityBack = Source("AndroidSliceShell.Activities.cs");
        var quiz = Source("AndroidSliceShell.Quiz.cs");
        var shell = Source("AndroidSliceShell.cs");

        Assert.Contains("ReleaseActivity();" + Environment.NewLine
            + "        Publish(() => Destination = NativeDestination.Dashboard);" + Environment.NewLine
            + "        await ReturnToStudyAsync(cancellationToken);", activityBack);
        Assert.Contains("Destination = NativeDestination.Dashboard;" + Environment.NewLine
            + "            });" + Environment.NewLine
            + "            await ReturnToStudyAsync(cancellationToken);", quiz);
        Assert.Contains("state.Phase == NativePhase.Ready)" + Environment.NewLine
            + "            await ReturnToStudyAsync(cancellationToken);", shell);
        var back = Source("AndroidSliceShell.StudyTime.cs");
        Assert.Contains("await _dashboard.ReturnAsync(cancellationToken);", back);
        Assert.DoesNotContain(".LoadAsync(", back);
    }

    private static string Root => typeof(AndroidDashboardContractTests).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(attribute => attribute.Key == "NativeAndroidHeadRoot").Value!;

    private static string Source(string name) => File.ReadAllText(Path.Combine(Root, name));
}
