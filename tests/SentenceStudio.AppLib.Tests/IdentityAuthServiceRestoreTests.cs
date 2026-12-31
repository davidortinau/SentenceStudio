using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Security.Claims;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using SentenceStudio.Abstractions;
using SentenceStudio.Contracts;
using SentenceStudio.Services;
using Xunit;

namespace SentenceStudio.AppLib.Tests;

/// <summary>
/// The silent restore when the keychain kept a session the device has no learner for: a
/// reinstall keeps the keychain but loses the preferences. The learner must come from the
/// server, as at sign-in, and the first sync must start.
/// </summary>
public class IdentityAuthServiceRestoreTests
{
    private const string Owner = "8a2c1f7e-1111-4f7e-9b1c-000000000001";
    private const string OtherOwner = "8a2c1f7e-2222-4f7e-9b1c-000000000002";

    [Fact]
    public async Task A_kept_session_without_an_active_learner_resolves_it_from_the_server_and_starts_the_first_sync()
    {
        var (sut, storage, preferences, handler, sync) = Build(storedOwner: Owner, activeOwner: null);

        var result = await sut.SignInAsync();

        result.Should().NotBeNull();
        result!.AccessToken.Should().Be(handler.IssuedToken);
        handler.RefreshCount.Should().Be(1, "the learner comes from the server's refresh answer");
        preferences.Get(ActiveProfile.PreferenceKey, string.Empty).Should().Be(Owner);
        (await storage.GetAsync("auth_refresh")).Should().Be("R2");
        sync.Verify(s => s.BeginInitialSync(), Times.Once);
        await sync.Object.WaitForTriggerAsync();
        sut.IsSignedIn.Should().BeTrue();
    }

    [Fact]
    public async Task A_pointer_at_another_learner_is_not_mended_by_the_restore()
    {
        // The heads refuse that mix (NativeAuthPresenter); the restore must not hide it.
        var (sut, _, preferences, handler, sync) = Build(storedOwner: Owner, activeOwner: OtherOwner);

        var result = await sut.SignInAsync();

        result.Should().NotBeNull();
        handler.RefreshCount.Should().Be(0);
        preferences.Get(ActiveProfile.PreferenceKey, string.Empty).Should().Be(OtherOwner);
        sync.Verify(s => s.BeginInitialSync(), Times.Never);
    }

    [Fact]
    public async Task A_kept_session_with_its_learner_restores_without_the_network()
    {
        var (sut, _, preferences, handler, sync) = Build(storedOwner: Owner, activeOwner: Owner);

        var result = await sut.SignInAsync();

        result.Should().NotBeNull();
        result!.AccessToken.Should().NotBe(handler.IssuedToken);
        handler.RefreshCount.Should().Be(0);
        preferences.Get(ActiveProfile.PreferenceKey, string.Empty).Should().Be(Owner);
        sync.Verify(s => s.BeginInitialSync(), Times.Never);
    }

    [Fact]
    public async Task Without_the_server_a_session_with_no_learner_is_not_restored_and_its_tokens_are_kept()
    {
        var (sut, storage, preferences, handler, sync) = Build(storedOwner: Owner, activeOwner: null, offline: true);

        var result = await sut.SignInAsync();

        result.Should().BeNull("a session for nobody would skip the sync and route to onboarding");
        sut.IsSignedIn.Should().BeFalse();
        handler.RefreshCount.Should().Be(1);
        preferences.Get(ActiveProfile.PreferenceKey, string.Empty).Should().BeEmpty();
        (await storage.GetAsync("auth_refresh")).Should().Be("R1");
        (await sut.HasStoredSessionAsync()).Should().BeTrue("the next attempt retries");
        sync.Verify(s => s.BeginInitialSync(), Times.Never);
    }

    [Fact]
    public async Task An_expired_session_whose_renewal_gets_no_answer_stays_signed_in_offline_for_its_learner()
    {
        var (sut, storage, _, handler, _) = Build(storedOwner: Owner, activeOwner: Owner, offline: true, expired: true);

        var result = await sut.SignInAsync();

        result.Should().NotBeNull("the learner's data is on the device; Sign In would need the same network");
        handler.RefreshCount.Should().Be(1);
        sut.IsSignedIn.Should().BeTrue();
        (await storage.GetAsync("auth_refresh")).Should().Be("R1");
        (await sut.GetAccessTokenAsync([])).Should().BeNull("no server call is sent an expired token");

        handler.Offline = false;
        var renewed = await sut.SignInAsync();

        renewed!.AccessToken.Should().Be(handler.IssuedToken);
        sut.IsSignedIn.Should().BeTrue();
    }

    [Fact]
    public async Task An_offline_session_ends_when_the_server_refuses_its_renewal()
    {
        var (sut, _, _, handler, _) = Build(storedOwner: Owner, activeOwner: Owner, offline: true, expired: true);
        (await sut.SignInAsync()).Should().NotBeNull();

        handler.Offline = false;
        handler.Refuse = true;
        var refused = await sut.SignInAsync();

        refused.Should().BeNull();
        sut.IsSignedIn.Should().BeFalse("a refused renewal goes to Sign In");
    }

    [Fact]
    public async Task An_expired_session_whose_renewal_the_server_refuses_is_not_kept()
    {
        var (sut, _, _, handler, _) = Build(storedOwner: Owner, activeOwner: Owner, expired: true);
        handler.Refuse = true;

        var result = await sut.SignInAsync();

        result.Should().BeNull();
        sut.IsSignedIn.Should().BeFalse();
    }

    [Fact]
    public async Task An_expired_session_for_another_learner_is_not_kept_offline()
    {
        var (sut, _, _, _, _) = Build(storedOwner: Owner, activeOwner: OtherOwner, offline: true, expired: true);

        var result = await sut.SignInAsync();

        result.Should().BeNull();
        sut.IsSignedIn.Should().BeFalse();
    }

    [Fact]
    public async Task Two_restores_at_once_refresh_once()
    {
        var (sut, _, preferences, handler, _) = Build(storedOwner: Owner, activeOwner: null);

        var results = await Task.WhenAll(sut.SignInAsync(), sut.SignInAsync());

        results.Should().OnlyContain(r => r != null && r.AccessToken == handler.IssuedToken);
        handler.RefreshCount.Should().Be(1, "the second restore must not send the rotated refresh token");
        preferences.Get(ActiveProfile.PreferenceKey, string.Empty).Should().Be(Owner);
    }

    private static (IdentityAuthService Sut, MemorySecureStorage Storage, MemoryPreferences Preferences,
        RefreshHandler Handler, Mock<RecordingSync> Sync) Build(string storedOwner, string? activeOwner, bool offline = false,
        bool expired = false)
    {
        var storedExpires = expired ? DateTime.UtcNow.AddMinutes(-10) : DateTime.UtcNow.AddHours(1);
        var storage = new MemorySecureStorage();
        storage.SetAsync("auth_jwt", Jwt(storedOwner, "stored", storedExpires)).Wait();
        storage.SetAsync("auth_refresh", "R1").Wait();
        storage.SetAsync("auth_expires", new DateTimeOffset(storedExpires).ToString("O")).Wait();

        var preferences = new MemoryPreferences();
        if (activeOwner is not null)
            preferences.Set(ActiveProfile.PreferenceKey, activeOwner);

        var handler = new RefreshHandler(Jwt(storedOwner, "issued"), storedOwner) { Offline = offline };
        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(f => f.CreateClient(It.IsAny<string>()))
            .Returns(() => new HttpClient(handler, disposeHandler: false) { BaseAddress = new Uri("https://localhost:5001") });

        var sync = new Mock<RecordingSync> { CallBase = true };
        var sut = new IdentityAuthService(factory.Object, storage, preferences,
            NullLogger<IdentityAuthService>.Instance, sync.Object);
        return (sut, storage, preferences, handler, sync);
    }

    private static string Jwt(string owner, string label, DateTime? expires = null) =>
        new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            issuer: "test",
            claims: [new Claim(AuthClaimTypes.UserProfileId, owner), new Claim("label", label)],
            notBefore: (expires ?? DateTime.UtcNow).AddHours(-2),
            expires: expires ?? DateTime.UtcNow.AddHours(1)));

    /// <summary>A sync service whose trigger the test can wait for.</summary>
    public class RecordingSync : ISyncService
    {
        private readonly TaskCompletionSource _triggered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public virtual Task InitializeDatabaseAsync() => Task.CompletedTask;
        public virtual Task TriggerSyncAsync()
        {
            _triggered.TrySetResult();
            return Task.CompletedTask;
        }
        public virtual bool IsInitialSyncInProgress => false;
        public event Action? InitialSyncCompleted { add { } remove { } }
        public virtual void BeginInitialSync() { }
        public Task WaitForTriggerAsync() => _triggered.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }

    private sealed class RefreshHandler(string issuedToken, string owner) : HttpMessageHandler
    {
        public bool Offline { get; set; }
        public bool Refuse { get; set; }
        private int _refreshCount;
        public string IssuedToken => issuedToken;
        public int RefreshCount => Volatile.Read(ref _refreshCount);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri?.AbsolutePath != "/api/auth/refresh")
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            Interlocked.Increment(ref _refreshCount);
            await Task.Delay(50, cancellationToken);
            if (Offline)
                throw new HttpRequestException("No network.");
            if (Refuse)
                return new HttpResponseMessage(HttpStatusCode.Unauthorized);
            var json = JsonSerializer.Serialize(new
            {
                token = issuedToken,
                refreshToken = "R2",
                expiresAt = DateTime.UtcNow.AddHours(1),
                userName = "e2e@test.local",
                userProfileId = owner,
            });
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json"),
            };
        }
    }

    private sealed class MemorySecureStorage : ISecureStorageService
    {
        private readonly Dictionary<string, string> _store = new();
        public Task<string?> GetAsync(string key)
        {
            lock (_store)
                return Task.FromResult(_store.TryGetValue(key, out var value) ? value : null);
        }
        public Task SetAsync(string key, string value)
        {
            lock (_store)
                _store[key] = value;
            return Task.CompletedTask;
        }
        public bool Remove(string key)
        {
            lock (_store)
                return _store.Remove(key);
        }
        public void RemoveAll()
        {
            lock (_store)
                _store.Clear();
        }
    }

    private sealed class MemoryPreferences : IPreferencesService
    {
        private readonly Dictionary<string, object?> _values = new();
        public T Get<T>(string key, T defaultValue)
        {
            lock (_values)
                return _values.TryGetValue(key, out var value) && value is T typed ? typed : defaultValue;
        }
        public void Set<T>(string key, T value)
        {
            lock (_values)
                _values[key] = value;
        }
        public void Remove(string key)
        {
            lock (_values)
                _values.Remove(key);
        }
        public void Clear()
        {
            lock (_values)
                _values.Clear();
        }
    }
}
