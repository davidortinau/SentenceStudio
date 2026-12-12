using System.Runtime.CompilerServices;

namespace SentenceStudio.Native.iOS.Tests;

// Issue 443: a busy action (Submit being graded, the prompt playing) must not disable the typed
// answer field, because a disabled field gives up the keyboard.
public sealed class NativeQuizKeyboardContractTests
{
    [Fact]
    public void TypedAnswerField_StaysEnabledThroughABusyAction()
    {
        var source = File.ReadAllText(Path.GetFullPath(Path.Combine(
            Path.GetDirectoryName(CurrentFile())!,
            "../../src/SentenceStudio.Native.iOS/Views/Activities/QuizComponent.cs")));
        var answer = SourceSlice.Between(source, "private void TextAnswer(", "var submit = QuizPrimary(");
        var field = SourceSlice.From(answer, "ActivityParts.Field(NativeAccess.QuizAnswer");
        var enabledArgument = SourceSlice.Between(field, "controller.SubmitQuizText,", "focused:");

        Assert.Contains("state.Phase == NativePhase.Ready && state.CanSubmit", enabledArgument);
        Assert.DoesNotContain("busy", enabledArgument);
    }

    [Fact]
    public void TypedAnswerSubmit_StillWaitsForABusyAction()
    {
        var source = File.ReadAllText(Path.GetFullPath(Path.Combine(
            Path.GetDirectoryName(CurrentFile())!,
            "../../src/SentenceStudio.Native.iOS/Views/Activities/QuizComponent.cs")));
        var answer = SourceSlice.From(source, "private void TextAnswer(");
        var submit = SourceSlice.Between(answer, "var submit = QuizPrimary(", "var row = ");
        Assert.Contains("!busy &&", submit);
    }

    private static string CurrentFile([CallerFilePath] string path = "") => path;
}
