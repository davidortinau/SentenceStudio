using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Data;
using SentenceStudio.Shared.Models;
using SentenceStudio.WebUI.Services;
using SentenceStudio.UI.Tests.Activities;
using VocabularyPage = SentenceStudio.WebUI.Pages.Vocabulary;

namespace SentenceStudio.UI.Tests.Pages;

/// <summary>
/// The vocabulary card's status badge is localized, so its tooltip (the title a mouse user
/// sees) has to be too. The rendered cases draw the page on scratch SQLite and read each badge's
/// title; the source and resource cases below pin the keys and the Korean sentences.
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

    private static readonly string[] EnglishTooltips =
        ["Mastered through practice and verified", "Currently studying", "Not yet studied"];

    [Fact]
    public async Task InKorean_EachGridBadgesTooltip_IsKorean_AndMatchesItsStatus()
    {
        await using var fixture = await VocabularyStatusBadgeLocalizationTests.SeededFixtureAsync();
        var (id, page) = await fixture.Renderer.RenderAsync<VocabularyPage>();
        await VocabularyStatusBadgeLocalizationTests.ShowRowsAsync(fixture, id, page);

        // Each tooltip sits on the badge that says the same status.
        TitledSpanTexts(fixture, id, "연습을 통해 익히고 확인된 단어").Should().Equal("알고 있음");
        TitledSpanTexts(fixture, id, "현재 학습 중").Should().Equal("학습 중");
        TitledSpanTexts(fixture, id, "아직 학습하지 않음").Should().Equal("모름");
        TitledSpanTexts(fixture, id, EnglishTooltips).Should().BeEmpty("no tooltip is left in English");
    }

    [Fact]
    public async Task InEnglish_EachGridBadgesTooltip_IsUnchanged()
    {
        await using var fixture = await VocabularyStatusBadgeLocalizationTests.SeededFixtureAsync("en");
        var (id, page) = await fixture.Renderer.RenderAsync<VocabularyPage>();
        await VocabularyStatusBadgeLocalizationTests.ShowRowsAsync(fixture, id, page);

        TitledSpanTexts(fixture, id, "Mastered through practice and verified").Should().Equal("Known");
        TitledSpanTexts(fixture, id, "Currently studying").Should().Equal("Learning");
        TitledSpanTexts(fixture, id, "Not yet studied").Should().Equal("Unknown");
    }

    [Theory]
    [InlineData("ko", "그리드 보기", "목록 보기")]
    [InlineData("en", "Grid view", "List view")]
    public async Task ViewToggleButtons_TakeTheirTitles_FromTheInterfaceLanguage(string culture, string grid, string list)
    {
        await using var fixture = await VocabularyStatusBadgeLocalizationTests.SeededFixtureAsync(culture);
        var (id, _) = await fixture.Renderer.RenderAsync<VocabularyPage>();

        fixture.Renderer.ElementTexts(id, "button", "title", t => t == grid).Should().HaveCount(1);
        fixture.Renderer.ElementTexts(id, "button", "title", t => t == list).Should().HaveCount(1);
        if (culture == "ko")
            fixture.Renderer.ElementTexts(id, "button", "title", t => t is "Grid view" or "List view").Should().BeEmpty();
    }

    [Fact]
    public async Task InKorean_TheClearFiltersButton_HasAKoreanTitle()
    {
        await using var fixture = await VocabularyStatusBadgeLocalizationTests.SeededFixtureAsync();
        var (id, page) = await fixture.Renderer.RenderAsync<VocabularyPage>();
        // The button is drawn only while a filter is applied.
        Members.Set(page, "searchQuery", "status:learning");
        await fixture.Renderer.InvokeAsync(page, "StateHasChanged");

        fixture.Renderer.ElementTexts(id, "button", "title", t => t == "모든 필터 지우기").Should().HaveCount(1);
        fixture.Renderer.ElementTexts(id, "button", "title", t => t == "Clear all filters").Should().BeEmpty();
    }

    // A word the learner marked Known may have no practice, so its tooltip claims none.
    [Theory]
    [InlineData("en", "Marked as known by you", "Mastered through practice and verified", "Known")]
    [InlineData("ko", "직접 아는 단어로 표시함", "연습을 통해 익히고 확인된 단어", "알고 있음")]
    public async Task AKnownWord_GetsATooltipThatSaysWhoDecided(string culture, string byMark, string byPractice, string badge)
    {
        await using var fixture = await VocabularyStatusBadgeLocalizationTests.SeededFixtureAsync(culture);
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var (_, words) = await fixture.SeedResourceAsync(ActivityPageFixture.OwnerA, ("넷", "four"));
            db.VocabularyProgresses.Add(new VocabularyProgress
            {
                VocabularyWordId = words[0].Id, UserId = ActivityPageFixture.OwnerA,
                VerificationState = VerificationStatus.Confirmed, MasteryScore = 0f
            });
            await db.SaveChangesAsync();
        }
        var (id, page) = await fixture.Renderer.RenderAsync<VocabularyPage>();
        await VocabularyStatusBadgeLocalizationTests.ShowRowsAsync(fixture, id, page);

        // The word marked Known and the word that reached Known by score each have their own.
        TitledSpanTexts(fixture, id, byMark).Should().Equal(badge);
        TitledSpanTexts(fixture, id, byPractice).Should().Equal(badge);
    }

    private static List<string> TitledSpanTexts(ActivityPageFixture fixture, int pageId, params string[] titles) =>
        fixture.Renderer.ElementTexts(pageId, "span", "title", t => titles.Contains(t));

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
