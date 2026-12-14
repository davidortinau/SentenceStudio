using System.Collections;
using System.Reflection;
using Microsoft.AspNetCore.Components.Web.Virtualization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using SentenceStudio.Data;
using SentenceStudio.Models;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;
using SentenceStudio.WebUI.Services;
using VocabularyPage = SentenceStudio.WebUI.Pages.Vocabulary;

namespace SentenceStudio.UI.Tests.Activities;

/// <summary>
/// Issue 404: the web/MAUI Vocabulary page drew each row's status badge, and the search box's
/// status suggestions, from the English words the page compares internally. With the interface
/// in Korean a learner read Known, Learning and Unknown in English.
/// </summary>
public sealed class VocabularyStatusBadgeLocalizationTests
{
    private static readonly string[] EnglishStatusWords = ["Known", "Learning", "Unknown"];

    [Theory]
    [InlineData("grid")]
    [InlineData("list")]
    public async Task InKorean_EachRowsStatusBadge_IsKorean(string viewMode)
    {
        await using var fixture = await SeededFixtureAsync();
        var (id, page) = await fixture.Renderer.RenderAsync<VocabularyPage>();
        Members.Set(page, "viewMode", viewMode);
        await ShowRowsAsync(fixture, id, page);

        var badges = BadgeTexts(fixture.Renderer, id);

        badges.Should().Contain(["알고 있음", "학습 중", "모름"], "each row says its status in the interface language");
        badges.Should().NotContain(EnglishStatusWords);
        // A badge with nothing computed in it is rendered as markup, not as an element.
        fixture.Renderer.RenderedText(id).Should().NotContain(">Known<");
    }

    [Fact]
    public async Task InKorean_TheCardsResourceCount_IsKorean()
    {
        await using var fixture = await SeededFixtureAsync();
        var (id, page) = await fixture.Renderer.RenderAsync<VocabularyPage>();
        await ShowRowsAsync(fixture, id, page);

        var text = fixture.Renderer.RenderedText(id);

        text.Should().Contain("1개 리소스");
        text.Should().NotContain("resource(s)");
    }

    [Fact]
    public async Task InEnglish_EachRowsStatusBadge_IsUnchanged()
    {
        await using var fixture = await SeededFixtureAsync("en");
        var (id, page) = await fixture.Renderer.RenderAsync<VocabularyPage>();
        await ShowRowsAsync(fixture, id, page);

        var badges = BadgeTexts(fixture.Renderer, id);
        badges.Should().Contain(["Learning", "Unknown"]);
        // Before issue 404 the Known badge had nothing computed in it and was rendered as markup.
        var text = fixture.Renderer.RenderedText(id);
        (badges.Contains("Known") || text.Contains(">Known<")).Should().BeTrue();
        text.Should().Contain("1 resource(s)");
    }

    /// <summary>Issue 559: the filter selects and the small-screen filter panel drew English literals.</summary>
    [Fact]
    public async Task InKorean_TheFilterControls_AreKorean()
    {
        // No row is drawn here (the list waits for a viewport), so every option and label is a filter's.
        await using var fixture = await SeededFixtureAsync();
        var (id, _) = await fixture.Renderer.RenderAsync<VocabularyPage>();

        var text = fixture.Renderer.RenderedText(id);

        foreach (var korean in new[]
        {
            "모든 단어", "연결됨", "고아 단어", "모든 상태", "알고 있음", "학습 중", "모름", "모든 리소스",
            "모든 언어", "연결", "유형", "상태", "리소스", "언어", "필터"
        })
            text.Should().Contain(korean);
        foreach (var english in new[]
        {
            "All Words", "Associated", "Orphaned", "All Status", "All Resources", "All Languages",
            "Association", "Type", "Status", "Resource", "Language", "Filters", "Known", "Learning", "Unknown"
        })
            text.Should().NotMatchRegex($@"\b{english}\b", "no filter label is left in English");
    }

    [Fact]
    public async Task InEnglish_TheFilterControls_KeepTheirWords()
    {
        await using var fixture = await SeededFixtureAsync("en");
        var (id, _) = await fixture.Renderer.RenderAsync<VocabularyPage>();

        var text = fixture.Renderer.RenderedText(id);

        text.Should().Contain("All Words").And.Contain("Orphaned").And.Contain("All Status")
            .And.Contain("All Resources").And.Contain("All Languages").And.Contain("Association")
            .And.Contain("Filters");
    }

    [Fact]
    public async Task InKorean_TheStatusSuggestions_AreKorean_AndStillInsertTheFilterValue()
    {
        await using var fixture = await SeededFixtureAsync();
        var (_, page) = await fixture.Renderer.RenderAsync<VocabularyPage>();

        Members.Set(page, "searchQuery", "status:");
        await fixture.Renderer.InvokeAsync(page, "UpdateAutocomplete");

        var suggestions = Members.Get<List<AutocompleteSuggestion>>(page, "autocompleteSuggestions");
        suggestions.Select(s => s.DisplayText).Should().Equal("알고 있음", "학습 중", "모름");
        suggestions.Select(s => s.Value).Should().Equal(new[] { "known", "learning", "unknown" },
            "the value typed into the search box is the filter's own word");
    }

    [Theory]
    [InlineData("ko", "학습", "learning", "학습 중")]
    [InlineData("ko", "알", "known", "알고 있음")]
    [InlineData("ko", "모", "unknown", "모름")]
    [InlineData("en", "LEARN", "learning", "Learning")]
    public async Task TypingTheStartOfTheWordTheLearnerSees_FindsThatStatusSuggestion(
        string culture, string typed, string value, string label)
    {
        await using var fixture = await SeededFixtureAsync(culture);
        var (_, page) = await fixture.Renderer.RenderAsync<VocabularyPage>();

        Members.Set(page, "searchQuery", "status:" + typed);
        await fixture.Renderer.InvokeAsync(page, "UpdateAutocomplete");

        var suggestions = Members.Get<List<AutocompleteSuggestion>>(page, "autocompleteSuggestions");
        suggestions.Should().ContainSingle();
        suggestions[0].Value.Should().Be(value);
        suggestions[0].DisplayText.Should().Be(label);
    }

    [Fact]
    public async Task InKorean_TheStatusFilterAndCounts_StillSortTheWords()
    {
        await using var fixture = await SeededFixtureAsync();
        var (_, page) = await fixture.Renderer.RenderAsync<VocabularyPage>();

        Members.Get<int>(page, "statKnown").Should().Be(1);
        Members.Get<int>(page, "statLearning").Should().Be(1);
        Members.Get<int>(page, "statUnknown").Should().Be(1);

        Members.Set(page, "parsedQuery", fixture.Services.GetRequiredService<ISearchQueryParser>().Parse("status:learning"));
        await fixture.Renderer.InvokeAsync(page, "ApplyFilters");

        ((ICollection)Members.Get<object>(page, "filteredWords")).Count.Should().Be(1);
    }

    /// <summary>Three words of the learner's: one Known by score, one being learned, one never practised.</summary>
    internal static async Task<ActivityPageFixture> SeededFixtureAsync(string culture = "ko")
    {
        var fixture = await ActivityPageFixture.CreateAsync(services =>
        {
            services.AddSingleton<ISearchQueryParser, SearchQueryParser>();
            services.AddSingleton<IJSRuntime>(ThrowingStub<IJSRuntime>.Create());
        });
        fixture.Services.GetRequiredService<BlazorLocalizationService>().SetCulture(culture);
        var (_, words) = await fixture.SeedResourceAsync(ActivityPageFixture.OwnerA,
            ("하나", "one"), ("둘", "two"), ("셋", "three"));
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        db.VocabularyProgresses.AddRange(
            new VocabularyProgress
            {
                VocabularyWordId = words[0].Id, UserId = ActivityPageFixture.OwnerA,
                MasteryScore = 1f, ProductionInStreak = 10, TotalAttempts = 10, CorrectAttempts = 10
            },
            new VocabularyProgress
            {
                VocabularyWordId = words[1].Id, UserId = ActivityPageFixture.OwnerA,
                MasteryScore = 0.3f, TotalAttempts = 2, CorrectAttempts = 1
            });
        await db.SaveChangesAsync();
        return fixture;
    }

    /// <summary>
    /// The list is virtualized and draws no row until the browser reports the viewport. This
    /// reports one, as the page's script would, so the rows are drawn.
    /// </summary>
    internal static async Task ShowRowsAsync(ActivityPageFixture fixture, int pageId, object page)
    {
        await fixture.Renderer.InvokeAsync(page, "StateHasChanged");
        var list = fixture.Renderer.FindComponent(pageId, c => c.GetType().IsGenericType
            && c.GetType().GetGenericTypeDefinition() == typeof(Virtualize<>))
            ?? throw new InvalidOperationException("The page drew no virtualized list.");
        var callbacks = list.GetType().GetInterfaces().Single(i => i.Name == "IVirtualizeJsCallbacks");
        var spacerVisible = callbacks.GetMethod("OnBeforeSpacerVisible")!;
        // An empty spacer above the rows and a viewport tall enough for all of them.
        var viewport = spacerVisible.GetParameters()
            .Select(p => p.ParameterType != typeof(float) ? Activator.CreateInstance(p.ParameterType)
                : p.Name == "containerSize" ? 2000f : 0f)
            .ToArray();
        await fixture.Renderer.Dispatcher.InvokeAsync(() => spacerVisible.Invoke(list, viewport));
    }

    private static List<string> BadgeTexts(ActivityTestRenderer renderer, int pageId) =>
        renderer.ElementTexts(pageId, "span", "class", value => value.Split(' ').Contains("badge"));
}
