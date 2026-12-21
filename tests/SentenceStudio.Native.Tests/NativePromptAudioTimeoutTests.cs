using System.Diagnostics;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Security.Claims;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Abstractions;
using SentenceStudio.Contracts;
using SentenceStudio.Native.Adapters;
using SentenceStudio.Services;
using SentenceStudio.Services.Api;

namespace SentenceStudio.Native.Tests;

/// <summary>
/// A server that accepts connections but never answers (an Aspire proxy with the API stopped,
/// captive Wi-Fi) held every quiz question for 30 seconds of prompt audio.
/// </summary>
public sealed class NativePromptAudioTimeoutTests
{
    private const string Owner = "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa";

    [Fact]
    public async Task PromptAudio_AgainstUnansweringServer_FallsBackWithinItsBudget()
    {
        Assert.Equal(TimeSpan.FromSeconds(10), NativeQuizSpeechSource.DefaultTimeout);
        var scope = new DeviceUserScopeProvider();
        Assert.True(scope.TryBeginAuthentication(null, out var transition));
        Assert.True(scope.TryPublishAuthenticatedUser(
            Owner, transition, CancellationToken.None, out _));
        var preferences = new Preferences();
        preferences.Set(ActiveProfile.PreferenceKey, Owner);
        var speech = new NativeQuizSpeechSource(
            new FakeAuth(), preferences, scope, new HangingHandlers(),
            NullLogger<SpeechGatewayClient>.Instance,
            new Uri("https://api.example.invalid/"), TimeSpan.FromMilliseconds(300));

        var timer = Stopwatch.StartNew();
        // The quiz presenter treats a non-caller cancellation as "audio unavailable".
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            speech.SynthesizeAsync(Owner, "반찬", "voice", CancellationToken.None));
        Assert.True(timer.Elapsed < TimeSpan.FromSeconds(10), $"Audio waited {timer.Elapsed}.");
    }

    [Fact]
    public async Task PromptAudio_AfterARecentFailure_FallsBackAtOnce_WithoutCallingTheServer()
    {
        var reachability = new NativeServerReachability();
        var (speech, handlers) = SpeechFor(reachability, TimeSpan.FromSeconds(30));
        reachability.RecordFailure();

        var timer = Stopwatch.StartNew();
        // HttpRequestException is the quiz's existing "audio unavailable" path.
        await Assert.ThrowsAsync<HttpRequestException>(() =>
            speech.SynthesizeAsync(Owner, "반찬", "voice", CancellationToken.None));
        await Assert.ThrowsAsync<HttpRequestException>(() =>
            speech.GetVoicesAsync(Owner, "Korean", CancellationToken.None));
        Assert.True(timer.Elapsed < TimeSpan.FromSeconds(5), $"Audio waited {timer.Elapsed}.");
        Assert.Equal(0, handlers.Created);
    }

    [Fact]
    public async Task PromptAudio_Timeout_OpensTheWindow_ButOwnerChecksStillComeFirst()
    {
        var reachability = new NativeServerReachability();
        var (speech, _) = SpeechFor(reachability, TimeSpan.FromMilliseconds(300));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            speech.SynthesizeAsync(Owner, "반찬", "voice", CancellationToken.None));
        Assert.True(reachability.IsRecentlyUnreachable);

        // A foreign owner is refused as before, not reported as a connection failure.
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            speech.SynthesizeAsync("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb", "반찬", "voice",
                CancellationToken.None));
    }

    private static (NativeQuizSpeechSource Speech, HangingHandlers Handlers) SpeechFor(
        NativeServerReachability reachability, TimeSpan timeout)
    {
        var scope = new DeviceUserScopeProvider();
        Assert.True(scope.TryBeginAuthentication(null, out var transition));
        Assert.True(scope.TryPublishAuthenticatedUser(
            Owner, transition, CancellationToken.None, out _));
        var preferences = new Preferences();
        preferences.Set(ActiveProfile.PreferenceKey, Owner);
        var handlers = new HangingHandlers();
        return (new NativeQuizSpeechSource(
            new FakeAuth(), preferences, scope, handlers,
            NullLogger<SpeechGatewayClient>.Instance,
            new Uri("https://api.example.invalid/"), timeout, reachability), handlers);
    }

    /// <summary>Accepts the request and never answers until released or cancelled.</summary>
    private sealed class HangingServer : HttpMessageHandler
    {
        private readonly TaskCompletionSource _release =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Calls;
        public string? LastPath { get; private set; }

        public void Release() => _release.TrySetResult();

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Calls);
            LastPath = request.RequestUri?.AbsolutePath;
            await _release.Task.WaitAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        }
    }

    private sealed class HangingHandlers : IHttpMessageHandlerFactory
    {
        public int Created;
        public HttpMessageHandler CreateHandler(string name)
        {
            Interlocked.Increment(ref Created);
            return new HangingServer();
        }
    }

    private sealed class FakeAuth : IAuthService
    {
        public bool IsSignedIn => true;
        public string? UserName => null;
        public Task<string?> GetAccessTokenAsync(string[] scopes) =>
            Task.FromResult<string?>(TokenFor(Owner));
        public Task<bool> HasStoredSessionAsync() => Task.FromResult(true);
        public Task<AuthResult?> SignInAsync() => throw new NotSupportedException();
        public Task<AuthResult?> SignInAsync(string email, string password) =>
            throw new NotSupportedException();
        public Task<AuthResult?> RegisterAsync(string email, string password, string displayName) =>
            throw new NotSupportedException();
        public Task SignOutAsync() => throw new NotSupportedException();
        public Task<bool> DeleteAccountAsync() => throw new NotSupportedException();
        public Task<bool> ChangePasswordAsync(string currentPassword, string newPassword) =>
            throw new NotSupportedException();
    }

    private sealed class Preferences : IPreferencesService
    {
        private readonly Dictionary<string, object> _values = new(StringComparer.Ordinal);
        public T Get<T>(string key, T defaultValue) =>
            _values.TryGetValue(key, out var value) && value is T typed ? typed : defaultValue;
        public void Set<T>(string key, T value) => _values[key] = value!;
        public void Remove(string key) => _values.Remove(key);
        public void Clear() => _values.Clear();
    }

    private static string TokenFor(string owner) =>
        new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            claims: [new Claim(AuthClaimTypes.UserProfileId, owner)],
            expires: DateTime.UtcNow.AddHours(1)));
}
