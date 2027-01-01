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
    private const string Again = "AndroidSliceShell.DailyReview.Again.Compose.cs";
    private const string Screen = "AndroidSliceShell.ActivityScreen.Compose.cs";
    private const string Line = "AndroidSliceShell.TypingLine.Compose.cs";
    private const string Parts = "AndroidSliceShell.AnswerParts.Compose.cs";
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
        var line = Source(Line);
        Assert.Contains("new BasicTextField(draft.Value, value => TypeOnLine(draft, value, submit), enabled: enabled, singleLine: !wraps)", line);
        // No activity's own state is read where the text is drawn.
        Assert.DoesNotContain("DailyReview", line);
        // The field's text is replaced only for another field, so a phrase that arrives while typing never cuts a syllable.
        var commands = Source(Commands);
        var publish = SourceSlice.Between(commands, "private void PublishDailyReview(", "private bool SyncDailyReviewDraft()");
        Assert.True(publish.IndexOf("if (field == _dailyReviewField)\n            return;", StringComparison.Ordinal)
            is > 0 and var kept && kept < publish.IndexOf("DailyReviewDraft = new(", StringComparison.Ordinal));
        // A syllable the keyboard ends after the answer is sent goes to the text of the field it was typed in, not to the next field's.
        Assert.Contains("_dailyReviewField, DailyReviewDraft, wraps: sentence, again: state.Answer.MustRetype", typed);
        Assert.DoesNotContain("DailyReviewDraft.Value =", commands + typed);
        Assert.Contains("? new Column { Modifier.FillMaxWidth(), line } : new Box { Modifier.FillMaxWidth(), line };", line);
        var command = SourceSlice.Between(commands, "private void DailyReviewCommand(", "private async Task RunDailyReviewAsync(");
        Assert.Contains("SyncDailyReviewDraft();", command);
        // Back stays available while a sentence is graded.
        Assert.DoesNotContain("Execute(", command);
    }

    [Fact]
    public void EveryAnswerIsTypedOnOneLargeLine_WithoutAutocorrect_AndReturnSendsIt()
    {
        var line = SourceSlice.Between(Source(Line), "private ComposableNode TypingLine(", "return again ||");
        Assert.Contains("Java.Lang.Boolean.False", line);
        Assert.Contains("AndroidX.Compose.ImeAction.Done", line);
        Assert.Contains("KeyboardActionsHelper.Create(onDone: submit)", line);
        Assert.Contains("id + \".rule\"", line);
        // The one field there is; squares only show a word.
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(
            string.Concat(new[] { Commands, Layout, Typed, Shown, Chapters, Again, Screen, Line, Parts, Squares }.Select(Source)), "new (Basic|Outlined)?TextField\\("));
        // In a sentence, which wraps, a hardware Return is a line break: it sends, and never stays in the text.
        var typing = SourceSlice.Between(Source(Line), "private static void TypeOnLine(", "private static TextFieldValue TypedOnLine(");
        Assert.Contains("submit();", typing);
        Assert.Contains("CheckDailyReview, palette);", Source(Typed));
        Assert.Contains("ReplaceLineEndings(\" \")", typing);
    }

    [Fact]
    public void AnAnsweredChoiceKeepsItsColours_AndSaysRightOrWrongInWords()
    {
        var choice = SourceSlice.Between(Source(Parts), "private static ComposableNode ActivityChoice(", "private List<ComposableNode> AnswerChoices(");
        Assert.Contains("disabledContainerColor: palette.Elevated, disabledContentColor: palette.Text", choice);
        var option = SourceSlice.Between(Source(Parts), "private ComposableNode AnswerOption(", "// ---- Sound");
        Assert.Contains("\"DailyReview_Correct\"", option);
        Assert.Contains("\"DailyReview_YourChoice\"", option);
        Assert.Contains("JoinSaid(\", \", asksWord ? word : meaning, answered ? asksWord ? meaning : word : null, mark)", option);
        var forms = SourceSlice.Between(Source(Shown), "private List<ComposableNode> DailyReviewForms(", "// ---- Saying it");
        foreach (var key in new[] { "DailyReview_Selected", "DailyReview_RealForm", "DailyReview_ShouldBe", "DailyReview_FormOfOther", "DailyReview_YourChoice" })
            Assert.Contains($"\"{key}\"", forms);
    }

    [Fact]
    public void AMissedAnswerStandsOverTheRightOne_AndSquaresAreMarkedByTheirLineToo()
    {
        var answered = SourceSlice.Between(Source(Parts), "private List<ComposableNode> MissedAnswerRows(", "private List<ComposableNode> FlatAnswer(");
        var rows = new[] { "\"DailyReview_YouWrote\", SquaresOrLine(id + \".wrote\"", "\"DailyReview_CorrectAnswer\", SquaresOrLine(id + \".correct\"", "\"DailyReview_WriteIt\"" }
            .Select(row => answered.IndexOf(row, StringComparison.Ordinal)).ToArray();
        Assert.All(rows, position => Assert.True(position >= 0));
        Assert.Equal(rows.Order().ToArray(), rows);
        // On a phone on its side the same two stand beside each other over the field, whose place the keyboard never changes.
        var flat = SourceSlice.Between(Source(Parts), "private List<ComposableNode> FlatAnswer(", "private List<ComposableNode> CorrectedSentence(");
        Assert.True(flat.IndexOf("id + \".wrote\"", StringComparison.Ordinal) is > 0 and var wrote
            && wrote < flat.IndexOf("id + \".correct\"", StringComparison.Ordinal));
        Assert.Contains("NativeAdaptiveLayout.ActivityIsShort(WindowHeightDp, WindowFontScale)", Source(Typed));
        var squares = Source(Squares);
        Assert.Contains("dashed: marked && !filled && (tone == SquareTone.Wrong || cell.Text.Length == 0)", squares);
        // A row is one element that says the whole word; squares are never read one by one.
        Assert.Equal(3, squares.Split("ClearAndSetSemantics(spoken)").Length - 1);
    }

    [Fact]
    public void AChapterIsOnTheThemesOwnColours_AndTheFinishLeadsToTheNextStep()
    {
        Assert.Contains("page.Chapter ? place.Background(palette.Primary) : place", Source(Screen));
        var chapters = Source(Chapters);
        Assert.Contains("palette.Primary", SourceSlice.Between(Source(Screen), "private static ComposableNode ActivityChapterColumn(", "private ComposableNode ActivityChapterButton("));
        Assert.Contains("palette.OnPrimary", SourceSlice.Between(Source(Screen), "private ComposableNode ActivityMessage(", "// ---- Text"));
        // Left at a typed step, the start screen is still drawn whole on both sides of a tabletop's hinge.
        Assert.Contains("var types = state is { Types: true, IsStarting: false } && !_dailyReviewSwapping;", Source(Layout));
        // The start screen names no word: that would answer its first question.
        var start = SourceSlice.Between(chapters, "private ActivityPage DailyReviewStartPage(", "private ComposableNode DailyReviewAfter(");
        Assert.DoesNotContain("Candidates", start);
        Assert.Contains("state.IsResuming", start);
        var finish = SourceSlice.Between(chapters, "private ActivityPage DailyReviewFinishPage(", "private ComposableNode DailyReviewFinishWord(");
        Assert.Contains("state.Mode == DailyReviewMode.Session && NextPlanStep() is { } following", finish);
        Assert.Contains("OpenNextPlanStep(following)", finish);
        Assert.Contains("DailyReviewBackToStudy(primary: false)", finish);
    }

    [Fact]
    public void YouAgainShowsItsPlacesInsteadOfTheField_AndEachOfThemStartsAtTheTop()
    {
        var content = SourceSlice.Between(Source(Layout), "private ActivityPage DailyReviewContent(", "private static List<ComposableNode> DailyReviewNotices(");
        Assert.True(content.IndexOf("if (state.ShowsPlaces)\n                    return DailyReviewAgainPage(", StringComparison.Ordinal)
            is > 0 and var places && places < content.IndexOf("DailyReviewTypedPage(", StringComparison.Ordinal)
            && places > content.IndexOf("if (review.Finished)", StringComparison.Ordinal));
        // The places and the sentence are one step, so its ID alone would keep the scroll of the places.
        Assert.Contains("{state.Step?.Id}:{state.ShowsPlaces}:", Source(Layout));
        var page = SourceSlice.Between(Source(Again), "private ActivityPage DailyReviewAgainPage(", "private Text DailyReviewAgainTitle(");
        Assert.Contains("presenter.UseInSentenceAsync(token)), true);", page);
        Assert.Contains("presenter.LaterAsync(token)), true, primary: false);", page);
        // One above the other in one column and at a large text size.
        Assert.Contains("!two || WindowFontScale > NativeAdaptiveLayout.ActivitySideBySideMaxTextScale ? [use, later]", page);
        Assert.Contains("semantics.Heading().ContentDescription(said)", Source(Again));
    }

    [Fact]
    public void APlaceIsOneButtonUntilItsMeaningIsThere_AndTheMeaningTakesTheSameLine()
    {
        var row = Source(Again)[Source(Again).IndexOf("private ComposableNode DailyReviewPlaceRow(", StringComparison.Ordinal)..];
        Assert.Contains("place.Meaning ?? DailyReviewWords[waits ? \"DailyReview_Translating\" : \"DailyReview_ShowTranslation\"]", row);
        Assert.Contains("JoinSaid(\", \", title, place.Sentence, meaning)", row);
        Assert.Contains("var asks = place.Meaning is null && state.TranslatingPlace is null;", row);
        Assert.Contains("presenter.TranslatePlaceAsync(index, token)", row);
        Assert.Contains("row.Semantics(mergeDescendants: true, semantics =>", row);
        Assert.Contains("place.Meaning is not null ? palette.Text : waits ? palette.SecondaryText : palette.PrimaryText", row);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(row, "id \\+ \"\\.meaning\""));
        Assert.Contains("Modifier.HeightIn(min: (float)(ActivityDp(18) * 1.5)),", row);
        Assert.Contains("SourceMark(place.Source, known: false, palette,", row);
    }

    [Fact]
    public void EveryControlHasTheSharedAutomationId()
    {
        var screen = string.Concat(new[] { Layout, Typed, Shown, Chapters, Again }.Select(Source));
        foreach (var field in typeof(NativeDailyReviewAccess).GetFields(BindingFlags.Public | BindingFlags.Static)
                     .Where(field => !field.Name.StartsWith("Quick", StringComparison.Ordinal)))
            Assert.Matches($@"NativeDailyReviewAccess\.{field.Name}\b", screen);
    }

    private static string Root => typeof(AndroidDailyReviewContractTests).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(attribute => attribute.Key == "NativeAndroidHeadRoot").Value!;

    private static string Source(string name) => File.ReadAllText(Path.Combine(Root, name)).Replace("\r\n", "\n");
}
