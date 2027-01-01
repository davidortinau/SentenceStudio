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
            .Where(m => m.VocabularyWordId == words[0].Id).Select(m => m.ResourceId)
            .Should().Equal(SyncIds.MyWords(ActivityPageFixture.OwnerA, "Korean"));
    }

    [Fact]
    public async Task Save_WithNoResourceChosen_SaysMyWordsAndPutsTheWordThere()
    {
        await using var fixture = await CreateAsync();
        var (id, page) = await fixture.Renderer.RenderAsync<WordEditPage>(
            ParameterView.FromDictionary(new Dictionary<string, object?> { ["Id"] = "0" }));
        fixture.Renderer.RenderedText(id).Should().Contain("No resource chosen: this word goes into My Words (Korean).");
        Members.Set(page, "wordLanguage", "German");
        await fixture.Renderer.Dispatcher.InvokeAsync(() => ((IHandleEvent)page).HandleEventAsync(new EventCallbackWorkItem(() => { }), null));
        fixture.Renderer.RenderedText(id).Should().Contain("No resource chosen: this word goes into My Words (German).");
        Members.Set(page, "targetLanguageTerm", "하늘");
        Members.Set(page, "nativeLanguageTerm", "sky");
        Members.Set(page, "wordLanguage", "Korean");

        await fixture.Renderer.InvokeAsync(page, "SaveWord");

        fixture.Toasts.Should().Contain(t => t.Type == ToastType.Success);
        var word = (await fixture.RowsAsync<VocabularyWord>()).Single(w => w.TargetLanguageTerm == "하늘");
        (await fixture.RowsAsync<ResourceVocabularyMapping>()).Where(m => m.VocabularyWordId == word.Id)
            .Select(m => m.ResourceId).Should().Equal(SyncIds.MyWords(ActivityPageFixture.OwnerA, "Korean"));
    }

    [Fact]
    public async Task Save_ANewWordWithAResource_IsNeverSavedWithoutIt()
    {
        await using var fixture = await CreateAsync();
        var (resource, _) = await fixture.SeedResourceAsync(ActivityPageFixture.OwnerA, ("바다", "sea"));
        var (_, page) = await fixture.Renderer.RenderAsync<WordEditPage>(
            ParameterView.FromDictionary(new Dictionary<string, object?> { ["Id"] = "0" }));
        Members.Set(page, "targetLanguageTerm", "하늘");
        Members.Set(page, "nativeLanguageTerm", "sky");
        await fixture.Renderer.Dispatcher.InvokeAsync(() =>
            Members.Get<HashSet<string>>(page, "selectedResourceIds").Add(resource.Id));
        // A word written on its own could be synced before its link.
        await SqlAsync(fixture, "CREATE TRIGGER no_link BEFORE INSERT ON \"ResourceVocabularyMapping\" BEGIN SELECT RAISE(ABORT, 'no'); END");
        await fixture.Renderer.InvokeAsync(page, "SaveWord");
        (await fixture.RowsAsync<VocabularyWord>()).Should().NotContain(w => w.TargetLanguageTerm == "하늘");

        await SqlAsync(fixture, "DROP TRIGGER no_link");
        await fixture.Renderer.InvokeAsync(page, "SaveWord");

        fixture.Toasts.Should().Contain(t => t.Type == ToastType.Success);
        var word = (await fixture.RowsAsync<VocabularyWord>()).Single(w => w.TargetLanguageTerm == "하늘");
        (await fixture.RowsAsync<ResourceVocabularyMapping>()).Where(m => m.VocabularyWordId == word.Id)
            .Select(m => m.ResourceId).Should().Equal(resource.Id);
    }

    [Fact]
    public async Task ResourceEdit_AnImportedOrQuickAddedWord_IsNeverSavedOutsideTheResource()
    {
        await using var fixture = await CreateAsync();
        var (resource, _) = await fixture.SeedResourceAsync(ActivityPageFixture.OwnerA, ("바다", "sea"));
        await SqlAsync(fixture, $"UPDATE \"LearningResource\" SET \"Language\" = 'German' WHERE \"Id\" = '{resource.Id}'");
        var (_, page) = await fixture.Renderer.RenderAsync<SentenceStudio.WebUI.Pages.ResourceEdit>(
            ParameterView.FromDictionary(new Dictionary<string, object?> { ["Id"] = resource.Id }));
        await SqlAsync(fixture, $"CREATE TRIGGER no_link BEFORE INSERT ON \"ResourceVocabularyMapping\" WHEN NEW.\"ResourceId\" = '{resource.Id}' BEGIN SELECT RAISE(ABORT, 'no'); END");
        Members.Set(page, "vocabList", "Brot,bread");
        await fixture.Renderer.InvokeAsync(page, "ImportVocabulary");
        (await fixture.RowsAsync<LearningResource>()).Should().NotContain(r => r.Id.StartsWith("mw:"),
            "a German list's word has no business in the Korean list");

        await SqlAsync(fixture, "DROP TRIGGER no_link");
        Members.Set(page, "vocabList", "Brot,bread");
        await fixture.Renderer.InvokeAsync(page, "ImportVocabulary");
        Members.Set(page, "quickAddQuery", "Haus");
        Members.Set(page, "quickAddNativeTerm", "house");
        fixture.Toasts.Clear();
        await fixture.Renderer.InvokeAsync(page, "ConfirmCreateQuickAddWordAsync");

        fixture.Toasts.Should().Contain(t => t.Type == ToastType.Success);
        var words = (await fixture.RowsAsync<VocabularyWord>()).Where(w => w.TargetLanguageTerm is "Brot" or "Haus").Select(w => w.Id).ToList();
        words.Should().HaveCount(2);
        (await fixture.RowsAsync<ResourceVocabularyMapping>()).Where(m => words.Contains(m.VocabularyWordId))
            .Should().HaveCount(2).And.OnlyContain(m => m.ResourceId == resource.Id);
    }

    [Fact]
    public async Task Save_WhenAChosenResourceIsGone_SaysSoAndKeepsTheForm()
    {
        await using var fixture = await CreateAsync();
        var (resource, _) = await fixture.SeedResourceAsync(ActivityPageFixture.OwnerA, ("바다", "sea"));
        var (_, page) = await fixture.Renderer.RenderAsync<WordEditPage>(
            ParameterView.FromDictionary(new Dictionary<string, object?> { ["Id"] = "0" }));
        Members.Set(page, "targetLanguageTerm", "하늘");
        Members.Set(page, "nativeLanguageTerm", "sky");
        await fixture.Renderer.Dispatcher.InvokeAsync(() =>
            Members.Get<HashSet<string>>(page, "selectedResourceIds").Add(resource.Id));
        await fixture.Services.GetRequiredService<LearningResourceRepository>()
            .DeleteResourceAsync(new LearningResource { Id = resource.Id }, ActivityPageFixture.OwnerA);

        await fixture.Renderer.InvokeAsync(page, "SaveWord");

        Members.Get<string>(page, "errorMessage").Should().Be(
            "Nothing was saved: a resource you chose no longer exists. Clear it and save again.");
        fixture.Navigation.Visited.Should().BeEmpty();
        Members.Get<string>(page, "targetLanguageTerm").Should().Be("하늘");
        Members.Get<HashSet<string>>(page, "selectedResourceIds").Should().Equal(resource.Id);
        (await fixture.RowsAsync<VocabularyWord>()).Should().NotContain(w => w.TargetLanguageTerm == "하늘");
    }

    [Fact]
    public async Task ResourceEdit_OnMyWords_HasAFixedLanguage_AndDoesNotTakeBackAWordOfAnotherOne()
    {
        await using var fixture = await CreateAsync();
        var repository = fixture.Services.GetRequiredService<LearningResourceRepository>();
        foreach (var (term, language) in new[] { ("Brot", "German"), ("agua", "Spanish") })
            await repository.SaveWordAsync(new VocabularyWord { TargetLanguageTerm = term, NativeLanguageTerm = "x", Language = language },
                ActivityPageFixture.OwnerA, []);
        var (german, spanish) = (SyncIds.MyWords(ActivityPageFixture.OwnerA, "German"), SyncIds.MyWords(ActivityPageFixture.OwnerA, "Spanish"));
        await SqlAsync(fixture, $"UPDATE \"LearningResource\" SET \"Transcript\" = 'Hola Haus' WHERE \"Id\" = '{german}'");
        var (id, page) = await fixture.Renderer.RenderAsync<SentenceStudio.WebUI.Pages.ResourceEdit>(
            ParameterView.FromDictionary(new Dictionary<string, object?> { ["Id"] = german }));
        fixture.Renderer.TryGetAttribute(id, "data-testid", "resource-language", "disabled", out var disabled).Should().BeTrue();
        disabled.Should().Be("True");
        var (plain, _) = await fixture.SeedResourceAsync(ActivityPageFixture.OwnerA, ("바다", "sea"));
        var (plainId, _) = await fixture.Renderer.RenderAsync<SentenceStudio.WebUI.Pages.ResourceEdit>(
            ParameterView.FromDictionary(new Dictionary<string, object?> { ["Id"] = plain.Id }));
        fixture.Renderer.TryGetAttribute(plainId, "data-testid", "resource-language", "disabled", out var open).Should().BeTrue();
        open.Should().NotBe("True");
        fixture.Ai.Respond = _ => new List<VocabularyWord>
        {
            new() { TargetLanguageTerm = "hola", NativeLanguageTerm = "hello", Language = "Spanish" },
            new() { TargetLanguageTerm = "Haus", NativeLanguageTerm = "house", Language = "German" },
        };

        await fixture.Renderer.InvokeAsync(page, "GenerateVocabulary");
        Members.Set(page, "vocabList", "agua,water");
        await fixture.Renderer.InvokeAsync(page, "ImportVocabulary");

        var links = (await fixture.RowsAsync<ResourceVocabularyMapping>()).ToLookup(m => m.VocabularyWordId, m => m.ResourceId);
        var words = (await fixture.RowsAsync<VocabularyWord>()).ToDictionary(w => (w.TargetLanguageTerm!, w.Language), w => w.Id);
        links[words[("Haus", "German")]].Should().Equal(german);
        links[words[("hola", "Spanish")]].Should().Equal(spanish);
        links[words[("agua", "Spanish")]].Should().Equal(spanish);
        // What is typed into a language's list is a word of that language, whatever it is spelled like elsewhere.
        links[words[("agua", "German")]].Should().Equal(german);
        Members.Get<LearningResource>(page, "resource").Vocabulary.Select(w => w.TargetLanguageTerm).Should().BeEquivalentTo("Brot", "Haus", "agua");
    }

    private static async Task SqlAsync(ActivityPageFixture fixture, string sql)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.ExecuteSqlRawAsync(sql);
    }

    [Fact]
    public async Task Save_MovingAWordToAnotherResource_DoesNotAlsoPutItInMyWords()
    {
        await using var fixture = await CreateAsync();
        var (resource, words) = await fixture.SeedResourceAsync(ActivityPageFixture.OwnerA, ("바다", "sea"));
        var (other, _) = await fixture.SeedResourceAsync(ActivityPageFixture.OwnerA, ("산", "mountain"));
        var (_, page) = await fixture.Renderer.RenderAsync<WordEditPage>(
            ParameterView.FromDictionary(new Dictionary<string, object?> { ["Id"] = words[0].Id }));
        await fixture.Renderer.Dispatcher.InvokeAsync(() =>
        {
            Members.Get<HashSet<string>>(page, "selectedResourceIds").Remove(resource.Id);
            Members.Get<HashSet<string>>(page, "selectedResourceIds").Add(other.Id);
        });

        await fixture.Renderer.InvokeAsync(page, "SaveWord");

        (await fixture.RowsAsync<ResourceVocabularyMapping>()).Where(m => m.VocabularyWordId == words[0].Id)
            .Select(m => m.ResourceId).Should().Equal(other.Id);
    }

    [Fact]
    public async Task Save_TakingAWordOutOfMyWordsWithNoOther_IsRefusedWithTheReason()
    {
        await using var fixture = await CreateAsync();
        var (resource, words) = await fixture.SeedResourceAsync(ActivityPageFixture.OwnerA, ("바다", "sea"));
        var repository = fixture.Services.GetRequiredService<LearningResourceRepository>();
        (await repository.RemoveVocabularyFromResourceAsync(resource.Id, words[0].Id, ActivityPageFixture.OwnerA)).Should().BeTrue();
        var list = SyncIds.MyWords(ActivityPageFixture.OwnerA, "Korean");
        var (_, page) = await fixture.Renderer.RenderAsync<WordEditPage>(
            ParameterView.FromDictionary(new Dictionary<string, object?> { ["Id"] = words[0].Id }));
        await fixture.Renderer.Dispatcher.InvokeAsync(() =>
            Members.Get<HashSet<string>>(page, "selectedResourceIds").Remove(list));

        await fixture.Renderer.InvokeAsync(page, "SaveWord");

        Members.Get<string>(page, "errorMessage").Should().Be("This word is in no other resource, so it stays in My Words (Korean). "
            + "Add it to another resource first, or delete the word.");
        fixture.Navigation.Visited.Should().BeEmpty();
        (await fixture.RowsAsync<ResourceVocabularyMapping>()).Should().ContainSingle(m => m.VocabularyWordId == words[0].Id)
            .Which.ResourceId.Should().Be(list);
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
