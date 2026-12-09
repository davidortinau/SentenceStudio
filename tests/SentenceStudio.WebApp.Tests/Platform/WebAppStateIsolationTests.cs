using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Abstractions;
using SentenceStudio.Contracts;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;
using SentenceStudio.WebApp.Platform;

namespace SentenceStudio.WebApp.Tests.Platform;

/// <summary>
/// The app state the shared pages read the signed-in learner's profile from, resolved the way the
/// WebApp resolves it: the core registration and the WebApp's own preferences, which take the
/// active profile from the request's sign-in or the circuit's. Two learners on one server must
/// never see each other's profile: the dashboard loads a learner's own resources and skills for
/// the profile id it finds there (issue #759).
/// </summary>
public sealed class WebAppStateIsolationTests : IDisposable
{
    private const string LearnerA = "app-state-learner-a";
    private const string LearnerB = "app-state-learner-b";

    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "ss-webapp-state-" + Guid.NewGuid().ToString("N"));
    private readonly HttpContextAccessor _http = new();
    private readonly CircuitUserStateAccessor _circuit = new();
    private readonly ServiceProvider _services;

    public WebAppStateIsolationTests()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IPreferencesService>(new WebPreferencesService(
            Path.Combine(_root, "preferences.json"),
            _http,
            _circuit,
            NullLogger<WebPreferencesService>.Instance));
        services.AddSentenceStudioCoreServices();
        _services = services.BuildServiceProvider();
    }

    public void Dispose()
    {
        _services.Dispose();
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public void CircuitLearners_EachSeeOnlyTheirOwnProfile()
    {
        var state = _services.GetRequiredService<IAppState>();

        AsCircuit(LearnerA);
        state.CurrentUserProfile = Profile(LearnerA, "Learner A");

        AsCircuit(LearnerB);
        state.CurrentUserProfile.Should().BeNull("learner B has not loaded a profile yet");

        state.CurrentUserProfile = Profile(LearnerB, "Learner B");

        AsCircuit(LearnerA);
        state.CurrentUserProfile!.Id.Should().Be(LearnerA);
        state.CurrentUserProfile.Name.Should().Be("Learner A");

        AsCircuit(LearnerB);
        state.CurrentUserProfile!.Id.Should().Be(LearnerB);
    }

    [Fact]
    public void RequestLearners_EachSeeOnlyTheirOwnProfile()
    {
        var state = _services.GetRequiredService<IAppState>();

        AsRequest(LearnerA);
        state.CurrentUserProfile = Profile(LearnerA, "Learner A");

        AsRequest(LearnerB);
        state.CurrentUserProfile.Should().BeNull("learner B has not loaded a profile yet");
    }

    [Fact]
    public void SignedOutCaller_SeesNoProfile()
    {
        var state = _services.GetRequiredService<IAppState>();

        AsCircuit(LearnerA);
        state.CurrentUserProfile = Profile(LearnerA, "Learner A");

        _circuit.Current = null;
        _http.HttpContext = null;
        state.CurrentUserProfile.Should().BeNull("no owner means no profile");
    }

    [Fact]
    public void ClearingTheProfile_LeavesTheOtherLearnersProfile()
    {
        var state = _services.GetRequiredService<IAppState>();

        AsCircuit(LearnerA);
        state.CurrentUserProfile = Profile(LearnerA, "Learner A");
        AsCircuit(LearnerB);
        state.CurrentUserProfile = Profile(LearnerB, "Learner B");

        state.CurrentUserProfile = null;
        state.CurrentUserProfile.Should().BeNull();

        AsCircuit(LearnerA);
        state.CurrentUserProfile!.Id.Should().Be(LearnerA);
    }

    [Fact]
    public void Logout_EvictsTheDepartingProfile_SoSigningBackInDoesNotBringItBack()
    {
        // The device's order (NavMenu, Onboarding, the Account menu): the profile is evicted while
        // the active profile id is still there, then sign-out removes the id, then the same
        // account signs in again without the app state being replaced.
        var preferences = new InMemoryPreferences();
        using var provider = new ServiceCollection()
            .AddSingleton<IPreferencesService>(preferences)
            .AddSingleton<IAppState, AppState>()
            .BuildServiceProvider();
        var state = provider.GetRequiredService<IAppState>();

        preferences.Set("active_profile_id", LearnerA);
        var cached = Profile(LearnerA, "Name before sign-out");
        state.CurrentUserProfile = cached;

        state.CurrentUserProfile = null;
        preferences.Remove("active_profile_id");
        state.CurrentUserProfile.Should().BeNull();

        preferences.Set("active_profile_id", LearnerA);
        state.CurrentUserProfile.Should().BeNull(
            "the profile cached before sign-out is stale once the learner has changed it elsewhere");
    }

    private sealed class InMemoryPreferences : IPreferencesService
    {
        private readonly Dictionary<string, object> _values = new();

        public T Get<T>(string key, T defaultValue)
            => _values.TryGetValue(key, out var value) && value is T typed ? typed : defaultValue;

        public void Set<T>(string key, T value) => _values[key] = value!;

        public void Remove(string key) => _values.Remove(key);

        public void Clear() => _values.Clear();
    }

    private void AsCircuit(string profileId)
    {
        _http.HttpContext = null;
        _circuit.Current = new CircuitUserState("identity-" + profileId, profileId);
    }

    private void AsRequest(string profileId)
    {
        _circuit.Current = null;
        var identity = new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, "identity-" + profileId),
                new Claim(AuthClaimTypes.UserProfileId, profileId),
            ],
            authenticationType: "test");
        _http.HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) };
    }

    private static UserProfile Profile(string id, string name) => new() { Id = id, Name = name };
}
