using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Abstractions;
using SentenceStudio.Contracts;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;
using SentenceStudio.WebApp.Platform;

namespace SentenceStudio.WebApp.Tests.Platform;

/// <summary>
/// The resources a learner is handed, on an isolated SQLite database with the real web
/// preferences, the core registration and the resource repository. The dashboard takes the owner
/// from the app state's profile first and from the preferences after that
/// (<c>Index.razor</c>, <c>ResolveActiveProfileId</c>); with one process serving two learners,
/// each must get only their own resources (issue #759).
/// </summary>
public sealed class WebAppResourceIsolationTests : IDisposable
{
    private const string LearnerA = "resource-learner-a";
    private const string LearnerB = "resource-learner-b";

    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "ss-webapp-resources-" + Guid.NewGuid().ToString("N"));
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly HttpContextAccessor _http = new();
    private readonly CircuitUserStateAccessor _circuit = new();
    private readonly ServiceProvider _services;

    public WebAppResourceIsolationTests()
    {
        _connection.Open();
        Directory.CreateDirectory(_root);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<ApplicationDbContext>(options => options.UseSqlite(_connection));
        services.AddSingleton<IFileSystemService>(
            new WebFileSystemService(_root, Path.Combine(_root, "raw-assets")));
        services.AddSingleton<IPreferencesService>(new WebPreferencesService(
            Path.Combine(_root, "preferences.json"),
            _http,
            _circuit,
            NullLogger<WebPreferencesService>.Instance));
        services.AddSentenceStudioCoreServices();
        services.AddSentenceStudioEfData();
        _services = services.BuildServiceProvider();

        using var scope = _services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        db.Database.EnsureCreated();
        db.UserProfiles.AddRange(
            new UserProfile { Id = LearnerA, Name = "Learner A", CreatedAt = DateTime.UtcNow },
            new UserProfile { Id = LearnerB, Name = "Learner B", CreatedAt = DateTime.UtcNow });
        db.LearningResources.AddRange(
            Resource("resource-of-a", "Only A's resource", LearnerA),
            Resource("resource-of-b", "Only B's resource", LearnerB));
        db.SaveChanges();
    }

    public void Dispose()
    {
        _services.Dispose();
        _connection.Dispose();
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public async Task AfterAnotherLearnerLoadedTheirProfile_EachLearnerGetsOnlyTheirOwnResources()
    {
        var state = _services.GetRequiredService<IAppState>();

        AsCircuit(LearnerA);
        state.CurrentUserProfile = Profile(LearnerA);

        AsCircuit(LearnerB);
        (await ResourcesForTheDashboardAsync()).Should().Equal(new[] { "Only B's resource" },
            "A's cached profile must not decide whose resources B is handed");

        state.CurrentUserProfile = Profile(LearnerB);
        (await ResourcesForTheDashboardAsync()).Should().Equal(new[] { "Only B's resource" });

        AsCircuit(LearnerA);
        (await ResourcesForTheDashboardAsync()).Should().Equal(new[] { "Only A's resource" });
    }

    [Fact]
    public async Task OnRequestsToo_EachLearnerGetsOnlyTheirOwnResources()
    {
        var state = _services.GetRequiredService<IAppState>();

        AsRequest(LearnerA);
        state.CurrentUserProfile = Profile(LearnerA);

        AsRequest(LearnerB);
        (await ResourcesForTheDashboardAsync()).Should().Equal(new[] { "Only B's resource" });
    }

    [Fact]
    public async Task ASignedOutCaller_GetsNoResources()
    {
        var state = _services.GetRequiredService<IAppState>();

        AsCircuit(LearnerA);
        state.CurrentUserProfile = Profile(LearnerA);

        _circuit.Current = null;
        _http.HttpContext = null;
        (await ResourcesForTheDashboardAsync()).Should().BeEmpty("no owner means no data");
    }

    /// <summary>
    /// What the dashboard does: the owner is the app state's profile, else the active profile in
    /// the preferences, and an absent owner is given no resources without asking the database.
    /// </summary>
    private async Task<List<string?>> ResourcesForTheDashboardAsync()
    {
        var state = _services.GetRequiredService<IAppState>();
        var preferences = _services.GetRequiredService<IPreferencesService>();
        var owner = state.CurrentUserProfile?.Id;
        if (string.IsNullOrWhiteSpace(owner))
            owner = preferences.Get("active_profile_id", string.Empty);

        if (string.IsNullOrWhiteSpace(owner))
            return [];

        var repository = _services.GetRequiredService<LearningResourceRepository>();
        var resources = await repository.GetAllResourcesLightweightAsync(userProfileId: owner);
        return resources.Select(r => r.Title).ToList();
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

    private static UserProfile Profile(string id) => new() { Id = id, Name = id };

    private static LearningResource Resource(string id, string title, string owner) => new()
    {
        Id = id,
        Title = title,
        MediaType = "Vocabulary List",
        Language = "Korean",
        UserProfileId = owner,
        CreatedAt = DateTime.UtcNow,
        UpdatedAt = DateTime.UtcNow,
    };
}
