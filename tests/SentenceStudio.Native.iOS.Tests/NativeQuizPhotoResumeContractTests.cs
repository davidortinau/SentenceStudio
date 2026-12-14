using System.Runtime.CompilerServices;

namespace SentenceStudio.Native.iOS.Tests;

/// <summary>
/// Issue 812: a resumed photo question kept its saved turn id, the head remembered it had already
/// reported that turn's photo drawn, and so never reported it again; the photo stayed hidden until
/// a second tap on the image toggle. Source contract: opening or closing the quiz forgets the
/// reported turn, the same place the autoplay turn is forgotten.
/// </summary>
public sealed class NativeQuizPhotoResumeContractTests
{
    [Fact]
    public void LeavingOrOpeningTheQuiz_ForgetsWhichTurnsPhotoWasReported()
    {
        var source = File.ReadAllText(Path.Combine(HeadPath, "App/AppController.Study.cs"));
        var start = source.IndexOf("private void CancelQuizTimers()", StringComparison.Ordinal);
        Assert.True(start >= 0);
        var end = source.IndexOf("\n    }", start, StringComparison.Ordinal);
        var body = source[start..end];
        Assert.Contains("_autoPlayTurnId = null;", body);
        Assert.Contains("_photoShownTurn = null;", body);
        // Opening a quiz and closing it both run it.
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(source, @"CancelQuizTimers\(\);").Count);
    }

    private static string HeadPath => Path.GetFullPath(Path.Combine(
        ThisDirectory(), "../../src/SentenceStudio.Native.iOS"));

    private static string ThisDirectory([CallerFilePath] string path = "") =>
        Path.GetDirectoryName(path)!;
}
