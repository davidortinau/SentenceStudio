using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Data;
using SentenceStudio.Shared.Models;
using SentenceStudio.UI.Tests.Activities;
using SentenceStudio.WebUI.Services;
using SentenceStudio.WebUI.Shared;

namespace SentenceStudio.UI.Tests.Settings;

/// <summary>
/// The Settings card for study settings by language (docs/settings-by-language.md), on the page
/// the WebApp and the MAUI heads both run: where each control's change is stored, for the signed-in
/// learner only.
/// </summary>
public sealed class LanguageStudySettingsTests
{
    private const string Owner = ActivityPageFixture.OwnerA;
    private const string Other = ActivityPageFixture.OwnerB;

    [Fact]
    public async Task LookingAtOneLanguageOfSeveral_AChangeIsThatLanguagesOwn_AndAResetTakesItAway()
    {
        await using var fixture = await CreateAsync(("Korean", "Korean,Spanish"));
        var (id, _) = await fixture.Renderer.RenderAsync<LanguageStudySettings>();

        await fixture.Renderer.ChangeElementAsync(id, "language-settings-scope", "Korean");
        await fixture.Renderer.ChangeElementAsync(id, "language-settings-session-length", "45");
        await fixture.Renderer.ChangeElementAsync(id, "language-settings-current-level", "topik:4");

        (await OwnAsync(fixture, Owner, "Korean", LearnerSettings.SessionMinutes)).Should().Be("45");
        (await OwnAsync(fixture, Owner, "Korean", LearnerSettings.CurrentLevel)).Should().Be("topik:4");
        (await ProfileAsync(fixture, Owner)).PreferredSessionMinutes.Should().Be(20, "the value for all languages is untouched");
        fixture.Renderer.RenderedText(id).Should().Contain("Only for Korean");
        (await RowsOfAsync(fixture, Other)).Should().BeEmpty("the other learner holds nothing of this");

        await fixture.Renderer.ClickElementAsync(id, "data-testid", "language-settings-session-length-reset");

        (await OwnAsync(fixture, Owner, "Korean", LearnerSettings.SessionMinutes)).Should().BeNull();
        fixture.Renderer.RenderedText(id).Should().NotContain("Only for Korean");
        fixture.Toasts.Should().BeEmpty();
        fixture.Renderer.Unhandled.Should().BeEmpty();
    }

    [Fact]
    public async Task InAllLanguages_AChangeIsTheProfilesValue()
    {
        await using var fixture = await CreateAsync(("Korean", "Korean,Spanish"));
        var (id, _) = await fixture.Renderer.RenderAsync<LanguageStudySettings>();

        await fixture.Renderer.ChangeElementAsync(id, "language-settings-session-length", "30");

        (await ProfileAsync(fixture, Owner)).PreferredSessionMinutes.Should().Be(30);
        (await ProfileAsync(fixture, Other)).PreferredSessionMinutes.Should().Be(20);
        (await RowsOfAsync(fixture, Owner)).Should().BeEmpty();
        fixture.Renderer.Unhandled.Should().BeEmpty();
    }

    [Fact]
    public async Task WithOneStudyLanguage_ThereIsNoPicker_AndAChangeIsTheProfilesValue()
    {
        await using var fixture = await CreateAsync(("Korean", null));
        var (id, _) = await fixture.Renderer.RenderAsync<LanguageStudySettings>();

        fixture.Renderer.RenderedText(id).Should().NotContain("All languages", "one language needs no picker")
            .And.Contain("Session length");

        await fixture.Renderer.ChangeElementAsync(id, "language-settings-session-length", "10");
        await fixture.Renderer.ChangeElementAsync(id, "language-settings-current-level", "topik:2");

        (await ProfileAsync(fixture, Owner)).PreferredSessionMinutes.Should().Be(10);
        (await OwnAsync(fixture, Owner, "Korean", LearnerSettings.SessionMinutes)).Should().BeNull();
        (await OwnAsync(fixture, Owner, "Korean", LearnerSettings.CurrentLevel)).Should().Be("topik:2", "a level is always the language's own");
        fixture.Renderer.Unhandled.Should().BeEmpty();
    }

    [Fact]
    public async Task TheAppLanguageIsAppliedOnlyWhenTheChangeMovedIt()
    {
        await using var fixture = await CreateAsync(("Korean", "Korean,Spanish"));
        var (id, _) = await fixture.Renderer.RenderAsync<LanguageStudySettings>();
        await fixture.Renderer.ChangeElementAsync(id, "language-settings-scope", "Korean");

        await fixture.Renderer.ChangeElementAsync(id, "language-settings-current-level", "topik:1");
        fixture.Navigation.Visited.Should().BeEmpty("a level does not move the app language");

        try
        {
            // Korean is the language being studied, so its choice is the app's language now.
            await fixture.Renderer.ChangeElementAsync(id, "language-settings-app-language-target", true);

            (await OwnAsync(fixture, Owner, "Korean", LearnerSettings.DisplayLanguage)).Should().Be(LearnerSettings.DisplayTarget);
            fixture.Navigation.Visited.Should().ContainSingle()
                .Which.Should().StartWith("/account-action/SetCulture?culture=ko&");
        }
        finally
        {
            fixture.Services.GetRequiredService<BlazorLocalizationService>().SetCulture(new System.Globalization.CultureInfo("en"));
        }
    }

    [Fact]
    public async Task AValueTheLanguageCannotHold_IsRefusedAndSaid()
    {
        await using var fixture = await CreateAsync(("Korean", "Korean,Spanish"));
        var (id, _) = await fixture.Renderer.RenderAsync<LanguageStudySettings>();
        await fixture.Renderer.ChangeElementAsync(id, "language-settings-scope", "Korean");

        await fixture.Renderer.ChangeElementAsync(id, "language-settings-session-length", "17");

        (await RowsOfAsync(fixture, Owner)).Should().BeEmpty();
        fixture.Toasts.Should().ContainSingle(toast => toast.Type == ToastType.Error);
        fixture.Renderer.Unhandled.Should().BeEmpty();
    }

    private static async Task<ActivityPageFixture> CreateAsync((string Target, string? Targets) languages)
    {
        var fixture = await ActivityPageFixture.CreateAsync(services =>
        {
            ActivityPageFixture.WithLearnerScope(services);
            // The card shows a voice picker, which reads the voices offered.
            services.AddSingleton<SentenceStudio.Services.Speech.IVoiceDiscoveryService>(new OfferedVoices());
        });
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        // The fixture seeds both learners; these are the fields the card reads.
        foreach (var owner in new[] { Owner, Other })
        {
            var profile = await db.UserProfiles.SingleAsync(row => row.Id == owner);
            profile.NativeLanguage = "English";
            profile.TargetLanguage = languages.Target;
            profile.TargetLanguages = languages.Targets;
            profile.DisplayLanguage = "English";
            profile.PreferredSessionMinutes = 20;
            profile.TargetCEFRLevel = null;
        }
        await db.SaveChangesAsync();
        return fixture;
    }

    private static async Task<UserProfile> ProfileAsync(ActivityPageFixture fixture, string owner)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
            .UserProfiles.AsNoTracking().SingleAsync(row => row.Id == owner);
    }

    private static async Task<List<LearnerSetting>> RowsOfAsync(ActivityPageFixture fixture, string owner)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
            .LearnerSettings.AsNoTracking().Where(row => row.UserProfileId == owner).ToListAsync();
    }

    private static async Task<string?> OwnAsync(ActivityPageFixture fixture, string owner, string language, string name) =>
        (await RowsOfAsync(fixture, owner)).SingleOrDefault(row => row.Language == language && row.Name == name)?.Value;
}
