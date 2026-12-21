using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Data;
using SentenceStudio.Shared.Models;
using SentenceStudio.UI.Tests.Activities;
using SentenceStudio.WebUI.Services;
using SkillsPage = SentenceStudio.WebUI.Pages.Skills;

namespace SentenceStudio.UI.Tests.Library;

/// <summary>
/// Backport B82, Skills: the web and MAUI list gets the iOS list's search, archive view,
/// Archive/Restore and Delete (asks first), through the owner-scoped repository calls. A skill
/// Sam archived can be restored here now. Each test holds a second learner's skills too, which
/// nothing here may show or change.
/// </summary>
public sealed class SkillsListActionsTests : IDisposable
{
    private const string Owner = ActivityPageFixture.OwnerA;
    private const string Other = ActivityPageFixture.OwnerB;
    private readonly System.Globalization.CultureInfo _culture = System.Globalization.CultureInfo.CurrentCulture;
    private readonly System.Globalization.CultureInfo _uiCulture = System.Globalization.CultureInfo.CurrentUICulture;

    public void Dispose()
    {
        System.Globalization.CultureInfo.CurrentCulture = _culture;
        System.Globalization.CultureInfo.CurrentUICulture = _uiCulture;
    }

    [Fact]
    public async Task TheSearch_MatchesTitlesAndDescriptions_OfTheLearnersSkillsOnly()
    {
        await using var fixture = await CreateAsync();
        var (id, page) = await fixture.Renderer.RenderAsync<SkillsPage>();
        Shown(page).Should().BeEquivalentTo(["Particles", "Past tense"], "the other learner's skills and the archived one are not listed");

        await fixture.Renderer.ChangeElementAsync(id, "skills-search", "past", "oninput");
        Shown(page).Should().Equal("Past tense");

        await fixture.Renderer.ChangeElementAsync(id, "skills-search", "은/는", "oninput");
        Shown(page).Should().Equal("Particles");

        await fixture.Renderer.ChangeElementAsync(id, "skills-search", "zzz", "oninput");
        Shown(page).Should().BeEmpty();
        fixture.Renderer.TryGetAttribute(id, "id", "skills-no-results", "class", out _).Should().BeTrue();
    }

    [Fact]
    public async Task Archive_MovesTheSkillToTheArchive_AndRestoreBringsItBack()
    {
        await using var fixture = await CreateAsync();
        var (id, page) = await fixture.Renderer.RenderAsync<SkillsPage>();
        var particles = await IdOfAsync(fixture, "Particles");

        await fixture.Renderer.ClickElementAsync(id, "id", $"skills-archive-{particles}");

        Shown(page).Should().Equal("Past tense");
        (await ArchivedAsync(fixture, particles)).Should().BeTrue();
        Members.Get<string?>(page, "feedbackKey").Should().Be("Skills_ArchivedSuccess");

        await fixture.Renderer.ClickElementAsync(id, "id", "skills-show-archived");
        Shown(page).Should().BeEquivalentTo(["Particles", "Archived by Sam"], "the archive lists the learner's archived skills only");

        await fixture.Renderer.ClickElementAsync(id, "id", $"skills-archive-{particles}");

        (await ArchivedAsync(fixture, particles)).Should().BeFalse();
        Shown(page).Should().Equal("Archived by Sam");
        Members.Get<string?>(page, "feedbackKey").Should().Be("Skills_RestoredSuccess");
        (await OtherLearnersAsync(fixture)).Should().BeEquivalentTo([("Theirs", false), ("Theirs archived", true)]);
        fixture.Renderer.Unhandled.Should().BeEmpty();
    }

    [Theory]
    [InlineData("en", "Delete \"Past tense\"? This cannot be undone.")]
    [InlineData("ko", "\"Past tense\"을(를) 삭제하시겠습니까? 이 작업은 취소할 수 없습니다.")]
    public async Task Delete_AsksFirst_CancelKeepsTheSkill_AndConfirmDeletesIt(string culture, string question)
    {
        await using var fixture = await CreateAsync();
        fixture.Services.GetRequiredService<BlazorLocalizationService>().SetCulture(culture);
        var (id, page) = await fixture.Renderer.RenderAsync<SkillsPage>();
        var past = await IdOfAsync(fixture, "Past tense");

        await fixture.Renderer.ClickElementAsync(id, "id", $"skills-delete-{past}");
        fixture.Renderer.RenderedText(id).Should().Contain(question);
        await fixture.Renderer.ClickElementAsync(id, "id", "skills-delete-cancel");
        (await CountAsync(fixture, past)).Should().Be(1, "Cancel deletes nothing");

        await fixture.Renderer.ClickElementAsync(id, "id", $"skills-delete-{past}");
        await fixture.Renderer.ClickElementAsync(id, "id", "skills-delete-confirm");

        (await CountAsync(fixture, past)).Should().Be(0);
        Shown(page).Should().Equal("Particles");
        Members.Get<string?>(page, "feedbackKey").Should().Be("SkillEdit_DeletedSuccess");
        (await OtherLearnersAsync(fixture)).Should().HaveCount(2, "the other learner's skills stay");
    }

    [Fact]
    public async Task AnotherLearnersSkill_CannotBeArchivedOrDeletedFromThisPage()
    {
        await using var fixture = await CreateAsync();
        var (_, page) = await fixture.Renderer.RenderAsync<SkillsPage>();
        var theirs = await IdOfAsync(fixture, "Theirs");

        await fixture.Renderer.InvokeAsync(page, "ToggleArchivedAsync", theirs);
        await fixture.Renderer.Dispatcher.InvokeAsync(() =>
            Members.Set(page, "askingDelete", new SkillProfile { Id = theirs, Title = "Theirs" }));
        await fixture.Renderer.InvokeAsync(page, "ConfirmDeleteAsync");

        (await OtherLearnersAsync(fixture)).Should().BeEquivalentTo([("Theirs", false), ("Theirs archived", true)]);
        Members.Get<string?>(page, "feedbackKey").Should().Be("SkillEdit_NotFound", "the repository refuses another learner's skill");
    }

    [Fact]
    public async Task WithNoActiveLearner_NothingIsListed()
    {
        await using var fixture = await CreateAsync();
        fixture.Preferences.ActiveId = string.Empty;
        var (_, page) = await fixture.Renderer.RenderAsync<SkillsPage>();

        Shown(page).Should().BeEmpty();
    }

    private static List<string> Shown(SkillsPage page) =>
        Members.Get<List<SkillProfile>>(page, "Matching").Select(profile => profile.Title!).ToList();

    private static async Task<ActivityPageFixture> CreateAsync()
    {
        var fixture = await ActivityPageFixture.CreateAsync();
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        db.SkillProfiles.AddRange(
            Skill(Owner, "Particles", "은/는 and 이/가", false),
            Skill(Owner, "Past tense", "-았/었어요", false),
            Skill(Owner, "Archived by Sam", null, true),
            Skill(Other, "Theirs", "past", false),
            Skill(Other, "Theirs archived", null, true));
        await db.SaveChangesAsync();
        return fixture;
    }

    private static SkillProfile Skill(string owner, string title, string? description, bool archived) => new()
    {
        Title = title, Description = description, UserProfileId = owner, IsArchived = archived,
        CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
    };

    private static async Task<string> IdOfAsync(ActivityPageFixture fixture, string title)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.SkillProfiles.Where(s => s.Title == title).Select(s => s.Id).SingleAsync();
    }

    private static async Task<bool> ArchivedAsync(ActivityPageFixture fixture, string id)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.SkillProfiles.Where(s => s.Id == id).Select(s => s.IsArchived).SingleAsync();
    }

    private static async Task<int> CountAsync(ActivityPageFixture fixture, string id)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.SkillProfiles.CountAsync(s => s.Id == id);
    }

    private static async Task<List<(string, bool)>> OtherLearnersAsync(ActivityPageFixture fixture)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return (await db.SkillProfiles.Where(s => s.UserProfileId == Other).ToListAsync())
            .Select(s => (s.Title!, s.IsArchived)).ToList();
    }
}
