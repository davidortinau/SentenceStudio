using System.Net;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using SentenceStudio.Abstractions;
using SentenceStudio.Contracts.Auth;
using SentenceStudio.Services;
using Xunit;

namespace SentenceStudio.AppLib.Tests;

/// <summary>
/// The API resolves change-password and account deletion from the bearer token's user id.
/// AuthClient has no auth handler, so without an explicit header these calls reached the API
/// anonymously (NotFound on a dev stack with the fallback, 401 otherwise).
/// </summary>
public class IdentityAuthServiceAccountRequestTests
{
    private const string AccessToken = "ACCOUNT-JWT";

    [Fact]
    public async Task ChangePasswordAsync_SendsBearerToken()
    {
        var handler = new RecordingHandler(HttpStatusCode.OK);
        var auth = await CreateAsync(handler, withRefreshToken: true);

        (await auth.ChangePasswordAsync("Current-Pass1!", "Next-Pass2!")).Should().BeTrue();

        var request = handler.Requests.Single(r => r.Path == "/api/auth/change-password");
        request.Method.Should().Be(HttpMethod.Post);
        request.Authorization.Should().Be($"Bearer {AccessToken}");
        request.Body.Should().Contain("Current-Pass1!").And.Contain("Next-Pass2!");
    }

    [Fact]
    public async Task DeleteAccountAsync_SendsBearerToken()
    {
        var handler = new RecordingHandler(HttpStatusCode.InternalServerError);
        var auth = await CreateAsync(handler, withRefreshToken: true);

        (await auth.DeleteAccountAsync()).Should().BeFalse();

        var request = handler.Requests.Single(r => r.Path == "/api/auth/account");
        request.Method.Should().Be(HttpMethod.Delete);
        request.Authorization.Should().Be($"Bearer {AccessToken}");
    }

    [Fact]
    public async Task DeleteAccountAsync_ServerAccepts_SignsOutAndRemovesStoredTokens()
    {
        var handler = new RecordingHandler(HttpStatusCode.NoContent);
        var storage = new InMemorySecureStorage();
        var auth = await CreateAsync(handler, withRefreshToken: true, storage);
        (await auth.GetAccessTokenAsync([])).Should().Be(AccessToken);
        auth.IsSignedIn.Should().BeTrue();
        (await storage.GetAsync(AuthTokenStore.JwtKey)).Should().NotBeNull();

        var result = await auth.DeleteAccountWithOutcomeAsync();

        result.Should().Be(new AuthAccountDeletionResult(true));
        auth.IsSignedIn.Should().BeFalse();
        (await storage.GetAsync(AuthTokenStore.JwtKey)).Should().BeNull();
        (await storage.GetAsync(AuthTokenStore.RefreshKey)).Should().BeNull();
    }

    [Fact]
    public async Task DeleteAccountAsync_ServerRefusesWithProblem_ReturnsItsDetailAndStaysSignedIn()
    {
        const string detail = AccountDeletionProblem.PartlyRemoved;
        var handler = new RecordingHandler(HttpStatusCode.InternalServerError,
            JsonSerializer.Serialize(new { type = "https://tools.ietf.org/html/rfc9110#section-15.6.1",
                title = "An error occurred while processing your request.", status = 500, detail }));
        var auth = await CreateAsync(handler, withRefreshToken: true);

        var result = await auth.DeleteAccountWithOutcomeAsync();

        result.Should().Be(new AuthAccountDeletionResult(false, detail));
        auth.IsSignedIn.Should().BeTrue();
    }

    [Fact]
    public async Task DeleteAccountAsync_ServerRefusesWithoutProblem_HasNoDetail()
    {
        var auth = await CreateAsync(
            new RecordingHandler(HttpStatusCode.InternalServerError, "<html>oops</html>"), withRefreshToken: true);

        (await auth.DeleteAccountWithOutcomeAsync()).Should().Be(new AuthAccountDeletionResult(false));
    }

    [Fact]
    public async Task DeleteAccountAsync_NoAnswer_IsUnconfirmed_SentOnce_AndStaysSignedIn()
    {
        var handler = new RecordingHandler(HttpStatusCode.OK,
            accountFailure: new TaskCanceledException("The request timed out."));
        var auth = await CreateAsync(handler, withRefreshToken: true);

        var result = await auth.DeleteAccountWithOutcomeAsync();

        result.Should().Be(new AuthAccountDeletionResult(false, Unconfirmed: true),
            "the account may be gone already, so this is not a refusal that removed nothing");
        handler.Requests.Should().ContainSingle(r => r.Path == "/api/auth/account");
        auth.IsSignedIn.Should().BeTrue();
    }

    [Fact]
    public async Task DeleteAccountAsync_ASecondTryThatFindsNoAccount_IsADeletion_AndSignsOut()
    {
        var handler = new RecordingHandler(HttpStatusCode.NotFound,
            JsonSerializer.Serialize(new { error = AccountDeletionProblem.AccountNotFound }));
        var auth = await CreateAsync(handler, withRefreshToken: true);

        (await auth.DeleteAccountWithOutcomeAsync()).Should().Be(new AuthAccountDeletionResult(true));
        auth.IsSignedIn.Should().BeFalse();
    }

    [Fact]
    public async Task DeleteAccountAsync_ANotFoundFromSomethingElse_IsNotADeletion()
    {
        var auth = await CreateAsync(
            new RecordingHandler(HttpStatusCode.NotFound, "<html>no such page</html>"), withRefreshToken: true);

        (await auth.DeleteAccountWithOutcomeAsync()).Deleted.Should().BeFalse();
        auth.IsSignedIn.Should().BeTrue();
    }

    [Fact]
    public async Task AccountCalls_WithoutToken_FailWithoutSendingAnonymousRequests()
    {
        var handler = new RecordingHandler(HttpStatusCode.OK);
        var auth = await CreateAsync(handler, withRefreshToken: false);

        (await auth.ChangePasswordAsync("Current-Pass1!", "Next-Pass2!")).Should().BeFalse();
        (await auth.DeleteAccountAsync()).Should().BeFalse();

        handler.Requests.Should().BeEmpty();
    }

    private static async Task<IdentityAuthService> CreateAsync(
        RecordingHandler handler, bool withRefreshToken, InMemorySecureStorage? storage = null)
    {
        storage ??= new InMemorySecureStorage();
        if (withRefreshToken)
            await storage.SetAsync("auth_refresh", "R1");

        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(f => f.CreateClient(It.IsAny<string>()))
            .Returns(() => new HttpClient(handler, disposeHandler: false) { BaseAddress = new Uri("https://localhost:5001") });

        return new IdentityAuthService(
            factory.Object, storage, new Mock<IPreferencesService>().Object,
            NullLogger<IdentityAuthService>.Instance);
    }

    private sealed record RecordedRequest(HttpMethod Method, string Path, string? Authorization, string Body);

    private sealed class RecordingHandler(
        HttpStatusCode accountStatus, string? accountBody = null, Exception? accountFailure = null) : HttpMessageHandler
    {
        public List<RecordedRequest> Requests { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/api/auth/refresh")
            {
                var json = JsonSerializer.Serialize(new
                {
                    token = AccessToken,
                    refreshToken = "R2",
                    expiresAt = DateTime.UtcNow.AddHours(1),
                    userName = "account@test.local",
                    userProfileId = "profile-1",
                });
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json"),
                };
            }

            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add(new RecordedRequest(request.Method, path, request.Headers.Authorization?.ToString(), body));
            if (accountFailure is not null)
                throw accountFailure;
            var response = new HttpResponseMessage(accountStatus);
            if (accountBody is not null)
                response.Content = new StringContent(accountBody, System.Text.Encoding.UTF8, "application/problem+json");
            return response;
        }
    }

    private sealed class InMemorySecureStorage : ISecureStorageService
    {
        private readonly Dictionary<string, string> _store = new();
        public Task<string?> GetAsync(string key) => Task.FromResult(_store.TryGetValue(key, out var v) ? v : null);
        public Task SetAsync(string key, string value) { _store[key] = value; return Task.CompletedTask; }
        public bool Remove(string key) => _store.Remove(key);
        public void RemoveAll() => _store.Clear();
    }
}
