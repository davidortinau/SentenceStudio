using System.Reflection;
using SentenceStudio.Native.iOS.Tests;

namespace SentenceStudio.Native.Android.Tests;

/// <summary>
/// Today's mountain on Study and the mountain over time on Android: where the shell asks the shared rules, read from
/// source, as Compose does not run here. The rules have their own tests.
/// </summary>
public sealed class AndroidMountainDrawingContractTests
{
    private static readonly string Study = Source("AndroidSliceShell.StudyMountain.Compose.cs");
    private static readonly string Time = Source("AndroidSliceShell.MountainOverTime.cs");
    private static readonly string TimePage = Source("AndroidSliceShell.MountainOverTime.Compose.cs");

    [Fact]
    public void TodaysMountain_TakesOnlyTheRoomTheSharedRuleGives_AndNoCardDependsOnIt()
    {
        var under = SourceSlice.Between(Study, "private ComposableNode StudyFocusWithMountain(", "// ---- Beside the header");
        // The cards come first and keep their heights; the mountain gets what is left of the page in the same layout.
        Assert.Contains("foreach (var part in StudyFocusColumn(palette))\n            column.Add(part);", under);
        Assert.Contains("NativeAdaptiveLayout.StudyMountainUnderCards(width, end, used)", under);
        Assert.Contains("HeightIn(min: (int)height)", under);
        Assert.Contains("StudyMountainRoom.BesideHeader(rowWidth, top - 2, WindowFontScale, lines)", Study);
        // Only the mountain's own parts read what was measured.
        foreach (var file in new[] { "AndroidSliceShell.Compose.cs", "AndroidSliceShell.StudyBoard.Compose.cs" })
            Assert.DoesNotContain("_studyMeasured.Value", Source(file));
    }

    [Fact]
    public void TodaysMountain_FollowsEachChangeOfStudy_AndOpensTheLibraryWithItsWords()
    {
        var shell = Source("AndroidSliceShell.cs");
        Assert.Contains("FollowStudyMountain();", SourceSlice.Between(shell, "private void OnDashboardChanged(", "private void OnQuizChanged("));
        Assert.Contains("else if (_tab == ShellTab.Study && !IsRunOpen)\n                FollowStudyMountain();", shell);
        var open = SourceSlice.Between(Source("AndroidSliceShell.Mountain.cs"), "private void OpenTodayOnMountain()", "private void UseMountain(");
        // In the Library, where the form that asks can be seen.
        Assert.Contains("if (!SelectTabNow(ShellTab.Library) || !LeaveNewWord())\n            return;", open);
        Assert.Contains("browser.LightWords(words, practiced);", open);
        Assert.Contains("ResetStudyMountain();", SourceSlice.Between(Source("AndroidSliceShell.Mountain.cs"), "private void ResetMountain()", "private void LeaveMountain()"));
    }

    [Fact]
    public void WhatIsNew_ComesInOnceWhileItIsSeen_AndAtOnceWithAnimationsRemoved()
    {
        var picture = SourceSlice.From(Study, "private ComposableNode StudyMountainPicture(");
        Assert.Contains("ValueAnimator.AreAnimatorsEnabled()", picture);
        Assert.Contains("moves ? today.At(0, 0) : today.Mountain", picture);
        Assert.Contains("_inForeground && !IsSamPresented && _dashboardScroll.Value <=", picture);
        Assert.Contains("study.KeepFilled(today);", picture);
        // A notice that goes, or a sync that ends, must not start it again: how far it is lives outside the composition.
        Assert.Contains("_studyFill.Elapsed += now - before;", picture);
    }

    [Fact]
    public void TheMarksAndTheLargerWords_AreDrawnOverTheRest_AndNeverKept()
    {
        var picture = Source("AndroidMountainPicture.cs");
        Assert.Contains("_layers.Concat(_marks.Concat(_raised).Select(", picture);
        Assert.Contains("layer.IsPage ? palette.Theme.Body", picture);
        Assert.Contains("AndroidMountainPaths.Keep(_of == of ? _layers : [], drawing.Layers", picture);
    }

    [Fact]
    public void ATapOnTheGraph_GoesToTheWeekOfTheGraphThatIsShown() =>
        Assert.Contains("DetectTapGestures(onTap: at => Go(graph.WeekAt(at.X / WindowDensity)), key: AndroidEffectKey.Of(timeline, width))", TimePage);

    [Fact]
    public void OverTime_StopsWhenItIsNotLookedAt()
    {
        var shown = SourceSlice.Between(Time, "private bool IsOverTimeShown(", "private void StepOverTime(");
        foreach (var part in new[] { "_inForeground", "IsOverTime: true", "_tab == ShellTab.Library", "!IsNewWordShown", "!IsSortingShown", "!IsSamPresented" })
            Assert.Contains(part, shown);
        // A fold is another window.
        Assert.Contains("if (!IsOverTimeShown(player) || window != (WindowWidthDp, WindowHeightDp, _fold))\n                    player.Pause();", Time);
        Assert.Contains("PauseOverTime();", SourceSlice.Between(Source("AndroidSliceShell.Foreground.cs"), "public void OnLeftForeground()", "public void OnReturnedToForeground()"));
    }

    [Fact]
    public void OverTime_StandsInThePlaceOfTheOtherViews_AndIsOneSliderToTalkBack()
    {
        var column = SourceSlice.Between(Source("AndroidSliceShell.Mountain.Compose.cs"), "private ComposableNode MountainColumn(", "// \"1,284\", \"words met\"");
        // One width and height for the three views.
        Assert.Contains("MountainPicture(browser, mountain, scroll, width, height, palette)\n            : OverTimePicture(player, width, height, palette);", column);
        var graph = SourceSlice.From(TimePage, "private ComposableNode OverTimeGraph(");
        Assert.Contains("semantics.StateDescription(text.SpokenWeek(timeline, shown));", graph);
        Assert.Contains("semantics.Progress(shown, new FloatRange(0, timeline.Last)", graph);
        Assert.Contains("steps: Math.Max(0, timeline.Last - 1)", graph);
        Assert.Contains("moves ? (float)player.Grown : 1", TimePage);
        // The dates are the only text under 17.
        Assert.Contains("private const int GraphDateSize = 15;", TimePage);
        Assert.Equal(2, TimePage.Split("new Sp(").Length);
    }

    private static string Source(string file) => File.ReadAllText(Path.Combine(typeof(AndroidMountainDrawingContractTests).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>().Single(item => item.Key == "NativeAndroidHeadRoot").Value!, file));
}
