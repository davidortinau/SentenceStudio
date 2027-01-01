using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Models;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;
using SentenceStudio.UI.Tests.Activities;
using VocabularyPage = SentenceStudio.WebUI.Pages.Vocabulary;

namespace SentenceStudio.UI.Tests.Pages;

/// <summary>
/// Issue 841: the vocabulary page keeps its filters in the address (?q=...) so a reload brings
/// them back. Taking a filter off has to take it out of the address too, or a reload shows the
/// filtered list again.
/// </summary>
public sealed class VocabularyFilterUrlTests
{
    // The harness does not supply query-string parameters, so the page is put in the state
    // OnInitializedAsync gives it for /vocabulary?q=...
    private static async Task<(int Id, VocabularyPage Page)> RenderFilteredAsync(ActivityPageFixture fixture, string query)
    {
        var (id, page) = await fixture.Renderer.RenderAsync<VocabularyPage>();
        Members.Set(page, "searchQuery", query);
        Members.Set(page, "parsedQuery", fixture.Services.GetRequiredService<ISearchQueryParser>().Parse(query));
        await fixture.Renderer.InvokeAsync(page, "StateHasChanged");
        return (id, page);
    }

    [Fact]
    public async Task NotKnown_ListsEveryWordButTheKnownOnes()
    {
        await using var fixture = await VocabularyStatusBadgeLocalizationTests.SeededFixtureAsync("en");
        var (_, page) = await RenderFilteredAsync(fixture, "status:notknown");

        await fixture.Renderer.InvokeAsync(page, "ApplyFilters");

        var all = Members.Get<System.Collections.IEnumerable>(page, "filteredWords").Cast<object>().Select(word => Members.Get<string>(word, "StatusText")).ToList();
        all.Should().Contain("Learning").And.Contain("Unknown").And.NotContain("Known");
    }

    [Fact]
    public async Task ClearingTheFilters_TakesTheQueryOutOfTheAddress()
    {
        await using var fixture = await VocabularyStatusBadgeLocalizationTests.SeededFixtureAsync("en");
        var (id, _) = await RenderFilteredAsync(fixture, "status:known type:word");

        await fixture.Renderer.ClickElementAsync(id, "title", "Clear all filters");

        fixture.Navigation.Visited.Should().NotBeEmpty("clearing is a change of address, not only of the list");
        fixture.Navigation.Visited.Last().Should().Be("/vocabulary");
    }

    [Fact]
    public async Task RemovingOneFilterChip_KeepsTheOthersInTheAddress_AndDropsTheRemovedOne()
    {
        await using var fixture = await VocabularyStatusBadgeLocalizationTests.SeededFixtureAsync("en");
        var (_, page) = await RenderFilteredAsync(fixture, "status:known type:word");

        var parsed = Members.Get<SentenceStudio.Shared.Models.ParsedQuery>(page, "parsedQuery");
        var status = parsed.Filters.Single(f => f.Type == "status");
        await fixture.Renderer.InvokeAsync(page, "RemoveFilter", status);

        fixture.Navigation.Visited.Should().NotBeEmpty();
        var last = Uri.UnescapeDataString(fixture.Navigation.Visited.Last());
        last.Should().Be("/vocabulary?q=type:word");
    }

    [Fact]
    public async Task AcceptingAnAutocompleteSuggestion_PutsTheFilterInTheAddress()
    {
        await using var fixture = await VocabularyStatusBadgeLocalizationTests.SeededFixtureAsync("en");
        var (_, page) = await RenderFilteredAsync(fixture, "");

        await fixture.Renderer.InvokeAsync(page, "AcceptSuggestion", AutocompleteSuggestion.ForStatus("known", "Known"));

        fixture.Navigation.Visited.Should().NotBeEmpty();
        Uri.UnescapeDataString(fixture.Navigation.Visited.Last()).Should().Be("/vocabulary?q=status:known");
    }

    [Fact]
    public async Task AListOpenedFromTheMountain_StillGoesBackThere_AfterAWordWasOpened()
    {
        await using var fixture = await VocabularyStatusBadgeLocalizationTests.SeededFixtureAsync("en");
        var (_, page) = await RenderFilteredAsync(fixture, "source:drama");
        Members.Set(page, "ReturnToUrl", "/library/mountain");

        await fixture.Renderer.InvokeAsync(page, "EditWord", "w1");
        var word = fixture.Navigation.Visited.Last();
        var query = System.Web.HttpUtility.ParseQueryString(new Uri("http://localhost" + word).Query);
        query["returnTo"].Should().BeNull("the word goes back to the list, and not past it");

        var edit = new SentenceStudio.WebUI.Pages.VocabularyWordEdit();
        Members.Set(edit, "ReturnQuery", query["returnQuery"]);
        Members.Set(edit, "ReturnListTo", query["returnListTo"]);
        Members.Set(edit, "NavManager", fixture.Navigation);
        await fixture.Renderer.InvokeAsync(edit, "GoBack");

        Uri.UnescapeDataString(fixture.Navigation.Visited.Last()).Should().Be("/vocabulary?q=source:drama&returnTo=/library/mountain");
    }
}
