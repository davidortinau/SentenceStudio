using System.Text.RegularExpressions;
using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Contracts;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Services.Starting;
using SentenceStudio.Shared.Models;
using SentenceStudio.UI.Tests.Activities;
using SentenceStudio.WebUI.Pages;
using SentenceStudio.WebUI.Services;
using SentenceStudio.WebUI.Shared;
using static SentenceStudio.UI.Tests.Activities.ActivityPageFixture;

namespace SentenceStudio.UI.Tests.Starting;

/// <summary>The start's page and the introductions' card, over real repositories on scratch SQLite (docs/moeum.md, "Milestone 7").</summary>
public sealed class StartPageTests
{
    [Fact]
    public async Task Nobody_reaches_the_app_without_an_account_and_the_words_wait()
    {
        var world = new World();
        await using var fixture = await world.OpenAsync();
        var page = await PageAsync(fixture);
        fixture.Renderer.Everything(page).Should().Contain("First, two quick answers").And.Contain("Sign in or create an account");

        await ClickAsync(fixture, page, "start-begin");
        await ClickAsync(fixture, page, "start-word");
        // The number is larger than the word beside it, and the two are read as one line.
        Regex.Replace(fixture.Renderer.Everything(page), @"\s+", " ").Should().Contain("start-number 1 word").And.Contain("start-falls");
        await ClickAsync(fixture, page, "start-enough");
        // With a word tapped it is about a new account; the other form is one tap away, and neither asks for a name.
        fixture.Renderer.Everything(page).Should().Contain("Keep your word").And.Contain("confirmPassword").And.NotContain("displayName");
        await ClickAsync(fixture, page, "start-to-sign-in");
        fixture.Renderer.Everything(page).Should().Contain("rememberMe").And.NotContain("confirmPassword");

        fixture.Navigation.Visited.Should().BeEmpty();
        world.Draft!.Tapped.Should().HaveCount(1);
        (await fixture.RowsAsync<VocabularyWord>()).Should().BeEmpty();
    }

    [Fact]
    public async Task A_level_is_a_choice_with_a_state_and_its_words_are_counted_drawn_and_kept()
    {
        var world = new World();
        await using var fixture = await world.OpenAsync();
        var page = await PageAsync(fixture);
        await ClickAsync(fixture, page, "start-begin");
        string Shown() => Regex.Replace(fixture.Renderer.Everything(page), @"\s+", " ");
        Shown().Should().Contain("Studied Korean before?").And.Contain("Level 1, 881 words").And.NotContain("start-crowd");

        await ClickAsync(fixture, page, "start-level-1");
        Shown().Should().Contain("start-number 881 words").And.Contain("start-crowd-list");
        world.Draft!.Level.Should().Be(1);
        await ClickAsync(fixture, page, "start-level-1");
        Shown().Should().Contain("start-number 0 words").And.NotContain("start-crowd");
        await ClickAsync(fixture, page, "start-level-2");
        await ClickAsync(fixture, page, "start-enough");
        Shown().Should().Contain("2,809").And.Contain("confirmPassword");
    }

    [Fact]
    public async Task Each_screen_begins_at_its_top_and_a_tapped_word_leaves_the_page_where_it_is()
    {
        var world = new World();
        await using var fixture = await world.OpenAsync();
        int Tops() => world.Browser.Calls.Count(call => call == "resetScroll");
        var page = await PageAsync(fixture);
        var before = Tops();
        await ClickAsync(fixture, page, "start-begin");
        Tops().Should().Be(before + 1);
        await ClickAsync(fixture, page, "start-word");
        Tops().Should().Be(before + 1);
        await ClickAsync(fixture, page, "start-enough");
        Tops().Should().Be(before + 2);

        world.Browser.Failures["resetScroll"] = new InvalidOperationException("no browser");
        await ClickAsync(fixture, page, "start-back");
        fixture.Renderer.Everything(page).Should().Contain("start-enough", "the page works without it");
    }

    [Fact]
    public async Task A_failed_save_keeps_the_answers_and_the_next_try_ends_on_Study()
    {
        var world = new World { Owner = OwnerA, Fails = true };
        world.Draft = StartDraft.New("Korean", "English") with { LanguagesChosen = true, WordsDone = true, Tapped = ["물", "왜"] };
        await using var fixture = await world.OpenAsync();
        await NewAsync(fixture);
        var page = await PageAsync(fixture);
        fixture.Renderer.Everything(page).Should().Contain("Nothing was saved yet").And.Contain("start-retry");
        world.Draft!.Tapped.Should().Equal("물", "왜");
        fixture.Navigation.Visited.Should().BeEmpty();

        world.Fails = false;
        await ClickAsync(fixture, page, "start-retry");
        (await fixture.RowsAsync<VocabularyWord>()).Select(word => word.TargetLanguageTerm).Should().BeEquivalentTo("물", "왜");
        world.Draft.Should().BeNull();
        fixture.Navigation.Visited.Should().ContainSingle().Which.Should().EndWith("returnUrl=%2F");
        fixture.Services.GetRequiredService<IAppState>().CurrentUserProfile!.TargetCEFRLevel.Should().Be("A1");
    }

    [Fact]
    public async Task What_cannot_be_read_after_the_save_does_not_keep_anybody_from_Study()
    {
        var world = new World { Owner = OwnerA, ProfilesFail = true };
        world.Draft = StartDraft.New("Korean", "English") with { LanguagesChosen = true, WordsDone = true, Tapped = ["물"] };
        await using var fixture = await world.OpenAsync();
        await NewAsync(fixture);
        await PageAsync(fixture);
        (await fixture.RowsAsync<VocabularyWord>()).Should().HaveCount(1);
        fixture.Navigation.Visited.Should().ContainSingle();
    }

    [Fact]
    public async Task Only_the_language_an_account_lacks_is_asked_for()
    {
        var world = new World { Owner = OwnerA };
        await using var fixture = await world.OpenAsync();
        await fixture.SeedResourceAsync(OwnerA, ("물", "water"));
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            (await db.UserProfiles.SingleAsync(row => row.Id == OwnerA)).TargetLanguage = "";
            await db.SaveChangesAsync();
        }
        var page = await PageAsync(fixture);
        fixture.Renderer.Everything(page).Should().Contain("start-learning").And.NotContain("start-explain");
        await ClickAsync(fixture, page, "start-begin");
        (await fixture.RowsAsync<UserProfile>()).Single(row => row.Id == OwnerA).TargetLanguage.Should().Be("Korean");
        fixture.Navigation.Visited.Should().ContainSingle();
    }

    [Fact]
    public async Task The_screens_and_the_titles_are_in_the_language_things_are_explained_in()
    {
        var world = new World();
        await using var fixture = await world.OpenAsync();
        var page = await PageAsync(fixture);
        await fixture.Renderer.ChangeElementAsync(page, "start-explain", "Korean");
        fixture.Renderer.Everything(page).Should().Contain("먼저 두 가지만 알려 주세요");
        world.Draft!.Learning.Should().Be("English", "the two change places");
    }

    [Fact]
    public async Task An_existing_learner_goes_to_Study_in_their_own_language()
    {
        var world = new World { Owner = OwnerA };
        world.Draft = StartDraft.New("English", "Korean") with { LanguagesChosen = true };
        await using var fixture = await world.OpenAsync();
        await fixture.SeedResourceAsync(OwnerA, ("물", "water"));
        var page = await PageAsync(fixture);
        fixture.Navigation.Visited.Should().ContainSingle().Which.Should().Contain("culture=en");
        fixture.Services.GetRequiredService<BlazorLocalizationService>().Culture.Name.Should().Be("en");
        _ = page;
    }

    [Fact]
    public async Task An_introduction_is_shown_to_a_new_account_until_got_it()
    {
        var world = new World { Owner = OwnerA };
        await using var fixture = await world.OpenAsync();
        await NewAsync(fixture, days: -1);
        (await CardAsync(fixture)).Should().NotContain("This is Study", "the account is an older one");
        await NewAsync(fixture);
        var (id, _) = await fixture.Renderer.RenderAsync<TabIntro>(Microsoft.AspNetCore.Components.ParameterView.FromDictionary(
            new Dictionary<string, object?> { [nameof(TabIntro.Tab)] = IntroducedTab.Study }));
        fixture.Renderer.Everything(id).Should().Contain("This is Study");
        await ClickAsync(fixture, id, "intro-study-got-it");
        fixture.Renderer.Everything(id).Should().NotContain("This is Study");
        (await CardAsync(fixture)).Should().NotContain("This is Study");
    }

    /// <summary>In a MAUI app a new language is no page load, and nothing around these two draws them again.</summary>
    [Fact]
    public async Task The_introduction_and_the_account_card_follow_a_change_of_the_language_on_the_page()
    {
        var world = new World { Owner = OwnerA };
        await using var fixture = await world.OpenAsync();
        await NewAsync(fixture);
        var localize = fixture.Services.GetRequiredService<BlazorLocalizationService>();
        await fixture.Renderer.Dispatcher.InvokeAsync(() => localize.SetCulture("en"));
        var (intro, _) = await fixture.Renderer.RenderAsync<TabIntro>(Microsoft.AspNetCore.Components.ParameterView.FromDictionary(
            new Dictionary<string, object?> { [nameof(TabIntro.Tab)] = IntroducedTab.Study }));
        var (account, _) = await fixture.Renderer.RenderAsync<AccountCard>();
        fixture.Renderer.Everything(intro).Should().Contain("This is Study");
        fixture.Renderer.Everything(account).Should().Contain("Logout");

        await fixture.Renderer.Dispatcher.InvokeAsync(() => localize.SetCulture("ko"));

        fixture.Renderer.Everything(intro).Should().Contain(localize["Intro_StudyTitle"]).And.NotContain("This is Study");
        fixture.Renderer.Everything(account).Should().Contain("로그아웃").And.NotContain("Logout");
    }

    private static async Task<string> CardAsync(ActivityPageFixture fixture)
    {
        var (id, _) = await fixture.Renderer.RenderAsync<TabIntro>(Microsoft.AspNetCore.Components.ParameterView.FromDictionary(
            new Dictionary<string, object?> { [nameof(TabIntro.Tab)] = IntroducedTab.Study }));
        return fixture.Renderer.Everything(id);
    }

    private static async Task<int> PageAsync(ActivityPageFixture fixture)
    {
        var (id, _) = await fixture.Renderer.RenderAsync<StartPage>();
        fixture.Renderer.Unhandled.Should().BeEmpty();
        return id;
    }

    private static async Task ClickAsync(ActivityPageFixture fixture, int page, string id)
    {
        await fixture.Renderer.ClickElementAsync(page, "data-testid", id);
        fixture.Renderer.Unhandled.Should().BeEmpty();
    }

    private static async Task NewAsync(ActivityPageFixture fixture, int days = 1)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        foreach (var profile in await db.UserProfiles.ToListAsync())
            profile.CreatedAt = StartDefaults.NewAccountsFrom.AddDays(days);
        await db.SaveChangesAsync();
    }

    private sealed class World : AuthenticationStateProvider, IStartDraftStore, IStartStore
    {
        private StartRepository? _store;

        public string? Owner { get; init; }
        public StartDraft? Draft { get; set; }
        public bool Fails { get; set; }
        public bool ProfilesFail { get; init; }
        public ScriptedJsRuntime Browser { get; } = new();

        public Task<ActivityPageFixture> OpenAsync() => CreateAsync(services =>
        {
            WithLearnerScope(services);
            services.AddSingleton<AuthenticationStateProvider>(this);
            services.AddSingleton<IStartDraftStore>(this);
            services.AddSingleton<IStartStore>(sp =>
            {
                _store = ActivatorUtilities.CreateInstance<StartRepository>(sp);
                return this;
            });
            if (ProfilesFail)
                services.AddSingleton(ThrowingStub<SentenceStudio.Data.Stores.IUserProfileAppStore>.Create());
            services.AddSingleton<Microsoft.JSInterop.IJSRuntime>(Browser);
            services.AddSingleton<IAuthService>(ThrowingStub<IAuthService>.Create());
            services.AddSingleton<IAppState, AppState>();
            services.AddSingleton<IStartConfirmation, ServerStartConfirmation>();
            services.AddSingleton<IStarterWordWriter, StarterWordWriter>();
            services.AddTransient(sp => new StartPresenter(this, sp.GetRequiredService<IStartStore>(), sp.GetRequiredService<IStartConfirmation>(),
                sp.GetRequiredService<IStarterWordWriter>(), sp.GetRequiredService<BlazorLocalizationService>().Get, () => "en-US",
                Microsoft.Extensions.Logging.Abstractions.NullLogger<StartPresenter>.Instance, (learning, explainIn) => StartWords.For(learning, explainIn, true)));
        });

        public override Task<AuthenticationState> GetAuthenticationStateAsync() => Task.FromResult(new AuthenticationState(new ClaimsPrincipal(
            Owner is null ? new ClaimsIdentity() : new ClaimsIdentity([new(AuthClaimTypes.UserProfileId, Owner), new(ClaimTypes.Email, "jamie@example.test")], "test"))));

        public Task<StartDraft?> ReadAsync(CancellationToken cancellationToken = default) => Task.FromResult(Draft);

        public Task WriteAsync(StartDraft draft, CancellationToken cancellationToken = default)
        {
            Draft = draft;
            return Task.CompletedTask;
        }

        public Task RemoveAsync(CancellationToken cancellationToken = default)
        {
            Draft = null;
            return Task.CompletedTask;
        }

        public Task<StartAccount?> LookAsync(string owner, IReadOnlyCollection<string> ids, CancellationToken cancellationToken = default) =>
            _store!.LookAsync(owner, ids, cancellationToken);

        public Task<IReadOnlySet<int>> AddedLevelsAsync(string owner, string language, CancellationToken cancellationToken = default) =>
            _store!.AddedLevelsAsync(owner, language, cancellationToken);

        public Task SaveAsync(StartSave save, CancellationToken cancellationToken = default) =>
            Fails ? throw new InvalidOperationException("The database is away.") : _store!.SaveAsync(save, cancellationToken);
    }
}
