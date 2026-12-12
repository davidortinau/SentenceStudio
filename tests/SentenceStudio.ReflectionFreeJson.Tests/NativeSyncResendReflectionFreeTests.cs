using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using SentenceStudio.Data;
using SentenceStudio.Native.Adapters;
using SentenceStudio.Services;

namespace SentenceStudio.ReflectionFreeJson.Tests;

/// <summary>
/// The real <see cref="NativeSyncResendRequester.RequestAsync"/> with reflection JSON off. Under
/// NativeAOT the reflection body was "{}" and the API returned 400.
/// </summary>
public sealed class NativeSyncResendReflectionFreeTests
{
    private static readonly Uri ApiRoot = new("https://localhost:5001/");

    [Fact]
    public async Task RequestAsync_PostsTheRequestedTablesWithTheOwnerBearer()
    {
        var owner = Guid.NewGuid().ToString();
        var token = Fakes.Jwt(owner, DateTimeOffset.UtcNow.AddHours(1));
        string? bearer = null;
        var inner = new CapturingHandler(_ => new HttpResponseMessage(HttpStatusCode.NoContent));
        var requester = CreateRequester(owner, token, new InspectingHandler(inner, r =>
            bearer = r.Headers.Authorization?.ToString()));

        var accepted = await requester.RequestAsync(
            owner, ["StreamHistory", "NumberAttempt"], CancellationToken.None);

        accepted.Should().BeTrue();
        bearer.Should().Be($"Bearer {token}");
        var body = inner.Bodies[SyncResendQueue.Route];
        body.EnumerateObject().Select(p => p.Name).Should().Equal("tables");
        body.GetProperty("tables").EnumerateArray().Select(t => t.GetString())
            .Should().Equal("StreamHistory", "NumberAttempt");
    }

    private static NativeSyncResendRequester CreateRequester(
        string owner, string token, HttpMessageHandler inner)
    {
        var auth = new Mock<IAuthService>();
        auth.SetupGet(a => a.IsSignedIn).Returns(true);
        auth.Setup(a => a.GetAccessTokenAsync(It.IsAny<string[]>())).ReturnsAsync(token);
        var preferences = new MemoryPreferences();
        preferences.Set(UserProfileRepository.ActiveProfileIdKey, owner);
        var scope = new DeviceUserScopeProvider();
        scope.SetActiveUser(owner);
        var handlers = new Mock<IHttpMessageHandlerFactory>();
        handlers.Setup(h => h.CreateHandler(It.IsAny<string>())).Returns(inner);
        return new NativeSyncResendRequester(auth.Object, preferences, scope, handlers.Object,
            NullLogger<NativeSyncResendRequester>.Instance, ApiRoot);
    }

    private sealed class InspectingHandler(HttpMessageHandler inner, Action<HttpRequestMessage> inspect)
        : DelegatingHandler(inner)
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            inspect(request);
            return base.SendAsync(request, cancellationToken);
        }
    }
}
