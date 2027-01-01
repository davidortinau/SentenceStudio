using System.Reflection;

namespace SentenceStudio.Native.Android.Tests;

/// <summary>
/// The wait every activity has (AndroidSliceShell.ActivityWait.Compose.cs). When a wait began is run as code;
/// the Compose shell cannot be loaded off a device, so its source is read.
/// </summary>
public sealed class AndroidActivityWaitTests
{
    private static TimeSpan At(double seconds) => TimeSpan.FromSeconds(seconds);

    [Theory]
    [InlineData(0, WaitStage.Unnoticed)]
    [InlineData(0.34, WaitStage.Unnoticed)]
    [InlineData(0.35, WaitStage.Said)]
    [InlineData(7.9, WaitStage.Said)]
    [InlineData(8, WaitStage.Slow)]
    public void ItSaysNothingAtFirst_AndLaterThatItTakesLonger(double waited, object stage) =>
        Assert.Equal((WaitStage)stage, AndroidWaits.Stage(At(waited)));

    [Fact]
    public void AFoldInTheMiddleDoesNotBeginTheWaitAgain()
    {
        var waits = new AndroidWaits();
        Assert.Equal(At(1), waits.Since("cloze", At(1)));
        waits.Shows("cloze");
        // The new page is composed before the old one leaves, or just after.
        Assert.Equal(At(1), waits.Since("cloze", At(6)));
        waits.Shows("cloze");
        waits.Leaves("cloze", At(6));
        waits.Leaves("cloze", At(7));
        Assert.Equal(At(1), waits.Since("cloze", At(7.3)));
    }

    [Fact]
    public void AnotherActivity_OrTheSameOneLater_IsAnotherWait()
    {
        var waits = new AndroidWaits();
        waits.Since("cloze", At(1));
        waits.Shows("cloze");
        Assert.Equal(At(2), waits.Since("writing", At(2)));
        waits.Shows("writing");
        // The one that was before does not end it.
        waits.Leaves("cloze", At(2));
        Assert.Equal(At(2), waits.Since("writing", At(9)));
        waits.Leaves("writing", At(9));
        Assert.Equal(At(10), waits.Since("writing", At(10)));
    }

    [Theory]
    [InlineData("Cloze", "ActivityWaiting(NativeClozeAccess.Loading")]
    [InlineData("Quiz", "ActivityWaiting(\"native.quiz.status\"")]
    [InlineData("Writing", "ActivityWaiting(NativeWritingAccess.Loading")]
    [InlineData("WordAssociation", "ActivityWaiting(NativeWordAssociationAccess.Loading")]
    [InlineData("Translation", "ActivityWaitingChapter(wait")]
    [InlineData("DailyReview", "ActivityWaitingChapter(wait")]
    [InlineData("Scene", "WaitSaid(id, Localize(NativeSceneText.Loading)")]
    [InlineData("Scene.Gallery", "WaitSaid(NativeSceneAccess.GalleryLoading, Localize(\"Common_Loading\")")]
    [InlineData("Flashcards", "WaitSaid(wait, Localize(NativeFlashcardText.Loading)")]
    [InlineData("HowDoYouSay", "WaitSaid(wait, Localize(NativeHowDoYouSayText.Loading)")]
    [InlineData("HowDoYouSay", "WaitSaid(NativeHowDoYouSayAccess.HistoryLoading")]
    [InlineData("NumberDrill", "WaitSaid(wait, Localize(\"Common_Loading\")")]
    [InlineData("Shadowing", "WaitSaid(wait, Localize(NativeShadowingText.Generating)")]
    [InlineData("Matching", "WaitSaid(NativeMatchingAccess.Loading, Localize(NativeMatchingText.Loading)")]
    [InlineData("Conversation", "WaitSaid(wait, Localize(NativeConversationText.Starting)")]
    [InlineData("Diary", "WaitSaid(NativeDiaryAccess.Loading, Localize(\"Common_Loading\")")]
    [InlineData("MinimalPairs", "WaitSaid(NativeMinimalPairsAccess.Loading, Localize(\"Common_Loading\")")]
    [InlineData("Reading", "WaitSaid(wait, Localize(NativeReadingText.LoadingPassage)")]
    [InlineData("VideoWatching", "WaitSaid(wait, Localize(NativeVideoWatchingText.LoadingVideo)")]
    public void EveryActivityWaitsInTheSameWay(string activity, string waits) =>
        Assert.Contains(waits, Source($"AndroidSliceShell.{activity}.Compose.cs"));

    [Fact]
    public void TheLineThatItTakesLongerHasItsRoomFromTheStart() =>
        Assert.Contains("stage.Value == (int)WaitStage.Slow ? slow : KeptPlace(slow)", Wait);

    // What grows lighter is read where it is drawn, so a frame composes nothing.
    [Fact]
    public void TheBarsAreAnimatedByCompose_AndStandStillWithAnimationsRemoved()
    {
        var shape = SourceSlice.Between(Wait, "private ComposableNode WaitShape(", "// ---- Pages");
        Assert.Contains("if (global::Android.Animation.ValueAnimator.AreAnimatorsEnabled())", shape);
        Assert.Contains("RememberInfiniteTransition(", shape);
        Assert.Contains("DrawBehind(scope => scope.DrawRoundRect(ink, round, alpha: lit?.Value ?? dim))", shape);
    }

    // The picker is a part of Study, and Sam can be asked from the Library.
    [Fact]
    public void SamOpensThePickerOnStudy()
    {
        var sam = SourceSlice.Between(Source("AndroidSliceShell.Sam.cs"), "private void OnSamActivityRequested(", "private void OpenSamActivity(");
        Assert.Matches(@"if \(_tab != ShellTab\.Study && !SelectTabNow\(ShellTab\.Study\)\)\s+_sam\?\.ReportActivityBlockedByScreen\(\);", sam);
    }

    private static string Wait => Source("AndroidSliceShell.ActivityWait.Compose.cs");

    private static string Source(string file) => File.ReadAllText(Path.Combine(typeof(AndroidActivityWaitTests).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>().Single(attribute => attribute.Key == "NativeAndroidHeadRoot").Value!, file)).ReplaceLineEndings("\n");
}
