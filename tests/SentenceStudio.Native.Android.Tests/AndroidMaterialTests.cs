using System.Collections.Immutable;
using System.Reflection;

namespace SentenceStudio.Native.Android.Tests;

/// <summary>
/// The page that brings in what an activity needs (AndroidSliceShell.Material.cs). Its rules are run as code;
/// the Compose shell cannot be loaded off a device, so its source is read. What can be added is the shared MaterialAdding's.
/// </summary>
public sealed class AndroidMaterialTests
{
    private static NativeActivityLaunch Launch(string route, string? planItem = null) =>
        new(route, "owner", new(2027, 1, 1), planItem, ["before"], "skill", [], false, "before");

    [Theory]
    [InlineData(NativeActivityCatalog.VocabularyMatching, 2)]
    [InlineData(NativeActivityCatalog.WordAssociation, 2)]
    [InlineData(NativeActivityCatalog.Cloze, 1)]
    public void TheActivityOpensAgainWithWhatWasMade(string route, int taken)
    {
        ImmutableArray<string> made = ["one", "two"];
        var again = AndroidMaterialRules.Again(Launch(route), made);
        Assert.Equal(made.Take(taken), again.ResourceIds);
        Assert.Equal(("one", "skill", route), (again.TimerResourceId, again.SkillId, again.Route));
    }

    [Fact]
    public void APlanStepKeepsItsOwnLaunch()
    {
        var step = Launch(NativeActivityCatalog.Cloze, "step");
        Assert.Same(step, AndroidMaterialRules.Again(step, ["one"]));
    }

    [Theory]
    [InlineData(700, 1, 7)]
    [InlineData(300, 1, 6)]
    [InlineData(115, 1, 1)]
    [InlineData(450, 2, 3)]
    public void AFieldHasFewerLinesWhereTheKeyboardLeavesLittle(double room, double textScale, int lines) =>
        Assert.Equal(lines, AndroidMaterialRules.Lines(7, room, textScale));

    [Theory]
    // Both are in view already.
    [InlineData(200, 200, 0, 400, null)]
    // The button was under the keyboard.
    [InlineData(300, 200, 0, 400, 100)]
    // With no room for both, the field counts.
    [InlineData(300, 200, 0, 120, 300)]
    // It was above the page.
    [InlineData(100, 200, 250, 400, 100)]
    public void TheFieldInUseStandsOverTheKeyboardWithItsButton(double top, double height, double scrolled, double room, int? place) =>
        Assert.Equal(place, (int?)AndroidMaterialRules.ScrollTo(top, height, scrolled, room));

    [Theory]
    [InlineData("VocabularyMatching => _matching")]
    [InlineData("Cloze => _cloze")]
    [InlineData("Translation => _translation")]
    [InlineData("Writing => _writing")]
    [InlineData("WordAssociation => _wordAssociation")]
    [InlineData("Shadowing => _shadowing")]
    [InlineData("DailyReview or NativeActivityCatalog.Conjugation => _dailyReview")]
    [InlineData("MinimalPairs when _minimalPairs")]
    public void TheActivitiesThatPracticeWordsAreAsked(string activity) =>
        Assert.Contains("NativeActivityCatalog." + activity, SourceSlice.Between(Steps, "private bool IsActivityEmpty(", "private void FollowEmptyPage("));

    [Fact]
    public void ThePicker_TheQuiz_AndTheActivities_DrawIt()
    {
        Assert.Contains("MaterialFor(picker) is { } material ? MaterialSheet(material, palette) : RenderResourcePicker(picker, palette)", Source("AndroidSliceShell.Compose.cs"));
        Assert.Contains("if (MaterialFor(_quizLaunch) is { } material)", Source("AndroidSliceShell.Quiz.Compose.cs"));
        Assert.Contains("MaterialFor(_activityScope) is { } material", Source("AndroidSliceShell.Activities.cs"));
        Assert.Contains("FollowEmptyPage();", SourceSlice.Between(Source("AndroidSliceShell.cs"), "private void ApplyPublishedState(", "private void Post("));
    }

    [Fact]
    public void ASecondTapAddsNothing_AndNothingIsReadOrAddedOnTheThreadThatDraws()
    {
        var add = SourceSlice.Between(Steps, "private void AddMaterial(", "private void EndAdding(");
        Assert.Contains("if (IsAddingMaterial || ", add);
        Assert.Contains("await Task.Run(() => add(adding, _lifetime.Token));", add);
        // Back stays there while something is added.
        Assert.DoesNotContain("Execute(", add);
        Assert.Contains("var found = await Task.Run(", SourceSlice.Between(Steps, "private void FollowEmptyPage(", "private void PickMaterialLevel("));
    }

    [Fact]
    public void AnotherAccountSeesNothingOfIt_AndAPageThatWasLeftIsNotOpenedAgain()
    {
        Assert.Contains("ResetMaterial();", SourceSlice.Between(Source("AndroidSliceShell.StudyBoard.cs"), "private void ResetStudyBoard(", "private void SelectStudyFocus("));
        Assert.Matches(@"if \(!ReferenceEquals\(_addingFor, page\)\)\s+return;", SourceSlice.Between(Steps, "private void EndAdding(", "private void GoOnWith("));
        Assert.Contains("ReferenceEquals(_emptyPage?.Shown, quiz)", Steps);
        Assert.Contains("if (ReferenceEquals(_activityScope, shown))", Steps);
    }

    private static string Steps => Source("AndroidSliceShell.Material.cs");

    private static string Source(string file) => File.ReadAllText(Path.Combine(typeof(AndroidMaterialTests).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>().Single(attribute => attribute.Key == "NativeAndroidHeadRoot").Value!, file)).ReplaceLineEndings("\n");
}
