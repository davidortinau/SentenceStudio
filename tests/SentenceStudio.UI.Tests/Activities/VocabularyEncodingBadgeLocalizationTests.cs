using System.Collections;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;
using SentenceStudio.WebUI.Services;
using VocabularyPage = SentenceStudio.WebUI.Pages.Vocabulary;

namespace SentenceStudio.UI.Tests.Activities;

/// <summary>
/// Issue 405: the web/MAUI Vocabulary page drew each row's encoding badge, and the options of
/// its encoding filter, from the English words the page compares internally (Basic, Good,
/// Strong). With the interface in Korean a learner read them in English.
/// </summary>
public sealed class VocabularyEncodingBadgeLocalizationTests
{
    private static readonly string[] EnglishLabels = ["Basic", "Good", "Strong"];
    private static readonly string[] KoreanLabels = ["기본", "좋음", "강함"];

    [Theory]
    [InlineData("grid")]
    [InlineData("list")]
    public async Task InKorean_EachRowsEncodingBadge_IsKorean(string viewMode)
    {
        var js = new ViewportJs();
        await using var fixture = await SeededFixtureAsync("ko", js);
        var (id, page) = await fixture.Renderer.RenderAsync<VocabularyPage>();
        await ShowRowsAsync(fixture, js, page, viewMode);

        var text = fixture.Renderer.RenderedText(id);

        text.Should().Contain("하나", "the rows are drawn");
        foreach (var korean in KoreanLabels)
            Regex.Matches(text, Regex.Escape(korean)).Should().HaveCount(3,
                "the two encoding filters (the bar's and the small screen's) and one row's badge say {0}", korean);
        foreach (var english in EnglishLabels)
            text.Should().NotMatchRegex($@"\b{english}\b", "no encoding label is left in English");
    }

    [Fact]
    public async Task InKorean_TheEncodingFilter_IsKorean()
    {
        // No row is drawn here (the list waits for a viewport), so every label is the filter's.
        await using var fixture = await SeededFixtureAsync("ko", new ViewportJs());
        var (id, _) = await fixture.Renderer.RenderAsync<VocabularyPage>();

        var text = fixture.Renderer.RenderedText(id);

        text.Should().Contain("모든 인코딩").And.Contain("인코딩 강도");
        text.Should().NotContain("All Encoding").And.NotContain("Encoding Strength");
        foreach (var korean in KoreanLabels)
            text.Should().Contain(korean);
        foreach (var english in EnglishLabels)
            text.Should().NotMatchRegex($@"\b{english}\b");
    }

    /// <summary>
    /// Issue 562: the rest of the filter bar and the small screen's panel (status, resource, tag,
    /// lemma, language, association, and the panel's labels) were English literals.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InKorean_TheRestOfTheFilterBarAndPanel_IsKorean(bool withTagsAndLemmas)
    {
        // The tag and lemma filters are drawn only when a word has a tag or a lemma.
        await using var fixture = await SeededFixtureAsync("ko", new ViewportJs(), withTagsAndLemmas);
        var (id, _) = await fixture.Renderer.RenderAsync<VocabularyPage>();

        var text = fixture.Renderer.RenderedText(id);

        string[] english = ["All Status", "Known", "Learning", "Unknown", "All Resources", "All Tags",
            "All Lemmas", "All Languages", "All Words", "Associated", "Orphaned", "Association", "Type",
            "Status", "Resource", "Tag", "Lemma", "Language", "Filters"];
        foreach (var word in english)
            text.Should().NotMatchRegex($@"\b{word}\b", "the filter's {0} is drawn in Korean", word);
        text.Should().Contain("모든 상태").And.Contain("알고 있음").And.Contain("학습 중")
            .And.Contain("모든 단어").And.Contain("연결됨").And.Contain("고아 단어")
            .And.Contain("모든 리소스").And.Contain("필터");
        if (withTagsAndLemmas)
        {
            // Once in the bar and once in the small screen's panel.
            foreach (var korean in new[] { "모든 태그", "모든 표제어", "태그", "표제어" })
                Regex.Matches(text, Regex.Escape(korean)).Count.Should().BeGreaterThanOrEqualTo(2, korean);
        }
        else
        {
            text.Should().NotContain("모든 태그").And.NotContain("모든 표제어");
        }
    }

    [Theory]
    [InlineData("tag:greeting", "one")]
    [InlineData("lemma:two-lemma", "two")]
    public async Task InKorean_TheTagAndLemmaFilters_StillPickTheirWords(string query, string expected)
    {
        await using var fixture = await SeededFixtureAsync("ko", new ViewportJs(), withTagsAndLemmas: true);
        var (_, page) = await fixture.Renderer.RenderAsync<VocabularyPage>();

        Members.Set(page, "parsedQuery", fixture.Services.GetRequiredService<ISearchQueryParser>().Parse(query));
        await fixture.Renderer.InvokeAsync(page, "ApplyFilters");

        var shown = new List<string?>();
        foreach (var item in (IEnumerable)Members.Get<object>(page, "filteredWords"))
            shown.Add(((VocabularyWord)item.GetType().GetProperty("Word")!.GetValue(item)!).NativeLanguageTerm);
        shown.Should().Equal(expected);
    }

    [Fact]
    public async Task InEnglish_TheBadgesAndTheFilter_KeepTheirWords()
    {
        var js = new ViewportJs();
        await using var fixture = await SeededFixtureAsync("en", js);
        var (id, page) = await fixture.Renderer.RenderAsync<VocabularyPage>();
        await ShowRowsAsync(fixture, js, page, "grid");

        var text = fixture.Renderer.RenderedText(id);

        text.Should().Contain("All Encoding").And.Contain("Encoding Strength");
        foreach (var english in EnglishLabels)
            Regex.Matches(text, $@"\b{english}\b").Should().HaveCount(3,
                "the two encoding filters (the bar's and the small screen's) and one row's badge say {0}", english);
    }

    [Theory]
    [InlineData("basic", "one")]
    [InlineData("good", "two")]
    [InlineData("strong", "three")]
    public async Task InKorean_TheEncodingFilter_StillPicksTheWords(string value, string expected)
    {
        await using var fixture = await SeededFixtureAsync("ko", new ViewportJs());
        var (_, page) = await fixture.Renderer.RenderAsync<VocabularyPage>();

        Members.Set(page, "parsedQuery",
            fixture.Services.GetRequiredService<ISearchQueryParser>().Parse($"encoding:{value}"));
        await fixture.Renderer.InvokeAsync(page, "ApplyFilters");

        var shown = new List<string?>();
        foreach (var item in (IEnumerable)Members.Get<object>(page, "filteredWords"))
            shown.Add(((VocabularyWord)item.GetType().GetProperty("Word")!.GetValue(item)!).NativeLanguageTerm);
        shown.Should().Equal(expected);
    }

    /// <summary>
    /// Three words of the learner's, one for each label: the terms alone (Basic), with a
    /// mnemonic (Good), and with a mnemonic, a picture and audio (Strong).
    /// </summary>
    private static async Task<ActivityPageFixture> SeededFixtureAsync(string culture, ViewportJs js, bool withTagsAndLemmas = false)
    {
        var fixture = await ActivityPageFixture.CreateAsync(services =>
        {
            services.AddSingleton<ISearchQueryParser, SearchQueryParser>();
            services.AddSingleton<IJSRuntime>(js);
        });
        fixture.Services.GetRequiredService<BlazorLocalizationService>().SetCulture(culture);
        var (_, words) = await fixture.SeedResourceAsync(ActivityPageFixture.OwnerA,
            ("하나", "one"), ("둘", "two"), ("셋", "three"));
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await db.VocabularyWords.Where(w => w.Id == words[1].Id || w.Id == words[2].Id)
            .ExecuteUpdateAsync(set => set.SetProperty(w => w.MnemonicText, "a way to remember it"));
        await db.VocabularyWords.Where(w => w.Id == words[2].Id)
            .ExecuteUpdateAsync(set => set
                .SetProperty(w => w.MnemonicImageUri, "https://example.invalid/three.png")
                .SetProperty(w => w.AudioPronunciationUri, "https://example.invalid/three.mp3"));
        if (withTagsAndLemmas)
        {
            await db.VocabularyWords.Where(w => w.Id == words[0].Id)
                .ExecuteUpdateAsync(set => set.SetProperty(w => w.Tags, "greeting"));
            await db.VocabularyWords.Where(w => w.Id == words[1].Id)
                .ExecuteUpdateAsync(set => set.SetProperty(w => w.Lemma, "two-lemma"));
        }
        return fixture;
    }

    /// <summary>
    /// The list is virtualized and draws no row until the browser reports the viewport. This
    /// reports one to the list the way the browser's script does, so the rows are drawn.
    /// </summary>
    private static async Task ShowRowsAsync(ActivityPageFixture fixture, ViewportJs js, object page, string viewMode)
    {
        Members.Set(page, "viewMode", viewMode);
        await fixture.Renderer.InvokeAsync(page, "StateHasChanged");
        var list = js.Lists.LastOrDefault()
            ?? throw new InvalidOperationException("The page started no virtualized list.");
        var spacerVisible = list.GetType().GetMethod("OnSpacerBeforeVisible",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("The virtualized list takes no viewport report.");
        // An empty spacer above the rows and a viewport tall enough for all of them.
        var viewport = spacerVisible.GetParameters()
            .Select(p => p.ParameterType != typeof(float) ? Activator.CreateInstance(p.ParameterType)
                : p.Name == "containerSize" ? 2000f : 0f)
            .ToArray();
        await fixture.Renderer.Dispatcher.InvokeAsync(() => spacerVisible.Invoke(list, viewport));
    }

    /// <summary>
    /// The browser as far as these tests need it: it takes each virtualized list's start-up call
    /// and keeps the object the script would report the viewport to. Every other call is refused,
    /// as <see cref="ThrowingStub{T}"/> refuses it in the page's other tests.
    /// </summary>
    private sealed class ViewportJs : IJSRuntime
    {
        public List<object> Lists { get; } = [];

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) =>
            InvokeAsync<TValue>(identifier, CancellationToken.None, args);

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
        {
            if (identifier != "Blazor._internal.Virtualize.init")
                throw new NotSupportedException($"IJSRuntime call {identifier} is not expected in this test.");
            var reference = args?.FirstOrDefault(a => a?.GetType().Name.StartsWith("DotNetObjectReference", StringComparison.Ordinal) == true)
                ?? throw new InvalidOperationException("The virtualized list passed no object to report to.");
            Lists.Add(reference.GetType().GetProperty("Value")!.GetValue(reference)!);
            return ValueTask.FromResult<TValue>(default!);
        }
    }
}
