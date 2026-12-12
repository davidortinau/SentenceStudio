using System.Runtime.CompilerServices;
using System.Xml.Linq;

namespace SentenceStudio.Native.iOS.Tests;

public sealed class NativeQuizFeedbackContractTests
{

    [Theory]
    [InlineData("AppResources.resx")]
    [InlineData("AppResources.ko.resx")]
    public void GradedFeedbackAndMasteredCopyExistInBothLocales(string file)
    {
        var stringsPath = Path.GetFullPath(Path.Combine(
            Path.GetDirectoryName(CurrentFile())!,
            "../../src/SentenceStudio.Shared/Resources/Strings", file));
        var resources = XDocument.Load(stringsPath).Descendants("data").ToArray();
        foreach (var key in new[]
        {
            "NativeVocabQuiz_FuzzyFeedback", "NativeVocabQuiz_CorrectFeedback",
            "NativeVocabQuiz_IncorrectFeedback", "NativeVocabQuiz_Mnemonic",
            "NativeVocabQuiz_SentenceTargetUnconfirmed",
            "NativeVocabQuiz_SentenceGradeUnavailable",
            "VocabQuiz_TargetWordFeedback", "VocabQuiz_Mastered",
            "Common_Correct", "Common_Incorrect"
        })
            Assert.True(resources.Any(item =>
                    item.Attribute("name")?.Value == key
                    && !string.IsNullOrWhiteSpace(item.Element("value")?.Value)),
                $"{file} lacks {key}");
        var unconfirmed = resources.Single(item =>
            item.Attribute("name")?.Value == "NativeVocabQuiz_SentenceTargetUnconfirmed")
            .Element("value")?.Value;
        Assert.NotNull(unconfirmed);
        Assert.Contains("{0}", unconfirmed);
    }

    [Fact]
    public void SentenceCard_AfterAFailedSaveOnlyTheSavesRetryReadsRetry()
    {
        // Issue 619: with the save's Retry under the card, the grade button keeps its
        // ordinary text so the screen does not hold two buttons named Retry.
        var source = ReadHead("Views/Activities/QuizComponent.cs");
        var start = source.IndexOf("\"native.quiz.sentence.grade\"", StringComparison.Ordinal);
        Assert.True(start >= 0);
        var button = source[start..(start + 260)];
        Assert.Contains("state.SentenceGradeButtonIsRetry ? NativeText.Retry", button);
        Assert.DoesNotContain("allUnavailable", button);
    }

    private static string FeatureSource() => File.ReadAllText(
        Path.GetFullPath(Path.Combine(
            Path.GetDirectoryName(CurrentFile())!,
            "../../src/SentenceStudio.Native.iOS/Features/Quiz/QuizQuestionView.cs")));

    private static string ReadHead(string file) => File.ReadAllText(
        Path.GetFullPath(Path.Combine(
            Path.GetDirectoryName(CurrentFile())!,
            "../../src/SentenceStudio.Native.iOS", file)));

    private static string CurrentFile([CallerFilePath] string file = "") => file;
}
