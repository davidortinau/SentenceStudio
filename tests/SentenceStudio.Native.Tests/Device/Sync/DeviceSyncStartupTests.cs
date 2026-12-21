using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Abstractions;
using SentenceStudio.Contracts;
using SentenceStudio.Contracts.Sync;
using SentenceStudio.Native.Adapters;
using SentenceStudio.Native.Device.Stores;
using SentenceStudio.Native.Device.Sync;
using SentenceStudio.Services;

namespace SentenceStudio.Native.Tests.Device.Sync;

/// <summary>
/// The startup order of the native iOS and Android heads on the device data layer. Unlike the
/// shared Razor UI host (<c>ActiveProfileDeviceSync</c>, which needed a first-sync wait), these
/// heads route only after the readiness sync they await (<c>NativeAuthPresenter.ResolveReadinessAsync</c>):
/// a sync the app starts before the signed-in owner is known sends nothing, and the readiness sync
/// fills that owner's own database before the route reads it. An empty database would route to
/// onboarding, which is why the route waits.
/// </summary>
public sealed class DeviceSyncStartupTests
{
    private const string Owner = DeviceTestDatabase.OwnerA;

    [Fact]
    public async Task A_sync_started_before_the_owner_is_known_sends_nothing()
    {
        using var db = new DeviceTestDatabase();
        var (scope, preferences, auth, server) = (new DeviceUserScopeProvider(), Preferences(Owner),
            new OwnerAuth(Owner), new ProfileServer(Owner));
        var service = Service(db, scope, preferences, auth, server);
        var trigger = new OwnerBoundNativeSyncTrigger(service, auth, preferences, scope,
            NullLogger<OwnerBoundNativeSyncTrigger>.Instance);

        // The sync monitor and the notices start before the session is restored.
        await trigger.TriggerSyncAsync();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.TriggerSyncAsync());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.SynchronizeForReadinessAsync(default));

        Assert.Equal(0, server.Requests);
        Assert.Empty(await db.QueryAsync(Owner, "SELECT \"Position\" FROM \"_sync_state\"", r => r.GetInt64(0)));
    }

    [Fact]
    public async Task The_readiness_sync_fills_the_owners_database_before_the_route_reads_it()
    {
        using var db = new DeviceTestDatabase();
        var (scope, preferences, auth, server) = (new DeviceUserScopeProvider(), Preferences(Owner),
            new OwnerAuth(Owner), new ProfileServer(Owner));
        var service = Service(db, scope, preferences, auth, server);
        var router = new DevicePostLoginRouter(
            new DeviceUserProfileStore(db.Databases, scope, NullLogger<DeviceUserProfileStore>.Instance),
            NullLogger<DevicePostLoginRouter>.Instance);

        Assert.True(scope.TryBeginAuthentication(null, out var transition));
        using (var lease = scope.TryBeginReadiness(Owner, transition))
        {
            Assert.NotNull(lease);
            // Read before the sync, a fresh database sends the learner to onboarding.
            Assert.Equal("/onboarding", (await router.DecideRouteAsync(Owner)).Path);

            await service.SynchronizeForReadinessAsync(default);

            Assert.Equal(1, server.Requests);
            Assert.Equal("/", (await router.DecideRouteAsync(Owner)).Path);
        }
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => router.DecideRouteAsync(null));
    }

    [Fact]
    public async Task A_readiness_sync_whose_token_names_another_learner_sends_nothing()
    {
        using var db = new DeviceTestDatabase();
        var (scope, preferences, server) = (new DeviceUserScopeProvider(), Preferences(Owner), new ProfileServer(Owner));
        var service = Service(db, scope, preferences, new OwnerAuth(DeviceTestDatabase.OwnerB), server);

        Assert.True(scope.TryBeginAuthentication(null, out var transition));
        using var lease = scope.TryBeginReadiness(Owner, transition);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.SynchronizeForReadinessAsync(default));
        Assert.Equal(0, server.Requests);
    }

    private static DeviceSyncService Service(DeviceTestDatabase db, DeviceUserScopeProvider scope,
        IPreferencesService preferences, IAuthService auth, HttpMessageHandler server) =>
        new(db.Databases, new Clients(server), auth, preferences, scope, new NativeSyncDownloads(),
            NullLoggerFactory.Instance);

    private static NativeSliceFixture.ScratchPreferences Preferences(string owner)
    {
        var preferences = new NativeSliceFixture.ScratchPreferences();
        preferences.Set(ActiveProfile.PreferenceKey, owner);
        return preferences;
    }

    private sealed class Clients(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) =>
            new(handler, disposeHandler: false) { BaseAddress = new Uri("http://sync.invalid/") };
    }

    /// <summary>Answers a pull with the learner's profile as the first full copy's only page.</summary>
    private sealed class ProfileServer(string owner) : HttpMessageHandler
    {
        public int Requests;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Requests);
            Assert.EndsWith("/pull", request.RequestUri!.AbsolutePath);
            var profile = JsonSerializer.SerializeToElement(new Dictionary<string, object?>
            {
                ["Id"] = owner, ["Name"] = "Learner", ["NativeLanguage"] = "English", ["TargetLanguage"] = "Korean",
                ["PreferredSessionMinutes"] = 20, ["CreatedAt"] = "2026-12-01T00:00:00", ["LearningMode"] = "LearnerLed",
                ["VocabQuizShowTextWithPhoto"] = false,
            });
            var json = JsonSerializer.Serialize(
                new SyncPullResponse([new SyncPulledRow("UserProfile", owner, profile)], 7, null, false),
                new JsonSerializerOptions(JsonSerializerDefaults.Web));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            });
        }
    }

    /// <summary>A restored session whose token names <paramref name="owner"/>.</summary>
    private sealed class OwnerAuth(string owner) : IAuthService
    {
        public bool IsSignedIn => true;
        public string? UserName => null;

        public Task<string?> GetAccessTokenAsync(string[] scopes) => Task.FromResult<string?>(
            new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
                claims: [new Claim(AuthClaimTypes.UserProfileId, owner)], expires: DateTime.UtcNow.AddHours(1))));

        public Task<AuthResult?> SignInAsync() => Task.FromResult<AuthResult?>(null);
        public Task<AuthResult?> SignInAsync(string email, string password) => Task.FromResult<AuthResult?>(null);
        public Task<AuthResult?> RegisterAsync(string email, string password, string displayName) =>
            Task.FromResult<AuthResult?>(null);
        public Task SignOutAsync() => Task.CompletedTask;
        public Task<bool> DeleteAccountAsync() => Task.FromResult(false);
        public Task<bool> ChangePasswordAsync(string currentPassword, string newPassword) => Task.FromResult(false);
        public Task<bool> HasStoredSessionAsync() => Task.FromResult(true);
    }
}
