using System.Globalization;
using System.Text.RegularExpressions;

namespace SentenceStudio.UI.Tests.Pages;

/// <summary>
/// The vocabulary card's status badge is localized, so its tooltip (the title a mouse user
/// sees) has to be too. Rendering the page needs the whole data layer, so the page's source
/// is checked for the keys and the resource files for the Korean sentences.
/// </summary>
public sealed class VocabularyBadgeTooltipLocalizationTests
{
    private static readonly CultureInfo Korean = new("ko");
    private static readonly CultureInfo English = new("en");

    [Theory]
    [InlineData("Vocabulary_StatusTooltipKnown", "Mastered through practice and verified")]
    [InlineData("Vocabulary_StatusTooltipLearning", "Currently studying")]
    [InlineData("Vocabulary_StatusTooltipUnknown", "Not yet studied")]
    public void Status_tooltips_have_english_and_korean_text(string key, string english)
    {
        var manager = LocalizationManager.Instance;

        manager.GetString(key, English).Should().Be(english);

        var korean = manager.GetString(key, Korean);
        korean.Should().NotBe(key, "the key must exist in the Korean resources");
        korean.Should().NotBe(english);
        korean.Should().MatchRegex("[가-힣]");
    }

    [Fact]
    public void Grid_card_badges_take_their_tooltips_from_resources()
    {
        var source = ReadVocabularyPage();

        foreach (var sentence in new[] { "Mastered through practice and verified", "Currently studying", "Not yet studied" })
            source.Should().NotContain(sentence, "a tooltip sentence belongs in the resource files");

        source.Should().Contain("Vocabulary_StatusTooltipKnown");
        source.Should().Contain("Vocabulary_StatusTooltipLearning");
        source.Should().Contain("Vocabulary_StatusTooltipUnknown");
        // Both the Known and the other-status badge read the tooltip through the one method.
        Regex.Matches(source, @"title=""@GetStatusTooltip\(item\)""").Count.Should().Be(2);
    }

    [Fact]
    public void Toolbar_buttons_take_their_titles_from_resources()
    {
        var source = ReadVocabularyPage();

        source.Should().NotContain("title=\"Grid view\"");
        source.Should().NotContain("title=\"List view\"");
        source.Should().NotContain("title=\"Clear all filters\"");
    }

    private static string ReadVocabularyPage()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "AGENTS.md")))
            directory = directory.Parent;

        directory.Should().NotBeNull("the repository root should be locatable from the test output directory");
        return File.ReadAllText(Path.Combine(directory!.FullName, "src", "SentenceStudio.UI", "Pages", "Vocabulary.razor"));
    }
}
