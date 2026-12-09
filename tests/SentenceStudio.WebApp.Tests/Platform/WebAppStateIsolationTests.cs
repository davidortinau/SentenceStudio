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
