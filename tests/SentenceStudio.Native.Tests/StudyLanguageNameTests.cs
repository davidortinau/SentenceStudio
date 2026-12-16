using System.Globalization;
using System.Resources;
using SentenceStudio.Contracts.Profiles;

namespace SentenceStudio.Native.Tests;

// The iOS Study heading and its language menu show the study language in the display language
// (issue 857): every language a learner can study has its name in English and in Korean.
public sealed class StudyLanguageNameTests
{
    private static readonly ResourceManager Resources = new(
        "SentenceStudio.Resources.Strings.AppResources", typeof(LocalizationManager).Assembly);

    [Theory]
    [InlineData("Korean", "Korean", "한국어")]
    [InlineData("English", "English", "영어")]
    [InlineData("French", "French", "프랑스어")]
    [InlineData("German", "German", "독일어")]
    [InlineData("Spanish", "Spanish", "스페인어")]
    [InlineData("Japanese", "Japanese", "일본어")]
    [InlineData("Chinese", "Chinese", "중국어")]
    public void EachStudyLanguageHasAnEnglishAndKoreanName(string language, string english, string korean)
    {
        var key = "NativeVocabQuiz_Language_" + language;
        Assert.Equal(english, Resources.GetString(key, CultureInfo.GetCultureInfo("en")));
        Assert.Equal(korean, Resources.GetString(key, CultureInfo.GetCultureInfo("ko")));
    }

    [Fact]
    public void EveryTargetLanguageChoiceIsCovered()
    {
        foreach (var language in LearnerProfileOptions.TargetLanguages)
            Assert.NotNull(Resources.GetString("NativeVocabQuiz_Language_" + language,
                CultureInfo.GetCultureInfo("ko")));
    }

    // The Settings profile row names both languages in the display language, for every language
    // a profile can choose (it named only five, so Japanese and Chinese stayed English).
    [Theory]
    [InlineData("Japanese", "영어 → 일본어")]
    [InlineData("Chinese", "영어 → 중국어")]
    [InlineData("Korean", "영어 → 한국어")]
    public void TheSettingsProfileRowNamesBothLanguagesInKorean(string target, string expected)
    {
        var korean = CultureInfo.GetCultureInfo("ko");
        var row = Features.Settings.NativeProfileSummaryText.LanguagePair(
            "English", target, key => Resources.GetString(key, korean)!);
        Assert.Equal(expected, row);
    }
}
