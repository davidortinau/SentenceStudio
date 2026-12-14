using FluentAssertions;
using SentenceStudio.WebUI.Services;

namespace SentenceStudio.UI.Tests.Pages;

/// <summary>The dashboard Quick Start never tags words as a language they are not in (issue 809).</summary>
public class DashboardStarterPackTests
{
    [Theory]
    [InlineData("Spanish")]
    [InlineData("French")]
    [InlineData("")]
    [InlineData(null)]
    public void A_language_without_a_vetted_set_has_no_starter_words(string? language) =>
        DashboardStarterPack.ForLanguage(language).Should().BeNull();

    [Theory]
    [InlineData("Korean")]
    [InlineData("korean")]
    public void Korean_keeps_its_twenty_words_tagged_korean(string language)
    {
        var words = DashboardStarterPack.ForLanguage(language);

        words.Should().NotBeNull();
        words!.Should().HaveCount(20);
        words.Should().OnlyContain(word => word.Language == language
            && word.TargetLanguageTerm!.Any(c => c >= '가' && c <= '힣'));
        words[0].TargetLanguageTerm.Should().Be("안녕하세요");
        words[0].NativeLanguageTerm.Should().Be("Hello");
    }
}
