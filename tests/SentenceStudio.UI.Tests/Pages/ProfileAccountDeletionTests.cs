using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Contracts.Auth;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;
using SentenceStudio.Services.Progress;
using SentenceStudio.UI.Tests.Activities;
using SentenceStudio.WebUI.Services;
using ProfilePage = SentenceStudio.WebUI.Pages.Profile;

namespace SentenceStudio.UI.Tests.Pages;

/// <summary>
/// Deleting the account from the account page the web and MAUI apps share (issue 925): the page
/// asks <see cref="IAuthService.DeleteAccountWithOutcomeAsync"/>, which sends the API's
/// <c>DELETE /api/auth/account</c>, and signs out only after it succeeds. A refusal keeps the
/// person signed in and says why.
/// </summary>
public sealed class ProfileAccountDeletionTests
{
    private static readonly BlazorLocalizationService Text = new();

    [Fact]
    public async Task Deleting_AsksTheAuthServiceOnce_ThenSignsOutThroughTheWebsSignOutAddress()
    {
        var auth = new RecordingAuth(() => Task.FromResult(new AuthAccountDeletionResult(true)));
        await using var fixture = await CreateAsync(auth);
        var (id, _) = await fixture.Renderer.RenderAsync<ProfilePage>();

        await fixture.Renderer.ClickElementAsync(id, "data-testid", "profile-delete-account");
        await fixture.Renderer.ClickElementAsync(id, "data-testid", "profile-delete-confirm");

        auth.Deletes.Should().Be(1);
        fixture.Navigation.Visited.Should().ContainSingle().Which.Should().Be("/account-action/SignOut",
            "the web ends the session through the existing sign-out address; no web address deletes anything");
        fixture.Toasts.Should().Contain(t => t.Type == ToastType.Success);
    }

    [Theory]
    [InlineData(AccountDeletionProblem.PartlyRemoved, "Profile_DeletionPartlyRemoved")]
    [InlineData(AccountDeletionProblem.NothingRemoved, "Profile_DeletionNothingRemoved")]
    [InlineData(null, "Profile_DeletionUnconfirmed")]
    public async Task ARefusal_KeepsThePersonSignedIn_AndSaysWhy(string? detail, string key)
    {
        var auth = new RecordingAuth(() => Task.FromResult(new AuthAccountDeletionResult(false, detail)));
        await using var fixture = await CreateAsync(auth);
        var (id, _) = await fixture.Renderer.RenderAsync<ProfilePage>();

        await fixture.Renderer.ClickElementAsync(id, "data-testid", "profile-delete-account");
        await fixture.Renderer.ClickElementAsync(id, "data-testid", "profile-delete-confirm");

        auth.Deletes.Should().Be(1);
        fixture.Navigation.Visited.Should().BeEmpty("a refused deletion does not sign out");
        Text[key].Should().NotBe(key, "the text exists in the resources");
        fixture.Renderer.ElementTexts(id, "p", "data-testid", v => v == "profile-delete-error")
            .Should().ContainSingle().Which.Should().Be(Text[key]);
        if (detail is null)
            fixture.Renderer.RenderedText(id).Should().NotContain(Text["Profile_DeletionNothingRemoved"],
                "an answer that says nothing about what is gone is not 'nothing was removed'");
    }

    [Fact]
    public async Task WhileItRuns_CancelAndClose_DoNothing()
    {
        var pending = new TaskCompletionSource<AuthAccountDeletionResult>();
        var auth = new RecordingAuth(() => pending.Task);
        await using var fixture = await CreateAsync(auth);
        var (id, page) = await fixture.Renderer.RenderAsync<ProfilePage>();
        await fixture.Renderer.ClickElementAsync(id, "data-testid", "profile-delete-account");

        var running = fixture.Renderer.ClickElementAsync(id, "data-testid", "profile-delete-confirm");
        await fixture.Renderer.ClickElementAsync(id, "data-testid", "profile-delete-cancel");
        await fixture.Renderer.ClickElementAsync(id, "data-testid", "profile-delete-close");

        Members.Get<bool>(page, "showDeleteConfirm").Should().BeTrue("closing it would look as if the deletion had stopped");
        fixture.Renderer.TryGetAttribute(id, "data-testid", "profile-delete-cancel", "disabled", out _).Should().BeTrue();
        fixture.Renderer.TryGetAttribute(id, "data-testid", "profile-delete-close", "disabled", out _).Should().BeTrue();
        pending.SetResult(new AuthAccountDeletionResult(false, AccountDeletionProblem.NothingRemoved));
        await running;
        auth.Deletes.Should().Be(1);
    }

    [Fact]
    public async Task ADeletion_EvictsTheDepartingProfile_AfterSignOutClearedTheActiveId()
    {
        ActivityPageFixture? fixture = null;
        var auth = new RecordingAuth(() =>
        {
            // What IdentityAuthService.SignOutAsync does before it answers: the active id goes.
            fixture!.Preferences.ActiveId = string.Empty;
            return Task.FromResult(new AuthAccountDeletionResult(true));
        });
        fixture = await CreateAsync(auth);
        await using var disposing = fixture;
        var state = fixture.Services.GetRequiredService<IAppState>();
        state.CurrentUserProfile = new UserProfile { Id = ActivityPageFixture.OwnerA, Name = "Departing" };
        var (id, _) = await fixture.Renderer.RenderAsync<ProfilePage>();

        await fixture.Renderer.ClickElementAsync(id, "data-testid", "profile-delete-account");
        await fixture.Renderer.ClickElementAsync(id, "data-testid", "profile-delete-confirm");

        fixture.Preferences.ActiveId = ActivityPageFixture.OwnerA;
        state.CurrentUserProfile.Should().BeNull("the deleted account's cached profile must not outlive it");
        fixture.Navigation.Visited.Should().ContainSingle();
    }

    [Fact]
    public async Task ARefusal_KeepsTheCachedProfile()
    {
        var auth = new RecordingAuth(() => Task.FromResult(new AuthAccountDeletionResult(false, AccountDeletionProblem.NothingRemoved)));
        await using var fixture = await CreateAsync(auth);
        var state = fixture.Services.GetRequiredService<IAppState>();
        state.CurrentUserProfile = new UserProfile { Id = ActivityPageFixture.OwnerA, Name = "Staying" };
        var (id, _) = await fixture.Renderer.RenderAsync<ProfilePage>();

        await fixture.Renderer.ClickElementAsync(id, "data-testid", "profile-delete-account");
        await fixture.Renderer.ClickElementAsync(id, "data-testid", "profile-delete-confirm");

        state.CurrentUserProfile.Should().NotBeNull();
    }

    [Fact]
    public async Task AFailedCleanup_DoesNotKeepThePageFromSigningOut()
    {
        var auth = new RecordingAuth(() => Task.FromResult(new AuthAccountDeletionResult(true)));
        await using var fixture = await CreateAsync(auth, new ThrowingAppState());
        var (id, _) = await fixture.Renderer.RenderAsync<ProfilePage>();

        await fixture.Renderer.ClickElementAsync(id, "data-testid", "profile-delete-account");
        await fixture.Renderer.ClickElementAsync(id, "data-testid", "profile-delete-confirm");

        fixture.Navigation.Visited.Should().ContainSingle().Which.Should().Be("/account-action/SignOut");
    }

    private sealed class ThrowingAppState : IAppState
    {
        public UserProfile CurrentUserProfile
        {
            get => null!;
            set => throw new InvalidOperationException("cache unavailable");
        }

        public void Evict(string profileId) => throw new InvalidOperationException("cache unavailable");
    }

    private static async Task<ActivityPageFixture> CreateAsync(IAuthService auth, IAppState? appState = null) =>
        await ActivityPageFixture.CreateAsync(services =>
        {
            ActivityPageFixture.WithLearnerScope(services);
            services.AddSingleton(DispatchProxy.Create<IProgressService, DashboardStarterCreationTests.RecordingProgress>());
            if (appState is null)
                services.AddSingleton<IAppState, AppState>();
            else
                services.AddSingleton(appState);
            services.AddSingleton<ISearchQueryParser, SearchQueryParser>();
            services.AddSingleton(auth);
        });

    private sealed class RecordingAuth(Func<Task<AuthAccountDeletionResult>> answer) : IAuthService
    {
        public int Deletes { get; private set; }

        public Task<AuthAccountDeletionResult> DeleteAccountWithOutcomeAsync()
        {
            Deletes++;
            return answer();
        }

        public async Task<bool> DeleteAccountAsync() => (await DeleteAccountWithOutcomeAsync()).Deleted;
        public Task<AuthResult?> SignInAsync() => throw new NotSupportedException();
        public Task<AuthResult?> SignInAsync(string email, string password) => throw new NotSupportedException();
        public Task<AuthResult?> RegisterAsync(string email, string password, string displayName) => throw new NotSupportedException();
        public Task SignOutAsync() => throw new NotSupportedException("the page signs out through the web's address");
        public Task<bool> ChangePasswordAsync(string currentPassword, string newPassword) => throw new NotSupportedException();
        public Task<string?> GetAccessTokenAsync(string[] scopes) => Task.FromResult<string?>(null);
        public bool IsSignedIn => true;
        public string? UserName => "learner";
        public Task<bool> HasStoredSessionAsync() => Task.FromResult(true);
    }
}
