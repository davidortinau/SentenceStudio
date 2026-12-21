using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Data;
using SentenceStudio.Shared.Models;
using SentenceStudio.UI.Tests.Activities;
using SentenceStudio.WebUI.Services;
using ResourcesPage = SentenceStudio.WebUI.Pages.Resources;

namespace SentenceStudio.UI.Tests.Library;

/// <summary>
/// Backport B82, Resources: a list row's Delete as on iOS: asks first with the title, deletes
/// through the owner-scoped repository, and a smart resource has none. A second learner's
/// resource is present in each test and must survive.
/// </summary>
public sealed class ResourcesListDeleteTests
{
    private const string Owner = ActivityPageFixture.OwnerA;
    private const string Other = ActivityPageFixture.OwnerB;

    [Theory]
    [InlineData("en", "Delete \"Graded reader\"? This cannot be undone.")]
    [InlineData("ko", "\"Graded reader\"을(를) 삭제하시겠습니까? 이 작업은 취소할 수 없습니다.")]
    public async Task Delete_AsksWithTheTitle_CancelKeepsIt_ConfirmDeletesIt(string culture, string question)
    {
        await using var fixture = await CreateAsync();
        fixture.Services.GetRequiredService<BlazorLocalizationService>().SetCulture(culture);
        var (id, page) = await fixture.Renderer.RenderAsync<ResourcesPage>();
        await VocabularyStatusBadgeLocalizationTests.ShowRowsAsync(fixture, id, page);
        var reader = await IdOfAsync(fixture, "Graded reader");

        await fixture.Renderer.ClickElementAsync(id, "id", $"resources-delete-{reader}");
        fixture.Renderer.RenderedText(id).Should().Contain(question);
        await fixture.Renderer.ClickElementAsync(id, "id", "resources-delete-cancel");
        (await CountAsync(fixture, reader)).Should().Be(1, "Cancel deletes nothing");

        await fixture.Renderer.ClickElementAsync(id, "id", $"resources-delete-{reader}");
        await fixture.Renderer.ClickElementAsync(id, "id", "resources-delete-confirm");

        (await CountAsync(fixture, reader)).Should().Be(0);
        Members.Get<List<LearningResource>>(page, "resources").Select(r => r.Title)
            .Should().NotContain("Graded reader");
        fixture.Toasts.Should().Contain(t => t.Type == ToastType.Success);
        (await CountOwnedByAsync(fixture, Other)).Should().Be(1, "the other learner's resource stays");
    }

    [Fact]
    public async Task ASmartResource_HasNoDelete()
    {
        await using var fixture = await CreateAsync();
        var (id, page) = await fixture.Renderer.RenderAsync<ResourcesPage>();
        await VocabularyStatusBadgeLocalizationTests.ShowRowsAsync(fixture, id, page);
        var smart = await IdOfAsync(fixture, "Daily review");
        var reader = await IdOfAsync(fixture, "Graded reader");

        fixture.Renderer.TryGetAttribute(id, "id", $"resources-delete-{reader}", "class", out _).Should().BeTrue();
        fixture.Renderer.TryGetAttribute(id, "id", $"resources-delete-{smart}", "class", out _).Should().BeFalse();
    }

    [Fact]
    public async Task AnotherLearnersResource_IsNotDeleted()
    {
        await using var fixture = await CreateAsync();
        var (_, page) = await fixture.Renderer.RenderAsync<ResourcesPage>();
        var theirs = await IdOfAsync(fixture, "Theirs");

        await fixture.Renderer.Dispatcher.InvokeAsync(() =>
            Members.Set(page, "askingDelete", new LearningResource { Id = theirs, Title = "Theirs" }));
        await fixture.Renderer.InvokeAsync(page, "ConfirmDeleteAsync");

        (await CountAsync(fixture, theirs)).Should().Be(1);
        fixture.Toasts.Should().Contain(t => t.Type == ToastType.Error);
    }

    private static async Task<ActivityPageFixture> CreateAsync()
    {
        var fixture = await ActivityPageFixture.CreateAsync();
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        db.LearningResources.AddRange(
            Resource(Owner, "Graded reader", false),
            Resource(Owner, "Daily review", true),
            Resource(Other, "Theirs", false));
        await db.SaveChangesAsync();
        return fixture;
    }

    private static LearningResource Resource(string owner, string title, bool smart) => new()
    {
        Title = title, UserProfileId = owner, IsSmartResource = smart, MediaType = "Article",
        Language = "Korean", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
    };

    private static async Task<string> IdOfAsync(ActivityPageFixture fixture, string title)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.LearningResources.Where(r => r.Title == title).Select(r => r.Id).SingleAsync();
    }

    private static async Task<int> CountAsync(ActivityPageFixture fixture, string id)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
            .LearningResources.CountAsync(r => r.Id == id);
    }

    private static async Task<int> CountOwnedByAsync(ActivityPageFixture fixture, string owner)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
            .LearningResources.CountAsync(r => r.UserProfileId == owner);
    }
}
