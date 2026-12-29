using System.Reflection;

namespace SentenceStudio.Native.Android.Tests;

/// <summary>
/// Daily Review and Conjugation on Android. The Compose code needs the Android workload, so its
/// wiring is read from source; the layout rules are run as code in NativeAdaptiveLayoutTests.
/// </summary>
public sealed class AndroidDailyReviewContractTests
{
    private const string Screen = "AndroidSliceShell.DailyReview.Compose.cs";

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
        Assert.Contains("presenter.SuspendAsync(token)", Source(Screen));
    }

    [Fact]
    public void TypingNeverGoesThroughAPublish_AndTheDraftIsHandedOverBeforeACommand()
    {
        var screen = Source(Screen);
        Assert.Contains("new OutlinedTextField(DailyReviewDraft, enabled: enabled, singleLine: true)", screen);
        // The field's text is replaced only for another field, so a phrase that arrives while typing never cuts a syllable.
        var publish = SourceSlice.Between(screen, "private void PublishDailyReview(", "private bool SyncDailyReviewDraft()");
        Assert.True(publish.IndexOf("if (field == _dailyReviewField)\n            return;", StringComparison.Ordinal)
            is > 0 and var kept && kept < publish.IndexOf("DailyReviewDraft = new(", StringComparison.Ordinal));
        // A syllable the keyboard ends after the answer is sent stays out of the field for retyping it.
        Assert.DoesNotContain("DailyReviewDraft.Value =", screen);
        Assert.Contains("? new Column { Modifier.FillMaxWidth(), input } : new Box { Modifier.FillMaxWidth(), input };", screen);
        var command = SourceSlice.Between(screen, "private void DailyReviewCommand(", "private async Task RunDailyReviewAsync(");
        Assert.Contains("SyncDailyReviewDraft();", command);
        // Back stays available while a sentence is graded.
        Assert.DoesNotContain("Execute(", command);
    }

    [Fact]
    public void AnAnsweredChoiceKeepsItsColours_AndSaysRightOrWrongInWords()
    {
        var screen = Source(Screen);
        var choice = SourceSlice.Between(screen, "private static ComposableNode DailyReviewChoice(", "private DailyReviewParts DailyReviewFinish(");
        Assert.Contains("disabledContainerColor: fill, disabledContentColor: palette.Text", choice);
        var mark = SourceSlice.Between(screen, "DailyReviewMark(NativeDailyReviewState state,", "private static Icon DailyReviewMarkIcon(");
        Assert.Contains("DailyReview_Correct", mark);
        Assert.Contains("DailyReview_YourChoice", mark);
        Assert.Equal(2, screen.Split("DailyReviewJoin(\" · \", mark?.Word").Length - 1);
    }

    [Fact]
    public void EveryControlHasTheSharedAutomationId()
    {
        var screen = Source(Screen);
        foreach (var field in typeof(NativeDailyReviewAccess).GetFields(BindingFlags.Public | BindingFlags.Static)
                     .Where(field => !field.Name.StartsWith("Quick", StringComparison.Ordinal)))
            Assert.Contains($"NativeDailyReviewAccess.{field.Name}", screen);
    }

    private static string Root => typeof(AndroidDailyReviewContractTests).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(attribute => attribute.Key == "NativeAndroidHeadRoot").Value!;

    private static string Source(string name) => File.ReadAllText(Path.Combine(Root, name)).Replace("\r\n", "\n");
}
