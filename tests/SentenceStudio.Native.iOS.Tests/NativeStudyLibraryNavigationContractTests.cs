using System.Runtime.CompilerServices;
using SentenceStudio.Native.iOS.Styling;

namespace SentenceStudio.Native.iOS.Tests;

// Slice 8B part 1: the five activities open on Next from the dashboard, plan items and Sam.
public sealed class NativeStudyLibraryNavigationContractTests
{
    [Theory]
    [InlineData("VocabularyMatching", "VocabularyMatchingComponent", "native.matching.toolbar")]
    [InlineData("Cloze", "ClozeComponent", "native.cloze.inset")]
    [InlineData("Translation", "TranslationComponent", "native.translation.inset")]
    [InlineData("NumberDrill", "NumberDrillComponent", "native.numberdrill.inset")]
    [InlineData("Writing", "WritingComponent", "native.writing.inset")]
    public void Activity_IsRoutedAndDrawn(string route, string component, string rootKey)
    {
        var activities = Source("App/AppController.Activities.cs");
        var page = Source($"Views/Activities/{component}.cs");

        Assert.Contains($"NativeActivityCatalog.{route}", activities[..activities.IndexOf("Create(", StringComparison.Ordinal)]);
        Assert.Contains($"NativeActivityCatalog.{route} => new {component}(host),", activities);
        Assert.DoesNotContain($"//NativeActivityCatalog.{route}", activities);
        Assert.Contains($"\"{rootKey}", page);
        Assert.DoesNotContain("UIKit", page);
    }

    [Theory]
    [InlineData("TranslationComponent")]
    [InlineData("NumberDrillComponent")]
    [InlineData("WritingComponent")]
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
    public void Dashboard_ShowsTheStudyBoardAndTheSelectorSheet()
    {
        var sections = Source("Views/Dashboard/DashboardSections.cs");
        var board = Source("Views/Dashboard/StudyBoardComponent.cs");
        var app = Source("App/AppRootComponent.cs");

        // No Today's Plan / Choose My Own switch: the collapsed focus card is the only switch.
        Assert.DoesNotContain("ModeSwitch", sections);
        Assert.Contains("StudyBoardComponent.Sections(controller)", sections);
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
        Assert.Contains("var stacked = style.ViewportWidth / style.TextScale < SideBySideWidth;", board);
        Assert.Contains("Axis = stacked ? \"vertical\" : \"horizontal\",", board);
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
