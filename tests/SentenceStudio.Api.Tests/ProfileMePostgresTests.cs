using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using CoreSync;
using CoreSync.PostgreSQL;
using Microsoft.EntityFrameworkCore;
using SentenceStudio.Api.Tests.AppOperations;
using SentenceStudio.Api.Tests.Infrastructure;
using SentenceStudio.Api.Tests.Sync;
using SentenceStudio.Data;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Api.Tests;

/// <summary>
/// Two owners on a throwaway PostgreSQL database (APP_OPERATION_PG_TEST_CONNECTION):
/// PUT /api/v1/profile/me changes only the token owner's row. Owner B's token can
/// never change owner A, and a token without an owner writes nothing.
/// </summary>
public sealed class ProfileMePostgresTests : IClassFixture<ProfileMePostgresFixture>
{
    private readonly ProfileMePostgresFixture _fixture;

    public ProfileMePostgresTests(ProfileMePostgresFixture fixture) => _fixture = fixture;

    [ApplicationOperationPostgresFact]
    public async Task OwnerSavesOwnProfile_OtherOwnerUnchanged()
    {
        var (a, b) = await _fixture.SeedOwnersAsync();
        using var client = _fixture.ClientFor(a);

        using var response = await client.PutAsJsonAsync("/api/v1/profile/me",
            ProfileMeEndpointTests.ValidBody("Owner A saved"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var storedA = await _fixture.GetAsync(a);
        Assert.Equal("Owner A saved", storedA.Name);
        Assert.Equal("Japanese", storedA.NativeLanguage);
        Assert.Equal("French", storedA.TargetLanguage);
        Assert.Equal("Korean", storedA.DisplayLanguage);
        Assert.Equal(45, storedA.PreferredSessionMinutes);
        Assert.Equal("C1", storedA.TargetCEFRLevel);
        Assert.Equal($"{a}@example.test", storedA.Email);
        Assert.Equal("sk-a", storedA.OpenAI_APIKey);
        _fixture.AssertSeeded(await _fixture.GetAsync(b), b);
    }

    // docs/known-words-plan.md: the Learning mode is saved for the token's owner only, by name,
    // and nothing else on the profile changes.
    [ApplicationOperationPostgresFact]
    public async Task LearningMode_IsSavedForTheTokenOwnerOnly_AndRefusesUnknownValues()
    {
        var (a, b) = await _fixture.SeedOwnersAsync();
        using var client = _fixture.ClientFor(a);
        Assert.Equal(SentenceStudio.Shared.Models.LearningMode.LearnerLed, (await _fixture.GetAsync(a)).LearningMode);

        using (var saved = await client.PutAsJsonAsync("/api/v1/profile/me/learning-mode", new { LearningMode = "PracticeLed" }))
        {
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
            Assert.Contains("\"learningMode\":\"PracticeLed\"", await saved.Content.ReadAsStringAsync());
        }
        var storedA = await _fixture.GetAsync(a);
        Assert.Equal(SentenceStudio.Shared.Models.LearningMode.PracticeLed, storedA.LearningMode);
        storedA.LearningMode = SentenceStudio.Shared.Models.LearningMode.LearnerLed;
        _fixture.AssertSeeded(storedA, a);
        _fixture.AssertSeeded(await _fixture.GetAsync(b), b);
        Assert.Equal(SentenceStudio.Shared.Models.LearningMode.LearnerLed, (await _fixture.GetAsync(b)).LearningMode);

        foreach (var bad in new[] { "1", "Familiar", "", "practiceled" })
        {
            using var refused = await client.PutAsJsonAsync("/api/v1/profile/me/learning-mode", new { LearningMode = bad });
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        }
        using (var anonymous = _fixture.CreateClient())
        using (var noOwner = await anonymous.PutAsJsonAsync("/api/v1/profile/me/learning-mode", new { LearningMode = "LearnerLed" }))
            Assert.Equal(HttpStatusCode.Unauthorized, noOwner.StatusCode);
        Assert.Equal(SentenceStudio.Shared.Models.LearningMode.PracticeLed, (await _fixture.GetAsync(a)).LearningMode);
    }

    // docs/settings-by-language.md: a study setting for all languages is written alone, for the
    // token's owner, and a profile save that leaves the study settings out keeps them.
    [ApplicationOperationPostgresFact]
    public async Task StudySettings_AreSavedOneAtATimeForTheTokenOwnerOnly_AndAProfileSaveWithoutThemKeepsThem()
    {
        var (a, b) = await _fixture.SeedOwnersAsync();
        var seeded = await _fixture.GetAsync(a);
        using var client = _fixture.ClientFor(a);

        using (var minutes = await client.PutAsJsonAsync("/api/v1/profile/me/study-settings", new { PreferredSessionMinutes = 45 }))
            Assert.Equal(HttpStatusCode.OK, minutes.StatusCode);
        var afterMinutes = await _fixture.GetAsync(a);
        Assert.Equal(45, afterMinutes.PreferredSessionMinutes);
        Assert.Equal(seeded.DisplayLanguage, afterMinutes.DisplayLanguage);
        Assert.Equal(seeded.TargetCEFRLevel, afterMinutes.TargetCEFRLevel);
        Assert.Equal(seeded.Name, afterMinutes.Name);

        using (var display = await client.PutAsJsonAsync("/api/v1/profile/me/study-settings", new { DisplayLanguage = "Target" }))
            Assert.Equal(HttpStatusCode.OK, display.StatusCode);
        using (var refused = await client.PutAsJsonAsync("/api/v1/profile/me/study-settings", new { PreferredSessionMinutes = 25 }))
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        using (var anonymous = _fixture.CreateClient())
        using (var noOwner = await anonymous.PutAsJsonAsync("/api/v1/profile/me/study-settings", new { PreferredSessionMinutes = 10 }))
            Assert.Equal(HttpStatusCode.Unauthorized, noOwner.StatusCode);

        // The body the native Profile form sends: no study setting in it.
        using (var renamed = await client.PutAsJsonAsync("/api/v1/profile/me",
                   new { DisplayName = "A renamed", NativeLanguage = seeded.NativeLanguage, TargetLanguage = seeded.TargetLanguage }))
            Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);

        var storedA = await _fixture.GetAsync(a);
        Assert.Equal("A renamed", storedA.Name);
        Assert.Equal(45, storedA.PreferredSessionMinutes);
        Assert.Equal("Target", storedA.DisplayLanguage);
        Assert.Equal(seeded.TargetCEFRLevel, storedA.TargetCEFRLevel);
        _fixture.AssertSeeded(await _fixture.GetAsync(b), b);
    }

    [ApplicationOperationPostgresFact]
    public async Task OwnerBToken_CannotChangeOwnerA()
    {
        var (a, b) = await _fixture.SeedOwnersAsync();
        using var clientB = _fixture.ClientFor(b);

        // /me always resolves to B: B's save changes B only.
        using (var me = await clientB.PutAsJsonAsync("/api/v1/profile/me",
                   ProfileMeEndpointTests.ValidBody("Owner B saved")))
            Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        // Naming A in the route is refused before any write.
        using (var direct = await clientB.PutAsJsonAsync($"/api/v1/profile/{a}", new
               {
                   DisplayName = "Hijack", Email = "x@example.test", NativeLanguage = "English",
                   TargetLanguage = "Korean", DisplayLanguage = "English", TargetCefrLevel = "A1",
                   PreferredSessionMinutes = 20, OpenAiApiKey = (string?)null,
                   ElevenLabsApiKey = (string?)null
               }))
            Assert.Equal(HttpStatusCode.Forbidden, direct.StatusCode);

        _fixture.AssertSeeded(await _fixture.GetAsync(a), a);
        Assert.Equal("Owner B saved", (await _fixture.GetAsync(b)).Name);
    }

    [ApplicationOperationPostgresFact]
    public async Task TokenWithoutOwner_Returns401_AndNoRowChanges()
    {
        var (a, b) = await _fixture.SeedOwnersAsync();
        using var client = _fixture.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestJwtGenerator.GenerateToken());

        using var response = await client.PutAsJsonAsync("/api/v1/profile/me",
            ProfileMeEndpointTests.ValidBody());

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        _fixture.AssertSeeded(await _fixture.GetAsync(a), a);
        _fixture.AssertSeeded(await _fixture.GetAsync(b), b);
    }

    [ApplicationOperationPostgresFact]
    public async Task InvalidBody_Returns400_AndNoRowChanges()
    {
        var (a, _) = await _fixture.SeedOwnersAsync();
        using var client = _fixture.ClientFor(a);

        using var response = await client.PutAsJsonAsync("/api/v1/profile/me", new
        {
            DisplayName = "Valid", NativeLanguage = "English", TargetLanguage = "Korean",
            DisplayLanguage = "English", PreferredSessionMinutes = 999, TargetCefrLevel = "A1"
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        _fixture.AssertSeeded(await _fixture.GetAsync(a), a);
    }

    [ApplicationOperationPostgresFact]
    public async Task UnchangedOutOfListValues_AreKeptForTheirOwnerOnly()
    {
        var (a, b) = await _fixture.SeedOwnersAsync();
        await _fixture.SetLegacyChoicesAsync(a, targetLanguage: "Italian", sessionMinutes: 25);
        object Body(string name) => new
        {
            DisplayName = name, NativeLanguage = "English", TargetLanguage = "Italian",
            DisplayLanguage = "English", PreferredSessionMinutes = 25, TargetCefrLevel = "A1"
        };

        // A keeps its stored out-of-list values while changing the name.
        using (var clientA = _fixture.ClientFor(a))
        using (var saved = await clientA.PutAsJsonAsync("/api/v1/profile/me", Body("A renamed")))
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var storedA = await _fixture.GetAsync(a);
        Assert.Equal("A renamed", storedA.Name);
        Assert.Equal("Italian", storedA.TargetLanguage);
        Assert.Equal(25, storedA.PreferredSessionMinutes);

        // The same values are a change for B, whose row holds listed values: refused.
        using (var clientB = _fixture.ClientFor(b))
        using (var refused = await clientB.PutAsJsonAsync("/api/v1/profile/me", Body("B renamed")))
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        _fixture.AssertSeeded(await _fixture.GetAsync(b), b);
        Assert.Equal("A renamed", (await _fixture.GetAsync(a)).Name);
    }
}

public sealed class ProfileMePostgresFixture : IAsyncLifetime
{
    private ApplicationOperationPostgresHarness? _database;
    private NativeOwnerSyncPostgresApiFactory? _api;

    public async Task InitializeAsync()
    {
        if (ApplicationOperationPostgresServer.SkipReason is not null)
            return;
        _database = await ApplicationOperationPostgresHarness.CreateAsync("profile_me", migrate: false);
        try
        {
            await using (var db = _database.NewContext())
            {
                await db.Database.EnsureCreatedAsync();
                await SentenceStudio.Tests.Shared.SyncServerTablesSchema.ApplyAsync(db);
            }
            // The API host provisions nothing at startup here, so match the shared
            // sync fixture and provision CoreSync before any request runs.
            var coreSync = new PostgreSQLSyncProvider(
                new PostgreSQLSyncConfigurationBuilder(_database.ConnectionString)
                    .ConfigureSyncTables().Build(), ProviderMode.Remote);
            await coreSync.ApplyProvisionAsync();
            _api = new NativeOwnerSyncPostgresApiFactory(_database.ConnectionString);
        }
        catch
        {
            await _database.DisposeAsync();
            _database = null;
            throw;
        }
    }

    public async Task DisposeAsync()
    {
        _api?.Dispose();
        if (_database is not null)
            await _database.DisposeAsync();
    }

    internal HttpClient CreateClient() =>
        (_api ?? throw new InvalidOperationException("No PostgreSQL test host.")).CreateClient();

    internal HttpClient ClientFor(string owner)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            TestJwtGenerator.GenerateToken(userProfileId: owner));
        return client;
    }

    internal async Task<(string A, string B)> SeedOwnersAsync()
    {
        var a = Guid.NewGuid().ToString();
        var b = Guid.NewGuid().ToString();
        await using var db = NewContext();
        db.UserProfiles.AddRange(Seed(a, "sk-a"), Seed(b, "sk-b"));
        await db.SaveChangesAsync();
        return (a, b);
    }

    /// <summary>Gives a seeded row values the shared pickers do not list (an older profile).</summary>
    internal async Task SetLegacyChoicesAsync(string id, string targetLanguage, int sessionMinutes)
    {
        await using var db = NewContext();
        var profile = await db.UserProfiles.SingleAsync(row => row.Id == id);
        profile.TargetLanguage = targetLanguage;
        profile.PreferredSessionMinutes = sessionMinutes;
        await db.SaveChangesAsync();
    }

    internal async Task<UserProfile> GetAsync(string id)
    {
        await using var db = NewContext();
        return await db.UserProfiles.AsNoTracking().SingleAsync(profile => profile.Id == id);
    }

    internal void AssertSeeded(UserProfile stored, string id)
    {
        Assert.Equal($"Seed {id}", stored.Name);
        Assert.Equal("English", stored.NativeLanguage);
        Assert.Equal("Korean", stored.TargetLanguage);
        Assert.Equal("English", stored.DisplayLanguage);
        Assert.Equal(20, stored.PreferredSessionMinutes);
        Assert.Equal("A1", stored.TargetCEFRLevel);
        Assert.Equal($"{id}@example.test", stored.Email);
    }

    private ApplicationDbContext NewContext() =>
        (_database ?? throw new InvalidOperationException("No PostgreSQL test database.")).NewContext();

    private static UserProfile Seed(string id, string key) => new()
    {
        Id = id, Name = $"Seed {id}", Email = $"{id}@example.test",
        NativeLanguage = "English", TargetLanguage = "Korean", DisplayLanguage = "English",
        PreferredSessionMinutes = 20, TargetCEFRLevel = "A1", OpenAI_APIKey = key,
        CreatedAt = DateTime.UtcNow
    };
}
