using System.Runtime.CompilerServices;
using System.Xml.Linq;
using SentenceStudio.Native;

namespace SentenceStudio.Native.iOS.Tests;

public sealed class NativeQuizDetailsContractTests
{

    [Theory]
    [InlineData("AppResources.resx")]
    [InlineData("AppResources.ko.resx")]
    public void LearningDetailsMetrics_HaveBothSupportedLocales(string file)
    {
        var path = Path.GetFullPath(Path.Combine(
            Path.GetDirectoryName(CurrentFile())!,
            "../../src/SentenceStudio.Shared/Resources/Strings", file));
        var resources = XDocument.Load(path).Descendants("data").ToArray();
        var keys = new[]
        {
            "NativeVocabQuiz_Details_TotalAttempts",
            "NativeVocabQuiz_Details_CorrectAttempts",
            "NativeVocabQuiz_Details_CurrentStreak",
            "NativeVocabQuiz_Details_ProductionInStreak",
            "NativeVocabQuiz_Details_EffectiveStreak",
            "NativeVocabQuiz_Details_MasteryScore",
            "NativeVocabQuiz_Details_SrsSchedule",
            "VocabWordEdit_NextReviewLabel",
            "NotScheduled",
            "NativeVocabQuiz_Details_ReviewInterval",
            "NativeVocabQuiz_Details_Days",
            "NativeVocabQuiz_Details_EaseFactor",
            "NativeVocabQuiz_Details_IsDueForReview",
            "NativeVocabQuiz_Details_QuizContext",
            "NativeVocabQuiz_Details_QuizMode",
            "NativeVocabQuiz_Details_TextMode",
            "NativeVocabQuiz_Details_MultipleChoiceMode",
            "NativeVocabQuiz_Details_DueOnly",
            "NativeVocabQuiz_Details_WhyMode",
            "NativeVocabQuiz_Details_RecognitionDemonstrations",
            "VocabQuiz_LearningDetails",
            "Accuracy",
            "Yes",
            "No",
            "Coach_Hint_Unknown"
        };
        var missing = keys.Where(key => !resources.Any(item =>
            item.Attribute("name")?.Value == key
            && !string.IsNullOrWhiteSpace(item.Element("value")?.Value))).ToArray();
        Assert.Empty(missing);
    }

    private static string Source(string name) => File.ReadAllText(
        Path.GetFullPath(Path.Combine(
            Path.GetDirectoryName(CurrentFile())!,
            "../../src/SentenceStudio.Native.iOS", name)));

    private static string CurrentFile([CallerFilePath] string file = "") => file;
}
