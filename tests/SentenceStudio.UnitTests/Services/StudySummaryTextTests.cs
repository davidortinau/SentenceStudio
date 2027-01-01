using System.Globalization;
using FluentAssertions;
using SentenceStudio.Resources.Strings;
using SentenceStudio.Services.Progress;
using Xunit;

namespace SentenceStudio.UnitTests.Services;

public sealed class StudySummaryTextTests
{
    private static StudySummaryText Say(VocabProgressSummary summary, string culture)
    {
        var info = CultureInfo.GetCultureInfo(culture);
        return StudySummaryText.From(summary, key => AppResources.ResourceManager.GetString(key, info)!, info);
    }

    [Fact]
    public void Met_IsEveryWord_AndNumbersAreGroupedAsTheLocaleDoes()
    {
        var summary = new VocabProgressSummary(800, 100, 0, 8, 376, 0.844);
        summary.Met.Should().Be(1284);
        Say(summary, "en-US").Should().Be(new StudySummaryText("1,284 met", "376 known", "84% accuracy over 7 days",
            "1,284 words met, 376 known, 84% accuracy over 7 days"));
        Say(summary, "ko-KR").Should().Be(new StudySummaryText("만난 단어 1,284개", "아는 단어 376개", "7일 정확도 84%",
            "만난 단어 1,284개, 아는 단어 376개, 7일 정확도 84%"));
        Say(summary, "de-DE").Met.Should().StartWith("1.284");
    }

    [Fact]
    public void OneWord_IsSingular_AndWithNothingAnsweredRightThereIsNoAccuracy()
    {
        Say(new(1, 0, 0, 0, 0, 0), "en-US").Should().Be(new StudySummaryText("1 met", "0 known", null, "1 word met, 0 known"));
        Say(new(0, 0, 0, 0, 0, 0), "en-US").Spoken.Should().Be("0 words met, 0 known");
    }
}
