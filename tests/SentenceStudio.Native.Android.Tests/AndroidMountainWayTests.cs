using System.Reflection;
using SentenceStudio.Native.iOS.Tests;
using SentenceStudio.Services.Progress;

namespace SentenceStudio.Native.Android.Tests;

/// <summary>
/// Every way into and out of the mountain on Android (the table in docs/moeum.md, "Milestone 4: Android"). The rules
/// run as code; where the shell asks them is read from source.
/// </summary>
public sealed class AndroidMountainWayTests
{
    private const bool Phone = false, Wide = true;

    public enum From { ListOnPhone, BesideTheList }
    public enum Out { PageBack, TabAgain, AnotherPlace, WordClosed, ListClosed, QuizOver, AnotherLearner }

    /// <summary>What the phone shows afterwards: the mountain's page, or the Library's list. Wide, it is always beside the list.</summary>
    [Theory]
    [InlineData(From.ListOnPhone, Out.PageBack, false)]
    [InlineData(From.ListOnPhone, Out.TabAgain, false)]
    [InlineData(From.ListOnPhone, Out.AnotherPlace, false)]
    [InlineData(From.ListOnPhone, Out.WordClosed, true)]
    [InlineData(From.ListOnPhone, Out.ListClosed, true)]
    [InlineData(From.ListOnPhone, Out.QuizOver, true)]
    [InlineData(From.ListOnPhone, Out.AnotherLearner, false)]
    [InlineData(From.BesideTheList, Out.TabAgain, false)]
    [InlineData(From.BesideTheList, Out.AnotherPlace, false)]
    [InlineData(From.BesideTheList, Out.WordClosed, true)]
    [InlineData(From.BesideTheList, Out.ListClosed, true)]
    [InlineData(From.BesideTheList, Out.QuizOver, true)]
    public void EachWayOut_LeadsWhereTheTableSays(From from, Out leave, bool page)
    {
        var way = new AndroidMountainWay();
        Assert.False(way.ShowsPage(Phone));
        way.Use();
        Assert.Equal(from == From.ListOnPhone, way.ShowsPage(split: from == From.BesideTheList));
        switch (leave)
        {
            case Out.PageBack or Out.TabAgain or Out.AnotherPlace:
                way.Leave();
                break;
            case Out.WordClosed:
                way.OpenWord();
                Assert.False(way.WordIsOver(open: false));
                Assert.False(way.WordIsOver(open: true));
                Assert.True(way.WordIsOver(open: false));
                break;
            case Out.ListClosed:
                way.ForgetWord();
                break;
            case Out.QuizOver:
                way.OpenQuiz();
                Assert.False(way.QuizIsOver(running: true));
                Assert.True(way.QuizIsOver(running: false));
                break;
            case Out.AnotherLearner:
                way.Reset();
                break;
        }
        Assert.Equal(page, way.ShowsPage(Phone));
        Assert.False(way.ShowsPage(Wide));
    }

    [Fact]
    public void FoldingShowsThePageOnlyWhenTheMountainWasUsed_AndUnfoldingLeavesNoPageOverTheList()
    {
        var way = new AndroidMountainWay();
        Assert.False(way.ShowsPage(Phone));
        way.Use();
        Assert.True(way.ShowsPage(Phone));
        Assert.False(way.ShowsPage(Wide));
        Assert.True(way.ShowsPage(Phone));
    }

    [Fact]
    public void AWordSamOpensAboveTheQuiz_LeavesTheWayBackToTheMountain()
    {
        var way = new AndroidMountainWay();
        way.OpenQuiz();
        Assert.False(way.QuizIsOver(running: true));
        // Sam's word: Vocabulary opens above the quiz and closes again.
        way.ForgetWord();
        Assert.False(way.WordIsOver(open: true));
        Assert.False(way.WordIsOver(open: false));
        Assert.False(way.QuizIsOver(running: true));
        way.ForgetWord();
        Assert.True(way.QuizIsOver(running: false));
        Assert.False(way.QuizIsOver(running: false));
        Assert.True(way.ShowsPage(Phone));
    }

    [Fact]
    public void AQuizThatNeverOpened_IsNotOver()
    {
        var way = new AndroidMountainWay();
        way.OpenQuiz();
        Assert.False(way.QuizIsOver(running: false));
    }

    [Fact]
    public void AWordLeftWhileItOpens_OrTheTabTappedOverIt_DoesNotEndTwice()
    {
        var way = new AndroidMountainWay();
        way.OpenWord();
        Assert.True(way.IsWordOpening);
        way.Leave();
        Assert.False(way.IsWordOpening);
        Assert.False(way.WordIsOver(open: true));
        Assert.False(way.WordIsOver(open: false));
        Assert.False(way.ShowsPage(Phone));
    }

    [Theory]
    [InlineData(-1, 1, 0)]
    [InlineData(0, 1, 1)]
    [InlineData(1, 0, 0)]
    // The words above are dimmed: nothing to go to, near or far.
    [InlineData(1, 2, -1)]
    [InlineData(1, 4, -1)]
    // Far away: the last lit word on that side.
    [InlineData(0, 4, 1)]
    [InlineData(1, 1, -1)]
    public void AScreenReader_GoesFromLitWordToLitWord(int picked, float value, int target)
    {
        MountainWord Word(string id, string? source) => new(id, id, id, source, false, null, null, 0);
        var mountain = Mountain.BySource([Word("1", "drama"), Word("2", "drama"), Word("3", null), Word("4", null), Word("5", null)]);
        Assert.Equal(target, AndroidMountainWay.Target(mountain, MountainLight.Of(mountain.Sources[0].Source), picked, value));
    }

    [Fact]
    public void TheShellAsksTheWay_WhereverItOpensAndCloses()
    {
        var tabs = Source("AndroidSliceShell.Tabs.cs");
        // The page follows from use and window: beside the list the rows and Quick add find no page over them.
        Assert.Contains("_mountainWay.ShowsPage(IsLibrarySplit)", tabs);
        Assert.Contains("LeaveMountain();", SourceSlice.Between(tabs, "private void PopTabToRoot()", "private bool HandleTabRootBack()"));
        Assert.Contains("LeaveMountain();", SourceSlice.Between(tabs, "private void OpenLibraryPage(", "private bool IsLibraryListShown"));
        Assert.Contains("LeaveMountain();", SourceSlice.Between(tabs, "private void OpenLibraryQuickAdd(", "private void OpenLibraryResourceCreate("));
        var more = Source("AndroidSliceShell.More.cs");
        Assert.Contains("_mountainWay.ForgetWord();", SourceSlice.Between(more, "private void OpenMoreScreen(", "private bool HandleMoreBack()"));
        var close = SourceSlice.Between(more, "private void CloseMoreScreen()", "private bool IsMorePageBlocked(");
        Assert.Contains("if (page == MoreScreen.Mountain)\n            LeaveMountain();", close);

        var mountain = Source("AndroidSliceShell.Mountain.cs");
        // Leaving the mountain leaves its sorting page too.
        Assert.Contains("browser.CloseSorting();", SourceSlice.Between(mountain, "private void LeaveMountain()", "private void ShowMountainBeside()"));
        var follow = SourceSlice.Between(mountain, "private void FollowLibrary()", "private void OpenWordFromMountain(");
        // A quiz or an activity that closed onto the Library: its counts are read again.
        Assert.Contains("if (_libraryRunOpen && !running && _tab == ShellTab.Library)\n            RefreshLibrary();", follow);
        // What the word's page saved is said on the mountain, also when the server has not confirmed it.
        Assert.Contains("list.FeedbackWarning ? NativeMessageKind.Info : NativeMessageKind.Success, null, saved)", follow);
        // A word that is not there, or a list that could not be read: back, with the reason (MountainBrowser.WhyNotOpened).
        var word = SourceSlice.Between(mountain, "private void OpenWordFromMountain(", "private void OpenMountainList()");
        Assert.Contains("MountainBrowser.WhyNotOpened(vocabulary, wordId) is { } reason", word);
        Assert.Contains("_mountainWay.ForgetWord();\n        CloseMoreScreen();\n        _mountain?.Notice(reason);", word);
        Assert.Contains("if (word)\n                BackToMountain(vocabulary, \"NativeVocabulary_LoadFailed\");",
            SourceSlice.Between(mountain, "private void OpenFromMountain(", "// ---- Not sorted"));
        // A saved source is said and followed when it was saved, whatever reading again came to.
        Assert.Contains("if (!await save(browser) ||", SourceSlice.Between(mountain, "private void Sort(Func<", "private bool HandleSortingBack()"));
    }

    [Fact]
    public void BesideAddWord_TheListsTapsAskAboutTheFormFirst()
    {
        Assert.Contains("UnderNewWord(() => RunMoreOnUi(() => vocabulary.OpenWordAsync(id)))", Source("AndroidSliceShell.Vocabulary.Compose.cs"));
        Assert.Contains("UnderNewWord(() => ToggleMoreMenu(key))", Source("AndroidSliceShell.Vocabulary.Compose.cs"));
        Assert.Contains("UnderNewWord(OpenRecentLookups)", Source("AndroidSliceShell.Lookups.Compose.cs"));
        Assert.Contains("UnderNewWord(() => ToggleMoreMenu(VocabularyListMenuKey))", Source("AndroidSliceShell.VocabularyDuplicates.Compose.cs"));
        Assert.Contains("if (LeaveNewWord())\n            open();", Source("AndroidSliceShell.Library.cs"));
    }

    [Fact]
    public void TheDetectorsTheDragCallsByName_AreKeptInRelease()
    {
        var drag = Source("AndroidMountainPicture.cs");
        var rules = Source("proguard-compose-jni.cfg");
        foreach (var name in new[] { "detectHorizontalDragGestures", "detectDragGestures" })
        {
            Assert.Contains($"\"{name}\"", drag);
            Assert.Contains($" {name}(androidx.compose.ui.input.pointer.PointerInputScope, ", rules);
        }
    }

    private static string Source(string file) => File.ReadAllText(Path.Combine(typeof(AndroidMountainWayTests).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>().Single(item => item.Key == "NativeAndroidHeadRoot").Value!, file));
}
