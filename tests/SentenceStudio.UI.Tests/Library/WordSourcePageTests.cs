using Microsoft.AspNetCore.Components;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;
using SentenceStudio.UI.Tests.Activities;
using SentenceStudio.WebUI.Services;
using SentenceStudio.WebUI.Shared;
using ResourcesPage = SentenceStudio.WebUI.Pages.Resources;
using VocabularyPage = SentenceStudio.WebUI.Pages.Vocabulary;

namespace SentenceStudio.UI.Tests.Library;

/// <summary>Where a word came from on the web and MAUI pages: the lists' marks, the filter and the form's choice.</summary>
public sealed class WordSourcePageTests
{
    private const string Owner = ActivityPageFixture.OwnerA;

    [Fact]
    public async Task AWordsRow_SaysItsSource_AndTheFilterKeepsOnlyThatOne()
    {
        await using var fixture = await FixtureAsync("en");
        var (film, words) = await fixture.SeedResourceAsync(Owner, ("하나", "one"));
        var (other, unsorted) = await fixture.SeedResourceAsync(Owner, ("둘", "two"));
        await SetAsync(fixture, film.Id, "Video", null);
        await SetAsync(fixture, other.Id, "Other", null);
        var (id, page) = await fixture.Renderer.RenderAsync<VocabularyPage>();
        await VocabularyStatusBadgeLocalizationTests.ShowRowsAsync(fixture, id, page);

        fixture.Renderer.ElementTexts(id, "button", "id", value => value == $"vocabulary-open-{words[0].Id}").Single()
            .Should().Contain("Dramas and videos");
        fixture.Renderer.ElementTexts(id, "small", "aria-hidden", value => value == "true").Should().Equal("Dramas");
        fixture.Renderer.Everything(id).Should().Contain("--ss-source-drama").And.Contain("--ss-source-unsorted");

        await fixture.Renderer.ChangeElementAsync(id, "vocabulary-filter-source", "drama");
        Uri.UnescapeDataString(fixture.Navigation.Visited.Last()).Should().Contain("source:drama");
        Listed(page).Should().Equal(words[0].Id);
        await fixture.Renderer.ChangeElementAsync(id, "vocabulary-filter-source", WordSources.Unsorted);
        Listed(page).Should().Equal(unsorted[0].Id);
    }

    [Theory]
    [InlineData("en", "Dramas and videos")]
    [InlineData("ko", "드라마와 영상")]
    public async Task AResourcesRow_SaysItsSource_ButASmartListDoesNot(string culture, string name)
    {
        await using var fixture = await FixtureAsync(culture);
        var (film, _) = await fixture.SeedResourceAsync(Owner, ("하나", "one"));
        var (smart, _) = await fixture.SeedResourceAsync(Owner, ("둘", "two"));
        await SetAsync(fixture, film.Id, "Video", null);
        await SetAsync(fixture, smart.Id, "Video", null, smart: true);
        var (id, page) = await fixture.Renderer.RenderAsync<ResourcesPage>();
        await VocabularyStatusBadgeLocalizationTests.ShowRowsAsync(fixture, id, page);

        fixture.Renderer.ElementTexts(id, "span", "id", value => value == $"resources-source-{film.Id}").Single().Should().Be(name);
        fixture.Renderer.TryGetAttribute(id, "id", $"resources-source-{smart.Id}", "class", out _).Should().BeFalse();
    }

    [Fact]
    public async Task TheForm_NamesWhatTheTypeSays_UntilTheLearnerChooses()
    {
        await using var fixture = await FixtureAsync("en");
        var resource = new LearningResource { Title = "Film", MediaType = "Video" };
        var (id, _) = await RenderSelectAsync(fixture, resource);

        fixture.Renderer.RenderedText(id).Should().Contain("Where is this from?").And.Contain("Dramas and videos, from its type");
        fixture.Renderer.ElementTexts(id, "option", "value", _ => true).Should().HaveCount(7);
        resource.SourceKindChosen.Should().BeFalse();
        await fixture.Renderer.ChangeElementAsync(id, "resource-source", "class");
        (resource.SourceKind, resource.SourceKindChosen).Should().Be(("class", true));
        await fixture.Renderer.ChangeElementAsync(id, "resource-source", "");
        (resource.SourceKind, resource.SourceKindChosen).Should().Be((null, true));

        var (mine, _) = await RenderSelectAsync(fixture, new LearningResource { Id = SyncIds.MyWords(Owner, "Korean") });
        fixture.Renderer.Everything(mine).Should().NotContain("resource-source");
    }

    private static Task<(int Id, ResourceSourceSelect Component)> RenderSelectAsync(ActivityPageFixture fixture, LearningResource resource) =>
        fixture.Renderer.RenderAsync<ResourceSourceSelect>(ParameterView.FromDictionary(
            new Dictionary<string, object?> { [nameof(ResourceSourceSelect.Resource)] = resource }));

    private static async Task<ActivityPageFixture> FixtureAsync(string culture)
    {
        var fixture = await ActivityPageFixture.CreateAsync(services =>
        {
            services.AddSingleton<ISearchQueryParser, SearchQueryParser>();
            services.AddSingleton(ThrowingStub<Microsoft.JSInterop.IJSRuntime>.Create());
        });
        fixture.Services.GetRequiredService<BlazorLocalizationService>().SetCulture(culture);
        return fixture;
    }

    private static async Task SetAsync(ActivityPageFixture fixture, string id, string type, string? source, bool smart = false)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().LearningResources.Where(row => row.Id == id)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.MediaType, type).SetProperty(row => row.SourceKind, source)
                .SetProperty(row => row.IsSmartResource, smart));
    }

    private static List<string> Listed(VocabularyPage page) =>
        ((System.Collections.IEnumerable)Members.Get<object>(page, "filteredWords")).Cast<object>()
            .Select(item => ((VocabularyWord)item.GetType().GetProperty("Word")!.GetValue(item)!).Id).ToList();
}
