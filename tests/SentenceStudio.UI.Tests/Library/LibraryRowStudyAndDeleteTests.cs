using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;
using SentenceStudio.UI.Tests.Activities;
using SentenceStudio.WebUI.Services;
using ResourcesPage = SentenceStudio.WebUI.Pages.Resources;
using VocabularyPage = SentenceStudio.WebUI.Pages.Vocabulary;

namespace SentenceStudio.UI.Tests.Library;

/// <summary>
/// Backport B82, the rest of it on the web and MAUI apps: Study on Resources and Vocabulary rows
/// (Study opens in Self study with the row's resources chosen, as iOS's swipe Study), and
/// Delete on Vocabulary rows (asks first naming the word, owner-scoped). A second learner's
/// resource and word are present in each test and must survive.
/// </summary>
public sealed class LibraryRowStudyAndDeleteTests
{
    private const string Owner = ActivityPageFixture.OwnerA;
    private const string Other = ActivityPageFixture.OwnerB;

    [Fact]
    public void TheLink_CarriesEachResourceOnce_AndNothingWithoutOne()
    {
        StudyThisLink.For(["r1", "r2", "r1", " "]).Should().Be("/?study=r1%2Cr2");
        StudyThisLink.For([]).Should().BeNull();
        StudyThisLink.Parse("r1, r2,,r1").Should().Equal("r1", "r2");
        StudyThisLink.Parse(null).Should().BeEmpty();
    }

    [Fact]
    public async Task AResourceRow_Study_OpensStudyWithIt_SmartResourcesIncluded()
    {
        await using var fixture = await ActivityPageFixture.CreateAsync();
        fixture.Services.GetRequiredService<BlazorLocalizationService>().SetCulture("en");
        var reader = await AddResourceAsync(fixture, Owner, "Graded reader", smart: false);
        var smart = await AddResourceAsync(fixture, Owner, "Daily review", smart: true);
        var (id, page) = await fixture.Renderer.RenderAsync<ResourcesPage>();
        await VocabularyStatusBadgeLocalizationTests.ShowRowsAsync(fixture, id, page);

        fixture.Renderer.TryGetAttribute(id, "id", $"resources-study-{reader}", "aria-label", out var label).Should().BeTrue();
        label.Should().Be("Study, Graded reader");
        fixture.Renderer.TryGetAttribute(id, "id", $"resources-study-{smart}", "class", out _).Should().BeTrue("iOS offers Study on every row");
        await fixture.Renderer.ClickElementAsync(id, "id", $"resources-study-{reader}");

        fixture.Navigation.Visited.Should().Equal($"/?study={reader}");
    }

    [Fact]
    public async Task AWordRow_Study_OpensStudyWithTheWordsResources_AndAWordInNoneHasNoStudy()
    {
        await using var fixture = await VocabularyFixtureAsync("en");
        var (resource, words) = await fixture.SeedResourceAsync(Owner, ("하나", "one"));
        var loose = await AddWordAsync(fixture, Owner, "둘", "two");
        var (id, page) = await RenderVocabularyAsync(fixture);

        fixture.Renderer.TryGetAttribute(id, "id", $"vocabulary-study-{loose}", "class", out _).Should().BeFalse();
        fixture.Renderer.TryGetAttribute(id, "id", $"vocabulary-delete-{loose}", "class", out _).Should().BeTrue();
        fixture.Renderer.TryGetAttribute(id, "id", $"vocabulary-study-{words[0].Id}", "aria-label", out var label).Should().BeTrue();
        label.Should().Be("Study, 하나");
        await fixture.Renderer.ClickElementAsync(id, "id", $"vocabulary-study-{words[0].Id}");

        fixture.Navigation.Visited.Should().Equal($"/?study={resource.Id}");
    }

    [Theory]
    [InlineData("en", "Are you sure you want to delete '하나'? This cannot be undone.")]
    [InlineData("ko", "'하나'을(를) 삭제하시겠습니까? 이 작업은 취소할 수 없습니다.")]
    public async Task AWordRow_Delete_AsksNamingTheWord_CancelKeepsIt_ConfirmDeletesOnlyIt(string culture, string question)
    {
        await using var fixture = await VocabularyFixtureAsync(culture);
        var (_, words) = await fixture.SeedResourceAsync(Owner, ("하나", "one"), ("셋", "three"));
        var (_, theirs) = await fixture.SeedResourceAsync(Other, ("하나", "one"));
        var (id, page) = await RenderVocabularyAsync(fixture);
        var word = words[0].Id;

        await fixture.Renderer.ClickElementAsync(id, "id", $"vocabulary-delete-{word}");
        fixture.Renderer.RenderedText(id).Should().Contain(question);
        await fixture.Renderer.ClickElementAsync(id, "id", "vocabulary-delete-cancel");
        (await WordCountAsync(fixture, word)).Should().Be(1, "Cancel deletes nothing");
        Members.Get<VocabularyWord?>(page, "askingRowDelete").Should().BeNull();

        await fixture.Renderer.ClickElementAsync(id, "id", $"vocabulary-delete-{word}");
        await fixture.Renderer.ClickElementAsync(id, "id", "vocabulary-delete-confirm");

        (await WordCountAsync(fixture, word)).Should().Be(0);
        (await WordCountAsync(fixture, words[1].Id)).Should().Be(1);
        (await WordCountAsync(fixture, theirs[0].Id)).Should().Be(1, "the other learner's word of the same term stays");
        ListedWordIds(page).Should().Equal(words[1].Id);
        fixture.Toasts.Should().ContainSingle(t => t.Type == ToastType.Success);
    }

    [Fact]
    public async Task AnotherLearnersWord_IsNotDeleted_FromTheRow()
    {
        await using var fixture = await VocabularyFixtureAsync("en");
        await fixture.SeedResourceAsync(Owner, ("하나", "one"));
        var (_, theirs) = await fixture.SeedResourceAsync(Other, ("집", "house"));
        var (_, page) = await RenderVocabularyAsync(fixture);

        await fixture.Renderer.Dispatcher.InvokeAsync(() => Members.Set(page, "askingRowDelete", theirs[0]));
        await fixture.Renderer.InvokeAsync(page, "ConfirmRowDeleteAsync");

        (await WordCountAsync(fixture, theirs[0].Id)).Should().Be(1);
        fixture.Toasts.Should().Contain(t => t.Type == ToastType.Error);
    }

    [Fact]
    public async Task WithNoSignedInLearner_TheRowDeleteWritesNothing()
    {
        await using var fixture = await VocabularyFixtureAsync("en");
        var (_, words) = await fixture.SeedResourceAsync(Owner, ("하나", "one"));
        var (_, page) = await RenderVocabularyAsync(fixture);
        await fixture.Renderer.Dispatcher.InvokeAsync(() => Members.Set(page, "askingRowDelete", words[0]));
        fixture.Preferences.ActiveId = string.Empty;

        await fixture.Renderer.InvokeAsync(page, "ConfirmRowDeleteAsync");

        (await WordCountAsync(fixture, words[0].Id)).Should().Be(1);
        Members.Get<VocabularyWord?>(page, "askingRowDelete").Should().BeNull();
    }

    [Fact]
    public async Task InBulkEdit_TheRowsHaveNoStudyOrDelete()
    {
        await using var fixture = await VocabularyFixtureAsync("en");
        var (_, words) = await fixture.SeedResourceAsync(Owner, ("하나", "one"));
        var (id, page) = await RenderVocabularyAsync(fixture);

        Members.Set(page, "isBulkEditMode", true);
        await fixture.Renderer.InvokeAsync(page, "StateHasChanged");

        fixture.Renderer.TryGetAttribute(id, "id", $"vocabulary-delete-{words[0].Id}", "class", out _).Should().BeFalse();
        fixture.Renderer.TryGetAttribute(id, "id", $"vocabulary-study-{words[0].Id}", "class", out _).Should().BeFalse();
    }

    // ---- Fixture ------------------------------------------------------------------------------

    private static async Task<ActivityPageFixture> VocabularyFixtureAsync(string culture)
    {
        var fixture = await ActivityPageFixture.CreateAsync(services =>
        {
            services.AddSingleton<ISearchQueryParser, SearchQueryParser>();
            services.AddSingleton(ThrowingStub<IJSRuntime>.Create());
        });
        fixture.Services.GetRequiredService<BlazorLocalizationService>().SetCulture(culture);
        return fixture;
    }

    private static async Task<(int Id, VocabularyPage Page)> RenderVocabularyAsync(ActivityPageFixture fixture)
    {
        var (id, page) = await fixture.Renderer.RenderAsync<VocabularyPage>();
        await VocabularyStatusBadgeLocalizationTests.ShowRowsAsync(fixture, id, page);
        return (id, page);
    }

    private static async Task<string> AddResourceAsync(ActivityPageFixture fixture, string owner, string title, bool smart)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var resource = new LearningResource
        {
            Id = Guid.NewGuid().ToString(), Title = title, UserProfileId = owner, IsSmartResource = smart,
            MediaType = "Article", Language = "Korean", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
        };
        db.LearningResources.Add(resource);
        await db.SaveChangesAsync();
        return resource.Id;
    }

    private static async Task<string> AddWordAsync(ActivityPageFixture fixture, string owner, string target, string native)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var word = new VocabularyWord
        {
            Id = Guid.NewGuid().ToString(), TargetLanguageTerm = target, NativeLanguageTerm = native,
            Language = "Korean", LexicalUnitType = LexicalUnitType.Word, UserProfileId = owner,
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
        };
        db.VocabularyWords.Add(word);
        await db.SaveChangesAsync();
        return word.Id;
    }

    // The page's rows are a private type: read each row's word.
    private static List<string> ListedWordIds(VocabularyPage page) =>
        [.. ((System.Collections.IEnumerable)Members.Get<object>(page, "allWords")).Cast<object>()
            .Select(item => ((VocabularyWord)item.GetType().GetProperty("Word")!.GetValue(item)!).Id)];

    private static async Task<int> WordCountAsync(ActivityPageFixture fixture, string id)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
            .VocabularyWords.CountAsync(word => word.Id == id);
    }
}
