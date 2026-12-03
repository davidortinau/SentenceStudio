using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using SentenceStudio.Abstractions;
using SentenceStudio.Services;

namespace SentenceStudio.ReflectionFreeJson.Tests;

/// <summary>
/// Sign-in and refresh through the real <see cref="IdentityAuthService"/> with reflection JSON
/// off. Reflection serialization of the request or the reply throws here, as it did on NativeAOT.
/// The API binds these exact camelCase names.
/// </summary>
public sealed class IdentityAuthServiceReflectionFreeTests
{
    [Fact]
    public void ReflectionJson_IsDisabledInThisProcess()
    {
        // Proves the guard is active: without it, every other test here would pass under JIT.
        JsonSerializer.IsReflectionEnabledByDefault.Should().BeFalse();
        FluentActions.Invoking(() => JsonSerializer.Serialize(new { Probe = 1 }))
            .Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public async Task SignInAsync_Success_ReturnsTheSessionAndPostsCamelCaseCredentials()
    {
        var email = $"{Fakes.Value("user")}@example.invalid";
        var password = Fakes.Value("pw");
        var reply = NewAuthReply();
        var handler = new CapturingHandler(_ => CapturingHandler.JsonReply(reply.Json));
        var storage = new MemorySecureStorage();
        var preferences = new MemoryPreferences();
        var service = CreateService(handler, storage, preferences);

        var result = await service.SignInAsync(email, password);

        result.Should().NotBeNull();
        result!.AccessToken.Should().Be(reply.Token);
        result.UserName.Should().Be(reply.UserName);
        result.ExpiresOn.Should().Be(reply.Expires);
        service.IsSignedIn.Should().BeTrue();
        (await storage.GetAsync(AuthTokenStore.RefreshKey)).Should().Be(reply.RefreshToken);
        preferences.Get("active_profile_id", string.Empty).Should().Be(reply.Owner);

        var body = handler.Bodies["/api/auth/login"];
        body.GetProperty("email").GetString().Should().Be(email);
        body.GetProperty("password").GetString().Should().Be(password);
        body.EnumerateObject().Should().HaveCount(2);
    }

    [Fact]
    public async Task GetAccessTokenAsync_RefreshSuccess_ReturnsTheNewTokenAndPostsCamelCaseRefreshToken()
    {
        var storedRefresh = Fakes.Value("refresh");
        var storage = new MemorySecureStorage();
        await storage.SetAsync(AuthTokenStore.RefreshKey, storedRefresh);
        await storage.SetAsync(AuthTokenStore.JwtKey, Fakes.Value("stale"));
        await storage.SetAsync(AuthTokenStore.ExpiresKey,
            DateTimeOffset.UtcNow.AddMinutes(-10).ToString("O"));
        var reply = NewAuthReply();
        var handler = new CapturingHandler(_ => CapturingHandler.JsonReply(reply.Json));
        var service = CreateService(handler, storage, new MemoryPreferences());

        var token = await service.GetAccessTokenAsync([]);

        token.Should().Be(reply.Token);
        service.IsSignedIn.Should().BeTrue();
        (await storage.GetAsync(AuthTokenStore.RefreshKey)).Should().Be(reply.RefreshToken);

        var body = handler.Bodies["/api/auth/refresh"];
        body.GetProperty("refreshToken").GetString().Should().Be(storedRefresh);
        body.EnumerateObject().Should().HaveCount(1);
    }

    private sealed record AuthReply(
        string Json, string Token, string RefreshToken, string UserName, string Owner,
        DateTimeOffset Expires);

    private static AuthReply NewAuthReply()
    {
        var owner = Guid.NewGuid().ToString();
        // Whole seconds: the wire carries an ISO date, and the client keeps it as UTC.
        var expires = DateTimeOffset.FromUnixTimeSeconds(
            DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds());
        var token = Fakes.Jwt(owner, expires);
        var refresh = Fakes.Value("refresh");
        var userName = Fakes.Value("name");
        var json = Fakes.Json(w =>
        {
            w.WriteString("token", token);
            w.WriteString("refreshToken", refresh);
            w.WriteString("expiresAt", expires.UtcDateTime);
            w.WriteString("userName", userName);
            w.WriteString("userProfileId", owner);
        });
        return new AuthReply(json, token, refresh, userName, owner, expires);
    }

    private static IdentityAuthService CreateService(
        HttpMessageHandler handler, ISecureStorageService storage, IPreferencesService preferences)
    {
        var clients = new Mock<IHttpClientFactory>();
        clients.Setup(f => f.CreateClient(It.IsAny<string>()))
            .Returns(() => new HttpClient(handler, disposeHandler: false)
            {
                BaseAddress = new Uri("https://localhost:5001")
            });
        return new IdentityAuthService(clients.Object, storage, preferences,
            NullLogger<IdentityAuthService>.Instance);
    }
}
