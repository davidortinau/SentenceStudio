using System.Runtime.CompilerServices;

namespace SentenceStudio.Native.iOS.Tests;

// Slice 8B part 1: the five activities open on Next from the dashboard, plan items and Sam.
public sealed class NativeNextSlice8BContractTests
{
    [Theory]
    [InlineData("VocabularyMatching", "VocabularyMatchingComponent", "native.matching.toolbar")]
    [InlineData("Cloze", "ClozeComponent", "native.cloze.inset")]
    [InlineData("Translation", "TranslationComponent", "native.translation.inset")]
    [InlineData("NumberDrill", "NumberDrillComponent", "native.numberdrill.inset")]
    [InlineData("Writing", "WritingComponent", "native.writing.inset")]
    public void Activity_IsRoutedAndDrawnOnNext(string route, string component, string rootKey)
    {
        var activities = Source("Next/NextApplicationController.Activities.cs");
        var page = Source($"Next/{component}.cs");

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
        var page = Source($"Next/{component}.cs");

        // NextActivityParts.Field wires TextField.Submitted; a publish on each key would
        // replace a Hangul composition.
        Assert.Contains("NextActivityParts.Field(", page);
        Assert.Matches(@"if \(.*!=.*\)\s*\n\s*_host\.Publish\(\);", page);
    }

    [Theory]
    [InlineData("HowDoYouSay", "HowDoYouSayComponent")]
    [InlineData("WordAssociation", "WordAssociationComponent")]
    [InlineData("Conversation", "ConversationComponent")]
    [InlineData("Diary", "DiaryComponent")]
    [InlineData("FlashcardPreview", "FlashcardComponent")]
    public void Part2Activity_IsRoutedAndDrawnOnNext(string route, string component)
    {
        var activities = Source("Next/NextApplicationController.Activities.cs");
        var page = Source($"Next/{component}.cs");

        Assert.Contains($"NativeActivityCatalog.{route}", activities[..activities.IndexOf("Create(", StringComparison.Ordinal)]);
        Assert.Contains($"NativeActivityCatalog.{route} => new {component}(host),", activities);
        Assert.DoesNotContain("UIKit", page);
        Assert.DoesNotContain("Waits for slice 8B part 2", activities);
    }

    [Fact]
    public void Conversation_ScrollsToTheNewestMessage()
    {
        var page = Source("Next/ConversationComponent.cs");

        Assert.Contains("ScrollTarget = ready && rows.Count > 0 ? rows[^1].Key", page);
        Assert.Contains("ScrollRequest = _scrollVersion", page);
    }

    [Fact]
    public void Diary_OpensItsEditorAsAChildPageOnTheStudyStack()
    {
        var diary = Source("Next/DiaryComponent.cs");
        var app = Source("Next/NextAppComponent.cs");

        Assert.Contains("INextChildPageActivity", diary);
        Assert.Contains("[page, child]", app);
        Assert.Contains("owner.OnChildPopped()", app);
    }

    [Fact]
    public void Dashboard_ShowsChooseOwnInsightAndTheSelectorSheet()
    {
        var sections = Source("Next/DashboardSections.cs");
        var app = Source("Next/NextAppComponent.cs");

        Assert.Contains("DashboardChooseOwn.ModeSwitch(controller)", sections);
        Assert.Contains("NativeDashboardPresenter.ShowsChooseOwn(state)", sections);
        Assert.Contains("DashboardChooseOwn.Insight(controller)", sections);
        Assert.Contains("controller.RetryChooseOwn", sections);
        Assert.Contains("DashboardChooseOwn.SelectorPage(_controller)", app);
        Assert.Contains("_controller.DismissChooseOwnSelector()", app);
    }

    private static string Source(string relative) =>
        File.ReadAllText(Path.Combine(HeadPath, relative));

    private static string HeadPath => Path.GetFullPath(Path.Combine(
        Path.GetDirectoryName(CurrentFile())!, "../../src/SentenceStudio.Native.iOS"));

    private static string CurrentFile([CallerFilePath] string path = "") => path;
}
