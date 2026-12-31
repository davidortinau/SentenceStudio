using System.Reflection;

namespace SentenceStudio.Native.Android.Tests;

/// <summary>
/// The Cloze screen (AndroidSliceShell.Cloze.Compose.cs). The Compose shell cannot be loaded off a device,
/// so its source is pinned; the rules are the shared presenter's, with tests of their own.
/// </summary>
public sealed class AndroidClozeScreenContractTests
{
    // Nothing before an answer gives the word away: the blank has one width, and TalkBack hears "blank".
    [Fact]
    public void TheBlankSaysNothingAboutTheWord()
    {
        var blank = SourceSlice.Between(Cloze, "private ComposableNode ClozeBlank(", "// ---- The answer");
        Assert.Contains("WidthIn(min: ClozeBlankWidth(state, dp))", blank);
        Assert.Contains("state.Around", blank);
        Assert.DoesNotContain("Answered", blank);
        Assert.DoesNotContain("Options", blank);
        // With the choices on screen it has room for the widest of them, whichever is right.
        var width = SourceSlice.Between(Cloze, "private static float ClozeBlankWidth(", "private ComposableNode ClozeBlank(");
        Assert.Contains("Math.Max(3.4,", width);
        Assert.Contains("state.Options.Max(Ems)", width);
        Assert.DoesNotContain("Answered", width);
        Assert.Contains("filled is null ? state.DisplaySentence.Replace(NativeClozeChallenge.BlankMarker, Localize(NativeClozeText.Blank)",
            SourceSlice.Between(Cloze, "private ComposableNode ClozeSentence(", "private ComposableNode ClozeBlank("));
    }

    // What is typed stands in the blank as well. The line and the blank read the same Compose text state.
    [Fact]
    public void WhatIsTypedStandsInTheBlank_WithoutAPublishForEachLetter()
    {
        Assert.Contains("state.Types ? (ClozeAnswer.Value.Text ?? string.Empty).Trim() : string.Empty", Cloze);
        Assert.Contains("again ? ClozeRetype : ClozeAnswer, wraps: false, again, state.Types, dp,\n            () => { }, SubmitCloze", Cloze);
    }

    // The presenter's state, not the drawn one, says which field counts: a second Return right after a
    // miss would otherwise send the missed answer as the retype.
    [Fact]
    public void AMissIsTypedAgainInAFieldOfItsOwn_WithOnlyCheck()
    {
        Assert.Contains("presenter.SetTypedAnswer((presenter.State.MustRetype ? ClozeRetype : ClozeAnswer).Value.Text);", Cloze);
        Assert.Matches(@"if \(state\.MustRetype\)\s+return \[Check\(\)\];", SourceSlice.Between(Cloze, "private List<ComposableNode> ClozeButtons(", "// ---- The end of the round"));
        Assert.Matches(@"if \(state\.Generation != Cloze\.Generation\)\s+ClearClozeDrafts\(\);", Cloze);
    }

    // Sound would give the word away, so its button is there only once the sentence is answered.
    [Fact]
    public void TheSentenceIsHeardOnlyOnceItIsAnswered() => Assert.Matches(
        @"var hear = tight \|\| ClozeIsTyped\(state\) && !state\.IsGraded \? null : !state\.IsGraded \? KeptPlace\(new Spacer\([^;]*\)\)\s+: HearButton\(NativeClozeAccess\.Hear", Cloze);

    // The sentences are written by the AI: the wait shows the page to come, says what is done, and later that it goes on.
    [Fact]
    public void TheWaitHasTheShapeOfThePage()
    {
        var wait = SourceSlice.Between(Cloze, "private ActivityPage ClozeWaitPage(", "// ---- A sentence");
        Assert.Contains("\"Sentence_Making\", NativeClozePresenter.SentenceCount", wait);
        Assert.Contains("slow.Value ? ClozeWords[\"Sentence_MakingSlow\"] : \" \"", wait);
        Assert.Contains("ValueAnimator.AreAnimatorsEnabled()", wait);
        Assert.Contains("ClozeWaitPage(two, palette)", Cloze);
    }

    // The wait after a right answer must not disable Back or Next, and Next is the only way on.
    [Fact]
    public void CommandsStayOffTheBusyGate_AndThereAreNoArrows()
    {
        var command = SourceSlice.Between(Cloze, "private void ClozeCommand(", "private void SubmitCloze(");
        Assert.DoesNotContain("Execute(", command);
        Assert.DoesNotContain("Busy", command);
        Assert.DoesNotContain("Chevron", Cloze);
        Assert.Contains("FillingNext(NativeClozeAccess.Next, ClozeWords[\"DailyReview_Next\"], state.FeedbackStartedAt", Cloze);
    }

    // The offer of a longer study time comes after a round in which something was answered.
    [Fact]
    public void AnAnswerAndTheSummaryLeadToTheStudyTimeOffer() =>
        Assert.Contains("NotePractice(!cloze.Results.IsDefaultOrEmpty, cloze.Phase == NativePhase.Summary);", Source("AndroidSliceShell.StudyTime.cs"));

    // R8 removes the getter behind AlignByBaseline: only a Release build would fail, at the first sentence.
    [Fact]
    public void TheBaselineOfTheSentenceSurvivesR8()
    {
        Assert.Contains("AlignByBaseline()", Cloze);
        Assert.Contains("getFirstBaseline();", SourceSlice.From(Source("proguard-compose-jni.cfg"), "class androidx.compose.ui.layout.AlignmentLineKt {"));
    }

    private static string Cloze => Source("AndroidSliceShell.Cloze.Compose.cs");

    private static string Source(string file) => File.ReadAllText(Path.Combine(typeof(AndroidClozeScreenContractTests).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>().Single(attribute => attribute.Key == "NativeAndroidHeadRoot").Value!, file)).ReplaceLineEndings("\n");
}
