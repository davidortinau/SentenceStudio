using System.Runtime.CompilerServices;
using SentenceStudio.Native.iOS.Styling;

namespace SentenceStudio.Native.iOS.Tests;

// Slice 8B part 1: the five activities open on Next from the dashboard, plan items and Sam.
public sealed class NativeStudyLibraryNavigationContractTests
{
    [Theory]
    [InlineData("VocabularyMatching", "VocabularyMatchingComponent", "native.matching.toolbar")]
    [InlineData("Cloze", "ClozeComponent", "NativeClozeAccess.Screen")]
    [InlineData("Translation", "TranslationComponent", "NativeTranslationAccess.Screen")]
    [InlineData("NumberDrill", "NumberDrillComponent", "native.numberdrill.inset")]
    [InlineData("Writing", "WritingComponent", "NativeWritingAccess.Screen")]
    public void Activity_IsRoutedAndDrawn(string route, string component, string rootKey)
    {
        var activities = Source("App/AppController.Activities.cs");
        var page = Source($"Views/Activities/{component}.cs");

        Assert.Contains($"NativeActivityCatalog.{route}", activities[..activities.IndexOf("Create(", StringComparison.Ordinal)]);
        Assert.Contains($"NativeActivityCatalog.{route} => new {component}(host),", activities);
        Assert.DoesNotContain($"//NativeActivityCatalog.{route}", activities);
        Assert.Contains(rootKey, page);
        Assert.DoesNotContain("UIKit", page);
    }

    [Theory]
    [InlineData("NumberDrillComponent")]
    public void AnswerField_SubmitsOnReturnWithoutRenderingEachKey(string component)
    {
        var page = Source($"Views/Activities/{component}.cs");

        // ActivityParts.Field wires TextField.Submitted; a publish on each key would
        // replace a Hangul composition.
        Assert.Contains("ActivityParts.Field(", page);
        Assert.Matches(@"if \(.*!=.*\)\s*\n\s*_host\.Publish\(\);", page);
    }

    [Theory]
    [InlineData("HowDoYouSay", "HowDoYouSayComponent")]
    [InlineData("WordAssociation", "WordAssociationComponent")]
    [InlineData("Conversation", "ConversationComponent")]
    [InlineData("Diary", "DiaryComponent")]
    [InlineData("FlashcardPreview", "FlashcardComponent")]
    public void Part2Activity_IsRoutedAndDrawn(string route, string component)
    {
        var activities = Source("App/AppController.Activities.cs");
        var page = Source($"Views/Activities/{component}.cs");

        Assert.Contains($"NativeActivityCatalog.{route}", activities[..activities.IndexOf("Create(", StringComparison.Ordinal)]);
        Assert.Contains($"NativeActivityCatalog.{route} => new {component}(host),", activities);
        Assert.DoesNotContain("UIKit", page);
        Assert.DoesNotContain("Waits for slice 8B part 2", activities);
    }

    [Fact]
    public void Conversation_ScrollsToTheNewestMessage()
    {
        var page = Source("Views/Activities/ConversationComponent.cs");

        Assert.Contains("ScrollTarget = ready && rows.Count > 0 ? rows[^1].Key", page);
        Assert.Contains("ScrollRequest = _scrollVersion", page);
    }

    [Fact]
    public void Diary_OpensItsEditorAsAChildPageOnTheStudyStack()
    {
        var diary = Source("Views/Activities/DiaryComponent.cs");
        var app = Source("App/AppRootComponent.cs");

        Assert.Contains("IActivityWithChildPage", diary);
        Assert.Contains("[page, child]", app);
        Assert.Contains("owner.OnChildPopped()", app);
    }

    [Fact]
    public void TheMountain_SaysWhatDidNotOpen_AndAWordThatIsBeingSavedStaysAWordOfTheMountain()
    {
        var mountain = Source("App/AppController.Mountain.cs");
        var vocabulary = Source("App/AppController.Vocabulary.cs");
        var practice = mountain[mountain.IndexOf("void PracticeFromMountain(", StringComparison.Ordinal)..];

        // A failure that reached Run would be Study's, which is not on screen.
        Assert.Contains("catch (Exception ex) when (!_lifetime.IsCancellationRequested)", practice);
        Assert.True(practice.IndexOf("catch (Exception", StringComparison.Ordinal) < practice.IndexOf("\"Mountain_PracticeFailed\"", StringComparison.Ordinal));
        Assert.Contains("MountainBrowser.WhyNotOpened(vocabulary, wordId)", mountain);

        var close = vocabulary[vocabulary.IndexOf("void CloseVocabulary()", StringComparison.Ordinal)..];
        Assert.InRange(close.IndexOf("if (vocabulary.IsOpen)", StringComparison.Ordinal), 0, close.IndexOf("_wordFromMountain = false;", StringComparison.Ordinal));
    }

    [Fact]
    public void OverTime_DrawsAFrameWithoutThePage_AndStopsWhenItIsNotLookedAt()
    {
        var time = Source("Views/Library/MountainOverTime.cs");
        var frame = SourceSlice.Between(time, "private void OnFrame(TimeSpan now)", "private void RenderWeek()");
        Assert.Contains("!_controller.IsOverTimeSeen(player) || _window != Window", frame);
        Assert.Contains("_moving.Render(", frame);
        Assert.DoesNotContain("Publish", time);
        // At its own end too: on a phone and in large text play is among the steps.
        Assert.Contains("RenderButtons();", SourceSlice.From(frame, "if (!player.IsPlaying)"));
        Assert.Contains("_steps.Render(", SourceSlice.Between(time, "private void RenderButtons()", "private void Toggle()"));

        var seen = SourceSlice.Between(Source("App/AppController.Mountain.cs"), "internal bool IsOverTimeSeen(", "private void ReleaseMountain()");
        foreach (var condition in new[] { "SwiftUIScenePhase.Background", "SelectedTab == LibraryTab", "!IsSamPresented", "!IsLibraryPageOpen", "IsSorting: false" })
            Assert.Contains(condition, seen);
        Assert.Contains("LeftForeground?.Invoke();", Source("App/AppController.Shell.cs"));
        // A finger on it has no word to pick.
        Assert.Contains("_held == false || _time.Player is not null", Source("Views/Library/MountainComponent.cs"));
    }

    [Fact]
    public void TodaysMountain_TakesItsRoomFromTheSharedRule_AndLeavesAFormOpenInTheLibrary()
    {
        var mountain = Source("Views/Dashboard/StudyMountainComponent.cs");
        Assert.Contains("NativeAdaptiveLayout.StudyMountainUnderCards(", mountain);
        Assert.Contains("StudyMountainRoom.BesideHeader(", mountain);
        Assert.Contains("NativeMotion.IsReduced", mountain);
        Assert.Contains("KeepFilled(today)", mountain);
        // The cards are measured without it, so that it can not move them.
        var board = Source("Views/Dashboard/StudyBoardComponent.cs");
        Assert.Contains("[Cards(focus, mountain), mountain.UnderCards]", board);

        var open = SourceSlice.Between(Source("App/AppController.StudyMountain.cs"), "internal void OpenTodayOnMountain()", "SelectTab(LibraryTab);");
        foreach (var unsaved in new[] { "NewWord is null", "ResourceForm is null", "!IsImportOpen", "Vocabulary is not { IsFormOpen: true }", "Skills is not { IsFormOpen: true }" })
            Assert.Contains(unsaved, open);
    }

    [Fact]
    public void TodaysMountain_GoesOn_AfterAnInterruptionThatWasNoTripAway()
    {
        var phase = SourceSlice.From(Source("App/AppController.Shell.cs"), "internal void OnScenePhaseChanged(");
        // The same words raise nothing, so the component is told itself.
        SourceSlice.Between(phase, "StudyMountainChanged?.Invoke();", "if (!_awayFromForeground)\n            return;");
    }

    [Fact]
    public void TheStarter_WaitsForAReloadOfTheStartPage_AndIsNotMadeBesideWhatWasAdded()
    {
        var starter = SourceSlice.FromTo(Source("App/AppController.Study.cs"), "internal void CreateDashboardStarter()", ".CreateStarterAsync(");
        SourceSlice.Between(starter, "await Task.WhenAny(_leavingStart);", "if (!Dashboard.IsNewUser)\n                    return;");
    }

    [Fact]
    public void TheLibraryAndSettings_StayMadeWhileAnActivityIsOpen_AndKeepTheRoomUnderTheTabBar()
    {
        var root = Source("App/AppRootComponent.cs");

        Assert.Contains("[UnderTabBar(\"library\", LibrarySplit())]", root);
        Assert.Contains("[UnderTabBar(\"settings\", SettingsSplit())]", root);
    }

    [Fact]
    public void Dashboard_ShowsTheStudyBoardAndTheSelectorSheet()
    {
        var sections = Source("Views/Dashboard/DashboardSections.cs");
        var board = Source("Views/Dashboard/StudyBoardComponent.cs");
        var app = Source("App/AppRootComponent.cs");

        // No Today's Plan / Choose My Own switch: the collapsed focus card is the only switch.
        Assert.DoesNotContain("ModeSwitch", sections);
        Assert.Contains("StudyBoardComponent.Sections(controller, mountain)", sections);
        Assert.Contains("Action = () => controller.SelectStudyFocus(focus),", board);
        Assert.Contains("controller.OpenChooseOwnSelector(\"resources\")", board);
        Assert.Contains("controller.OpenChooseOwnSelector(\"skill\")", board);
        Assert.Contains("controller.RetryChooseOwn", board);
        Assert.Contains("DashboardChooseOwn.SelectorPage(_controller)", app);
        Assert.Contains("_controller.DismissChooseOwnSelector()", app);
    }

    [Fact]
    public void StudyBoard_LanguageToggleUsesTheDesignsLargeTitle()
    {
        var board = Source("Views/Dashboard/StudyBoardComponent.cs");

        // The design heads Study with the language as a bold large title (issue 850).
        Assert.Contains("var name = AppController.LanguageName(current);", board);
        Assert.Contains("style.Text(Prefix + \".language\", name, TextRole.LargeTitle, heading: true)", board);
        var largeTitle = Typography.For(TextRole.LargeTitle, 820, 1);
        Assert.Equal(34, largeTitle.Size);
        Assert.Equal(700, largeTitle.Weight);
    }

    [Fact]
    public void StudyBoard_TodaysPillGoesUnderTheLanguage_WhenTheRowIsNarrow()
    {
        var board = Source("Views/Dashboard/StudyBoardComponent.cs");

        // On a phone the pill beside the language broke its words a few letters to a line
        // (Duotopia, 2026-12-17): below the side-by-side width, at the current text size, the
        // header is a column.
        Assert.Contains("var stacked = NativeAdaptiveLayout.StudyHeaderStacked(style.ViewportWidth, style.TextScale);", board);
        Assert.Contains("Axis = stacked ? \"vertical\" : \"horizontal\",", board);
    }

    [Fact]
    public void QuickAdd_StartsWithAddWord_WhichOpensItsOwnFormOverTheOpenPage()
    {
        var root = Source("App/AppRootComponent.cs");
        var order = new[] { "(\"word\"", "(\"resource\"", "(\"skill\"", "(\"minimal-pair\"", "(\"import-content\"", "(\"youtube-import\"" }
            .Select(tile => root.IndexOf(tile, StringComparison.Ordinal)).ToArray();
        Assert.All(order, at => Assert.True(at > 0));
        Assert.Equal(order.Order(), order);
        Assert.Contains("\"Library_AddWord\", OpenNewWord)", root);
        // It never waits for Vocabulary or refuses because another page is open.
        var open = SourceSlice.Between(Source("App/AppController.NewWord.cs"), "internal void OpenNewWord()", "internal void SaveNewWord()");
        Assert.DoesNotContain("IsLibraryPageOpen", open);
        Assert.Contains("form.OpenAsync(owner)", open);
    }

    [Fact]
    public void ComingBackToStudy_ReadsTheCountsUnlessALoadRuns_AndALearnersFirstWordBringsThePlan()
    {
        var read = SourceSlice.Between(Source("App/AppController.Shell.cs"), "private void RefreshStudyWordCounts()", "private void StartSyncMonitor(");
        Assert.Contains("Dashboard.Phase is NativePhase.Loading or NativePhase.Blocked", read);
        Assert.DoesNotContain("IsBusy", read);
        Assert.Contains("if (Dashboard.IsNewUser)", read);
        Assert.Contains("ReloadStudyOfNewLearner();", Source("App/AppController.NewWord.cs"));
    }

    [Theory]
    [InlineData("Vocabulary", "internal void OpenVocabularyWord(")]
    [InlineData("Vocabulary", "internal void OpenVocabularyDuplicates(")]
    [InlineData("Vocabulary", "internal void AddVocabularyWord(")]
    [InlineData("Resources", "internal void OpenResource(")]
    [InlineData("Resources", "internal void AddResource(")]
    [InlineData("Library", "internal void OpenSkillCreate(")]
    [InlineData("Library", "internal void OpenSkillEdit(")]
    [InlineData("Lookups", "internal void OpenRecentLookups(")]
    [InlineData("MinimalPairs", "internal void RunPairsFromList(")]
    public void APageOpenedFromUnderAddWord_LeavesTheFormFirst(string part, string method)
    {
        var source = Source($"App/AppController.{part}.cs");
        var start = source.IndexOf(method, StringComparison.Ordinal);
        Assert.Contains("LeaveNewWord()", source[start..source.IndexOf("\n    }", start, StringComparison.Ordinal)]);
    }

    [Fact]
    public void TheMountain_IsTheLibrarysFirstPlace_AndNeedsNothingOpenBesideTheList()
    {
        var root = Source("App/AppRootComponent.cs");
        Assert.True(root.IndexOf("native.library.row.mountain", StringComparison.Ordinal) < root.IndexOf("native.library.row.resources", StringComparison.Ordinal));
        var page = Source("Views/Library/MountainComponent.cs");
        Assert.Equal(3, page.Split("new PickerOption").Length - 1);
        // The page's drag: on the picture no scroll could start. The dots that stay are not in the picture that follows a finger.
        Assert.Contains("page.ScrollDisabled(_held == true)", page);
        var picture = Source("Views/Library/MountainPicture.cs");
        Assert.DoesNotContain(".Gesture(", picture);
        // The dots that stay, the ring around a word, and the lens, which is cut at its rim.
        Assert.Contains("new Canvas(Prefix + \".dots\") { Circles = circles, Layers = layers }", picture);
        Assert.Contains("new Canvas(Prefix + \".over\") { Circles = overCircles, Layers = overLayers }", picture);
        Assert.Contains("new Canvas(Prefix + \".lens\") { Circles = glassCircles, Layers = glassLayers }", picture);
        Assert.Contains("AccessibilityAdjustableAction", picture);
    }

    [Fact]
    public void AQuizFromTheMountain_ComesBackToTheLibrary()
    {
        var mountain = Source("App/AppController.Mountain.cs");
        Assert.Contains("SelectedTab = LibraryTab;", mountain[mountain.IndexOf("private void ReturnFromQuizToMountain()", StringComparison.Ordinal)..]);
        Assert.Contains("ReturnFromQuizToMountain();", Source("App/AppController.Study.cs"));
    }

    [Fact]
    public void StudyAndTheLibrary_DrawNoTextUnder17Points()
    {
        // Every page of the two areas takes the readable style; another screen's roles keep their size.
        foreach (var area in new[] { "Views/Dashboard", "Views/Library" })
            Assert.All(Directory.GetFiles(Path.Combine(HeadPath, area), "*.cs"),
                file => Assert.DoesNotContain("controller.Style", File.ReadAllText(file)));
        Assert.Equal(new TextMetrics(17, 400, 1.29), Typography.AtLeast(17, Typography.For(TextRole.Caption1, 390, 1), 1));
        Assert.Equal(17 * 1.5, Typography.AtLeast(17, Typography.For(TextRole.SmallStrong, 390, 1.5), 1.5).Size);
        Assert.Equal(Typography.For(TextRole.Title3, 390, 1), Typography.AtLeast(17, Typography.For(TextRole.Title3, 390, 1), 1));
    }

    [Fact]
    public void StudyLanguageSwitch_UpdatesAnOpenProfilePage()
    {
        var study = Source("App/AppController.StudyBoard.cs");

        // The Profile page's Save sends its own copy of the studied language: a switch from the
        // Study header must reach it, or a later name change puts the old language back.
        Assert.Contains("await FollowStudyLanguageOnProfilePageAsync(language);", study);
        Assert.Contains("open.SetTargetLanguage(language);", study);
        Assert.Contains("await open.ReloadAsync(_lifetime.Token);", study);
    }

    private static string Source(string relative) =>
        File.ReadAllText(Path.Combine(HeadPath, relative));

    private static string HeadPath => Path.GetFullPath(Path.Combine(
        Path.GetDirectoryName(CurrentFile())!, "../../src/SentenceStudio.Native.iOS"));

    private static string CurrentFile([CallerFilePath] string path = "") => path;
}
