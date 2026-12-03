using System.Net;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using SentenceStudio.Abstractions;
using SentenceStudio.Services;
using Xunit;

namespace SentenceStudio.AppLib.Tests;

/// <summary>
/// The auth request bodies come from a source-generated JSON context (NativeAOT cannot use
/// reflection-based JSON). The API binds these exact camelCase names.
/// </summary>
public class IdentityAuthServiceWireJsonTests
{
    [Fact]
    public async Task SignInAsync_PostsCamelCaseEmailAndPassword()
    {
        var handler = new CapturingHandler();
        var service = CreateService(handler, new IdentityAuthServiceConcurrencyTests.InMemorySecureStorageService());

        var result = await service.SignInAsync("learner@test.local", "pa55word");

        result.Should().BeNull("the handler rejects the credentials");
        var body = handler.Bodies["/api/auth/login"];
        body.GetProperty("email").GetString().Should().Be("learner@test.local");
        body.GetProperty("password").GetString().Should().Be("pa55word");
        body.EnumerateObject().Should().HaveCount(2);
    }

    [Fact]
    public async Task GetAccessTokenAsync_PostsCamelCaseRefreshToken()
    {
        var handler = new CapturingHandler();
        var storage = new IdentityAuthServiceConcurrencyTests.InMemorySecureStorageService();
        await storage.SetAsync("auth_refresh", "refresh-1");
        await storage.SetAsync("auth_jwt", "expired");
        await storage.SetAsync("auth_expires", DateTime.UtcNow.AddMinutes(-10).ToString("O"));
        var service = CreateService(handler, storage);

        await service.GetAccessTokenAsync(Array.Empty<string>());

        var body = handler.Bodies["/api/auth/refresh"];
        body.GetProperty("refreshToken").GetString().Should().Be("refresh-1");
        body.EnumerateObject().Should().HaveCount(1);
    }

    private static IdentityAuthService CreateService(
        CapturingHandler handler, ISecureStorageService storage)
    {
        var clients = new Mock<IHttpClientFactory>();
        clients.Setup(f => f.CreateClient(It.IsAny<string>()))
            .Returns(() => new HttpClient(handler, disposeHandler: false)
            {
                BaseAddress = new Uri("https://localhost:5001")
            });
        return new IdentityAuthService(clients.Object, storage,
            new Mock<IPreferencesService>().Object, NullLogger<IdentityAuthService>.Instance);
    }

    private sealed class CapturingHandler : HttpMessageHandler
    {
        public Dictionary<string, JsonElement> Bodies { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Content is not null)
            {
                using var document = JsonDocument.Parse(
                    await request.Content.ReadAsStringAsync(cancellationToken));
                Bodies[request.RequestUri!.AbsolutePath] = document.RootElement.Clone();
            }
            return new HttpResponseMessage(HttpStatusCode.Unauthorized);
        }
    }
}
