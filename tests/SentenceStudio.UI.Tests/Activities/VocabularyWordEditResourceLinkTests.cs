using Microsoft.AspNetCore.Components;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;
using SentenceStudio.WebUI.Services;
using WordEditPage = SentenceStudio.WebUI.Pages.VocabularyWordEdit;

namespace SentenceStudio.UI.Tests.Activities;

/// <summary>
/// Issue 714: the word editor saved the word, then linked or unlinked its resources and ignored
/// the answer, so a link that failed to save still showed "updated" and went back. It now shows
/// that the resources could not be updated and stays on the page.
/// </summary>
public sealed class VocabularyWordEditResourceLinkTests
{
    [Fact]
    public async Task Save_WhenTheResourceLinkFails_ShowsAnErrorAndStaysOnThePage()
    {
        await using var fixture = await CreateAsync();
        var (resource, words) = await fixture.SeedResourceAsync(ActivityPageFixture.OwnerA, ("바다", "sea"));
        var (other, _) = await fixture.SeedResourceAsync(ActivityPageFixture.OwnerA, ("산", "mountain"));
        var (_, page) = await fixture.Renderer.RenderAsync<WordEditPage>(
            ParameterView.FromDictionary(new Dictionary<string, object?> { ["Id"] = words[0].Id }));
        Members.Get<HashSet<string>>(page, "selectedResourceIds").Should().Equal(resource.Id);
        await fixture.Renderer.Dispatcher.InvokeAsync(() =>
            Members.Get<HashSet<string>>(page, "selectedResourceIds").Add(other.Id));
        await BreakResourceLinksAsync(fixture);
        fixture.Toasts.Clear();

        await fixture.Renderer.InvokeAsync(page, "SaveWord");

        fixture.Toasts.Should().NotContain(t => t.Type == ToastType.Success,
            "the word is in no resource the learner chose");
        fixture.Navigation.Visited.Should().BeEmpty("the learner stays to try again");
        Members.Get<string>(page, "errorMessage").Should().Be(
            "The word was saved, but its resources or parts could not be updated. Save again to retry.");
    }

    [Fact]
    public async Task Save_WhenTheResourceLinksSave_ShowsSuccessAndGoesBack()
    {
        await using var fixture = await CreateAsync();
        var (_, words) = await fixture.SeedResourceAsync(ActivityPageFixture.OwnerA, ("바다", "sea"));
        var (other, _) = await fixture.SeedResourceAsync(ActivityPageFixture.OwnerA, ("산", "mountain"));
        var (_, page) = await fixture.Renderer.RenderAsync<WordEditPage>(
            ParameterView.FromDictionary(new Dictionary<string, object?> { ["Id"] = words[0].Id }));
        await fixture.Renderer.Dispatcher.InvokeAsync(() =>
            Members.Get<HashSet<string>>(page, "selectedResourceIds").Add(other.Id));
        fixture.Toasts.Clear();

        await fixture.Renderer.InvokeAsync(page, "SaveWord");

        fixture.Toasts.Should().Contain(t => t.Type == ToastType.Success);
        fixture.Navigation.Visited.Should().ContainSingle().Which.Should().Be("/vocabulary");
        (await fixture.RowsAsync<ResourceVocabularyMapping>())
            .Count(m => m.VocabularyWordId == words[0].Id).Should().Be(2);
    }

    [Fact]
    public async Task Save_WhenAnotherTabAlreadyLinkedTheResource_ShowsSuccessAndGoesBack()
    {
        await using var fixture = await CreateAsync();
        var (_, words) = await fixture.SeedResourceAsync(ActivityPageFixture.OwnerA, ("바다", "sea"));
        var (other, _) = await fixture.SeedResourceAsync(ActivityPageFixture.OwnerA, ("산", "mountain"));
        var (_, page) = await fixture.Renderer.RenderAsync<WordEditPage>(
            ParameterView.FromDictionary(new Dictionary<string, object?> { ["Id"] = words[0].Id }));
        await fixture.Renderer.Dispatcher.InvokeAsync(() =>
            Members.Get<HashSet<string>>(page, "selectedResourceIds").Add(other.Id));
        // The other tab saved first: the mapping is already there when this tab saves.
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.ResourceVocabularyMappings.Add(new ResourceVocabularyMapping
            {
                Id = Guid.NewGuid().ToString(), ResourceId = other.Id, VocabularyWordId = words[0].Id
            });
            await db.SaveChangesAsync();
        }
        fixture.Toasts.Clear();

        await fixture.Renderer.InvokeAsync(page, "SaveWord");

        fixture.Toasts.Should().Contain(t => t.Type == ToastType.Success);
        fixture.Navigation.Visited.Should().ContainSingle().Which.Should().Be("/vocabulary");
        (await fixture.RowsAsync<ResourceVocabularyMapping>())
            .Count(m => m.VocabularyWordId == words[0].Id).Should().Be(2);
    }

    [Fact]
    public async Task Save_WhenAnotherTabAlreadyUnlinkedTheResource_ShowsSuccessAndGoesBack()
    {
        await using var fixture = await CreateAsync();
        var (resource, words) = await fixture.SeedResourceAsync(ActivityPageFixture.OwnerA, ("바다", "sea"));
        var (_, page) = await fixture.Renderer.RenderAsync<WordEditPage>(
            ParameterView.FromDictionary(new Dictionary<string, object?> { ["Id"] = words[0].Id }));
        await fixture.Renderer.Dispatcher.InvokeAsync(() =>
            Members.Get<HashSet<string>>(page, "selectedResourceIds").Remove(resource.Id));
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await db.ResourceVocabularyMappings
                .Where(m => m.ResourceId == resource.Id && m.VocabularyWordId == words[0].Id)
                .ExecuteDeleteAsync();
        }
        fixture.Toasts.Clear();

        await fixture.Renderer.InvokeAsync(page, "SaveWord");

        fixture.Toasts.Should().Contain(t => t.Type == ToastType.Success);
        fixture.Navigation.Visited.Should().ContainSingle().Which.Should().Be("/vocabulary");
        (await fixture.RowsAsync<ResourceVocabularyMapping>())
            .Should().NotContain(m => m.VocabularyWordId == words[0].Id);
    }

    [Fact]
    public async Task Save_WhenTheResourceIsAnotherLearnersOwn_ShowsAnErrorAndLinksNothing()
    {
        await using var fixture = await CreateAsync();
        var (_, words) = await fixture.SeedResourceAsync(ActivityPageFixture.OwnerA, ("바다", "sea"));
        var (foreign, _) = await fixture.SeedResourceAsync(ActivityPageFixture.OwnerB, ("산", "mountain"));
        var (_, page) = await fixture.Renderer.RenderAsync<WordEditPage>(
            ParameterView.FromDictionary(new Dictionary<string, object?> { ["Id"] = words[0].Id }));
        await fixture.Renderer.Dispatcher.InvokeAsync(() =>
            Members.Get<HashSet<string>>(page, "selectedResourceIds").Add(foreign.Id));
        fixture.Toasts.Clear();

        await fixture.Renderer.InvokeAsync(page, "SaveWord");

        fixture.Toasts.Should().NotContain(t => t.Type == ToastType.Success);
        fixture.Navigation.Visited.Should().BeEmpty();
        Members.Get<string>(page, "errorMessage").Should().Be(
            "The word was saved, but its resources or parts could not be updated. Save again to retry.");
        (await fixture.RowsAsync<ResourceVocabularyMapping>())
            .Should().NotContain(m => m.ResourceId == foreign.Id && m.VocabularyWordId == words[0].Id);
    }

    private static Task<ActivityPageFixture> CreateAsync() =>
        ActivityPageFixture.CreateAsync(services =>
        {
            ActivityPageFixture.WithLearnerScope(services);
            services.AddSingleton<StreamHistoryRepository>();
            services.AddSingleton<SpeechVoicePreferences>();
        });

    /// <summary>Makes every link write fail (the database refuses it), as a broken store would.</summary>
    private static async Task BreakResourceLinksAsync(ActivityPageFixture fixture)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database
            .ExecuteSqlRawAsync("DROP TABLE \"ResourceVocabularyMapping\"");
    }
}
