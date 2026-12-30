using System.Reflection;

namespace SentenceStudio.Native.Android.Tests;

/// <summary>
/// Daily Review and Conjugation on Android. The Compose code needs the Android workload, so its
/// wiring is read from source; the layout rules are run as code in NativeAdaptiveLayoutTests.
/// </summary>
public sealed class AndroidDailyReviewContractTests
{
    private const string Commands = "AndroidSliceShell.DailyReview.cs";
    private const string Layout = "AndroidSliceShell.DailyReview.Compose.cs";
    private const string Typed = "AndroidSliceShell.DailyReview.Typed.Compose.cs";
    private const string Shown = "AndroidSliceShell.DailyReview.Shown.Compose.cs";
    private const string Chapters = "AndroidSliceShell.DailyReview.Chapters.Compose.cs";
    private const string Squares = "AndroidSliceShell.WordSquares.Compose.cs";

    [Fact]
    public void BothRoutesOpenDrawExitAndRelease_AndSamReadsThem()
    {
        var activities = Source("AndroidSliceShell.Activities.cs");
        const string routes = "NativeActivityCatalog.DailyReview or NativeActivityCatalog.Conjugation";
        Assert.Contains($"case {routes}:\n                await OpenDailyReviewAsync(launch, cancellationToken);", activities);
        Assert.Contains($"{routes} => RenderDailyReview(palette),", activities);
        Assert.Contains($"case {routes}:\n                await ExitDailyReviewAsync(cancellationToken);", activities);
        Assert.Contains("ReleaseDailyReview();", activities);
        Assert.Contains("NativeActivityCatalog.DailyReview => \"Activity_DailyReview\",", activities);
        Assert.Contains("NativeActivityCatalog.Conjugation => \"Activity_Conjugation\",", activities);
        Assert.Contains($"{routes} => _dailyReview,", Source("AndroidSliceShell.Sam.cs"));
    }

    [Fact]
    public void LeavingTheAppStopsSoundAndRecording()
    {
        Assert.Contains("SuspendDailyReview();", SourceSlice.Between(Source("AndroidSliceShell.Foreground.cs"),
            "public void OnLeftForeground()", "public void OnReturnedToForeground()"));
        Assert.Contains("presenter.SuspendAsync(token)", Source(Commands));
    }

    [Fact]
    public void TypingNeverGoesThroughAPublish_AndTheDraftIsHandedOverBeforeACommand()
    {
        var typed = Source(Typed);
        Assert.Contains("new BasicTextField(draft.Value, value => TypeDailyReview(draft, value), enabled: enabled, singleLine: !sentence)", typed);
        // The field's text is replaced only for another field, so a phrase that arrives while typing never cuts a syllable.
        var commands = Source(Commands);
        var publish = SourceSlice.Between(commands, "private void PublishDailyReview(", "private bool SyncDailyReviewDraft()");
        Assert.True(publish.IndexOf("if (field == _dailyReviewField)\n            return;", StringComparison.Ordinal)
            is > 0 and var kept && kept < publish.IndexOf("DailyReviewDraft = new(", StringComparison.Ordinal));
        // A syllable the keyboard ends after the answer is sent goes to the text of the field it was typed in, not to the next field's.
        Assert.Contains("var (field, draft) = (_dailyReviewField, DailyReviewDraft);", typed);
        Assert.DoesNotContain("DailyReviewDraft.Value =", commands + typed);
        Assert.Contains("? new Column { Modifier.FillMaxWidth(), line } : new Box { Modifier.FillMaxWidth(), line };", typed);
        var command = SourceSlice.Between(commands, "private void DailyReviewCommand(", "private async Task RunDailyReviewAsync(");
        Assert.Contains("SyncDailyReviewDraft();", command);
        // Back stays available while a sentence is graded.
        Assert.DoesNotContain("Execute(", command);
    }

    [Fact]
    public void EveryAnswerIsTypedOnOneLargeLine_WithoutAutocorrect_AndReturnSendsIt()
    {
        var line = SourceSlice.Between(Source(Typed), "private ComposableNode DailyReviewTypingLine(", "return state.Answer.MustRetype ?");
        Assert.Contains("Java.Lang.Boolean.False", line);
        Assert.Contains("AndroidX.Compose.ImeAction.Done", line);
        Assert.Contains("KeyboardActionsHelper.Create(onDone: CheckDailyReview)", line);
        Assert.Contains("NativeDailyReviewAccess.Input + \".rule\"", line);
        // The one field there is; squares only show a word.
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(
            string.Concat(new[] { Commands, Layout, Typed, Shown, Chapters, Squares }.Select(Source)), "new (Basic|Outlined)?TextField\\("));
        // In a sentence, which wraps, a hardware Return is a line break: it sends, and never stays in the text.
        var typing = SourceSlice.Between(Source(Commands), "private void TypeDailyReview(", "private void CheckDailyReview()");
        Assert.Contains("CheckDailyReview();", typing);
        Assert.Contains("ReplaceLineEndings(\" \")", typing);
    }

    [Fact]
    public void AnAnsweredChoiceKeepsItsColours_AndSaysRightOrWrongInWords()
    {
        var choice = SourceSlice.Between(Source(Layout), "private static ComposableNode DailyReviewChoice(", "// ---- Buttons");
        Assert.Contains("disabledContainerColor: palette.Elevated, disabledContentColor: palette.Text", choice);
        var option = SourceSlice.Between(Source(Shown), "private ComposableNode DailyReviewOptionRow(", "// ---- Why it changes");
        Assert.Contains("\"DailyReview_Correct\"", option);
        Assert.Contains("\"DailyReview_YourChoice\"", option);
        Assert.Contains("DailyReviewJoin(\", \", option.Text, state.IsAnswered ? option.Note : null, mark)", option);
        var forms = SourceSlice.Between(Source(Shown), "private List<ComposableNode> DailyReviewForms(", "// ---- Saying it");
        foreach (var key in new[] { "DailyReview_Selected", "DailyReview_RealForm", "DailyReview_ShouldBe", "DailyReview_FormOfOther", "DailyReview_YourChoice" })
            Assert.Contains($"\"{key}\"", forms);
    }

    [Fact]
    public void AMissedAnswerStandsOverTheRightOne_AndSquaresAreMarkedByTheirLineToo()
    {
        var answered = SourceSlice.Between(Source(Typed), "private List<ComposableNode> DailyReviewAnswered(", "private List<ComposableNode> DailyReviewFlatAnswer(");
        var rows = new[] { "\"DailyReview_YouWrote\", SquaresOrLine(id + \".wrote\"", "\"DailyReview_CorrectAnswer\", SquaresOrLine(id + \".correct\"", "\"DailyReview_WriteIt\"" }
            .Select(row => answered.IndexOf(row, StringComparison.Ordinal)).ToArray();
        Assert.All(rows, position => Assert.True(position >= 0));
        Assert.Equal(rows.Order().ToArray(), rows);
        // On a phone on its side the same two stand beside each other over the field, whose place the keyboard never changes.
        var flat = SourceSlice.Between(Source(Typed), "private List<ComposableNode> DailyReviewFlatAnswer(", "private ComposableNode DailyReviewTypingLine(");
        Assert.True(flat.IndexOf("id + \".wrote\"", StringComparison.Ordinal) is > 0 and var wrote
            && wrote < flat.IndexOf("id + \".correct\"", StringComparison.Ordinal));
        Assert.Contains("NativeAdaptiveLayout.DailyReviewIsShort(WindowHeightDp, WindowFontScale)", Source(Typed));
        var squares = Source(Squares);
        Assert.Contains("dashed: marked && !filled && (tone == SquareTone.Wrong || cell.Text.Length == 0)", squares);
        // A row is one element that says the whole word; squares are never read one by one.
        Assert.Equal(3, squares.Split("ClearAndSetSemantics(spoken)").Length - 1);
    }

    [Fact]
    public void AChapterIsOnTheThemesOwnColours_AndTheFinishLeadsToTheNextStep()
    {
        Assert.Contains("page.Chapter ? place.Background(palette.Primary) : place", Source(Layout));
        var chapters = Source(Chapters);
        Assert.Contains("palette.Primary", SourceSlice.Between(chapters, "private static ComposableNode DailyReviewChapterColumn(", "private ComposableNode DailyReviewChapterButton("));
        Assert.Contains("palette.OnPrimary", SourceSlice.Between(chapters, "private ComposableNode DailyReviewMessage(", "// ---- Start"));
        // Left at a typed step, the start screen is still drawn whole on both sides of a tabletop's hinge.
        Assert.Contains("var types = state is { Types: true, IsStarting: false } && !_dailyReviewSwapping;", Source(Layout));
        // The start screen names no word: that would answer its first question.
        var start = SourceSlice.Between(chapters, "private DailyReviewPage DailyReviewStartPage(", "private ComposableNode DailyReviewAfter(");
        Assert.DoesNotContain("Candidates", start);
        Assert.Contains("state.IsResuming", start);
        var finish = SourceSlice.Between(chapters, "private DailyReviewPage DailyReviewFinishPage(", "private ComposableNode DailyReviewFinishWord(");
        Assert.Contains("state.Mode == DailyReviewMode.Session && NextPlanStep() is { } following", finish);
        Assert.Contains("OpenNextPlanStep(following)", finish);
        Assert.Contains("DailyReviewBackToStudy(primary: false)", finish);
    }

    [Fact]
    public void EveryControlHasTheSharedAutomationId()
    {
        var screen = string.Concat(new[] { Layout, Typed, Shown, Chapters }.Select(Source));
        // The design revision took these off the screen: the returning words' card, the pick's, and playing the recording alone.
        string[] gone = [nameof(NativeDailyReviewAccess.Returning), nameof(NativeDailyReviewAccess.Pick), nameof(NativeDailyReviewAccess.PlayMine)];
        foreach (var field in typeof(NativeDailyReviewAccess).GetFields(BindingFlags.Public | BindingFlags.Static)
                     .Where(field => !field.Name.StartsWith("Quick", StringComparison.Ordinal)))
            if (gone.Contains(field.Name))
                Assert.DoesNotMatch($@"NativeDailyReviewAccess\.{field.Name}\b", screen);
            else
                Assert.Matches($@"NativeDailyReviewAccess\.{field.Name}\b", screen);
    }

    private static string Root => typeof(AndroidDailyReviewContractTests).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(attribute => attribute.Key == "NativeAndroidHeadRoot").Value!;

    private static string Source(string name) => File.ReadAllText(Path.Combine(Root, name)).Replace("\r\n", "\n");
}
