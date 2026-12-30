using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using SentenceStudio.Abstractions;
using SentenceStudio.Contracts.Ai;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Services.Api;

namespace SentenceStudio.Native.Adapters;

public sealed class OwnerBoundNativeAiGateway(
    IAuthService auth,
    IPreferencesService preferences,
    DeviceUserScopeProvider scope,
    IHttpMessageHandlerFactory handlers,
    ILogger<AiGatewayClient> aiLogger,
    Uri apiRoot) : IOwnerBoundNativeAiGateway, IOwnerBoundNativeReasoningAiGateway,
    IOwnerBoundNativeRealtimeSecrets
{
    internal const string ClientName = "NativeOwnerAiClient";

    public Task<T?> SendPromptAsync<T>(
        string owner, string prompt, CancellationToken cancellationToken) =>
        SendAsync(owner, gateway => gateway.SendPromptAsync<T>(
            prompt, AiTier.Fast, cancellationToken: cancellationToken), cancellationToken);

    /// <summary>Sends on a chosen source AI tier (for example Reasoning for graders).</summary>
    public Task<T?> SendPromptAsync<T>(
        string owner, string prompt, AiTier tier, CancellationToken cancellationToken) =>
        SendAsync(owner, gateway => gateway.SendPromptAsync<T>(
            prompt, tier, cancellationToken: cancellationToken), cancellationToken);

    public Task<T?> SendPromptAsync<T>(
        string owner, string prompt, AiTier tier, string reasoningEffort, CancellationToken cancellationToken) =>
        SendAsync(owner, gateway => gateway.SendPromptAsync<T>(
            prompt, tier, reasoningEffort, cancellationToken), cancellationToken);

    /// <summary>Reasoning tier with the server's default effort (source AiService.SendPrompt(prompt, AiTier.Reasoning)).</summary>
    public Task<T?> SendReasoningPromptAsync<T>(
        string owner, string prompt, CancellationToken cancellationToken) =>
        SendAsync(owner, gateway => gateway.SendPromptAsync<T>(
            prompt, AiTier.Reasoning, cancellationToken: cancellationToken), cancellationToken);

    /// <summary>
    /// The instructions travel as the system role, not inside the user message,
    /// so provider prompt shields do not read role-play instructions as a
    /// jailbreak attempt (observed: Azure content_filter 400 on the combined
    /// Conversation opening prompt).
    /// </summary>
    public Task<T?> SendWithInstructionsAsync<T>(
        string owner, string instructions, string message, CancellationToken cancellationToken) =>
        SendAsync(owner, gateway => gateway.SendMessagesAsync<T>(
            [("user", message)], instructions, cancellationToken), cancellationToken);

    /// <summary>
    /// Voice mode: a short-lived realtime client secret minted by the API for this owner. Sent once,
    /// never retried: each secret is single-use and the API limits how many a learner may start.
    /// </summary>
    public Task<RealtimeClientSecretResponse> CreateRealtimeClientSecretAsync(
        string owner, CancellationToken cancellationToken) =>
        SendCoreAsync(owner, async client =>
        {
            using var response = await client.PostAsync("/api/v1/realtime/client-secret", content: null,
                cancellationToken);
            response.EnsureSuccessStatusCode();
            var secret = await response.Content.ReadFromJsonAsync(
                NativeJson.Info<RealtimeClientSecretResponse>(NativeJson.Web), cancellationToken);
            if (secret is null || string.IsNullOrWhiteSpace(secret.ClientSecret)
                || !Uri.TryCreate(secret.Endpoint, UriKind.Absolute, out var endpoint)
                || endpoint.Scheme != Uri.UriSchemeHttps)
                throw new InvalidOperationException("The API returned no usable realtime client secret.");
            return secret;
        }, cancellationToken);

    private Task<T?> SendAsync<T>(
        string owner, Func<AiGatewayClient, Task<T?>> send, CancellationToken cancellationToken) =>
        SendCoreAsync(owner, client => send(new AiGatewayClient(new AiApiClient(client), aiLogger)),
            cancellationToken);

    private async Task<T> SendCoreAsync<T>(
        string owner, Func<HttpClient, Task<T>> send, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var stamp = scope.CaptureStamp();
        bool HasOwner() =>
            !string.IsNullOrWhiteSpace(owner)
            && string.Equals(stamp.PublishedOwner, owner, StringComparison.Ordinal)
            && scope.IsCurrent(stamp)
            && scope.TryGetUserProfileId(out var active)
            && string.Equals(active, owner, StringComparison.Ordinal)
            && string.Equals(
                preferences.Get(ActiveProfile.PreferenceKey, string.Empty),
                owner, StringComparison.Ordinal)
            && auth.IsSignedIn;

        if (!HasOwner())
            throw new UnauthorizedAccessException(
                "Native AI requests require a current authenticated owner.");

        var guard = new OwnerBoundNativeAiBearerHandler(
            auth, apiRoot, owner, HasOwner)
        {
            InnerHandler = handlers.CreateHandler(ClientName)
        };
        // HttpMessageHandlerFactory owns the pooled inner pipeline.
        using var client = new HttpClient(guard, disposeHandler: false)
        {
            BaseAddress = apiRoot
        };
        var response = await send(client);
        cancellationToken.ThrowIfCancellationRequested();
        if (!HasOwner())
            throw new UnauthorizedAccessException(
                "Native AI owner changed before the result could be applied.");
        return response;
    }
}

internal sealed class OwnerBoundNativeAiBearerHandler(
    IAuthService auth, Uri apiRoot, string owner, Func<bool> hasOwner)
    : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var destination = request.RequestUri;
        if (destination is not { IsAbsoluteUri: true }
            || destination.Scheme != apiRoot.Scheme
            || !string.Equals(destination.Host, apiRoot.Host,
                StringComparison.OrdinalIgnoreCase)
            || destination.Port != apiRoot.Port
            || !hasOwner())
            throw new UnauthorizedAccessException(
                "Native AI request destination or owner is unavailable.");

        var token = await auth.GetAccessTokenAsync([]);
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(token) || !auth.IsSignedIn
            || !hasOwner()
            || !string.Equals(NativeAuthPresenter.ParseOwnerClaim(token),
                owner, StringComparison.Ordinal))
            throw new UnauthorizedAccessException(
                "Native AI token does not match the current owner.");

        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var response = await base.SendAsync(request, cancellationToken);
        if (!hasOwner())
        {
            response.Dispose();
            throw new UnauthorizedAccessException(
                "Native AI owner changed during the request.");
        }
        return response;
    }
}

public static class OwnerBoundNativeAiGatewayRegistration
{
    public static IServiceCollection AddOwnerBoundNativeAiGateway(
        this IServiceCollection services, Uri apiRoot)
    {
        ArgumentNullException.ThrowIfNull(services);
        if (apiRoot is not { IsAbsoluteUri: true }
            || apiRoot.Scheme != Uri.UriSchemeHttp
                && apiRoot.Scheme != Uri.UriSchemeHttps)
            throw new ArgumentException("A valid native API origin is required.", nameof(apiRoot));

        services.AddHttpClient(OwnerBoundNativeAiGateway.ClientName)
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
            {
                AllowAutoRedirect = false
            });
        services.TryAddSingleton<IOwnerBoundNativeAiGateway>(provider =>
            new OwnerBoundNativeAiGateway(
                provider.GetRequiredService<IAuthService>(),
                provider.GetRequiredService<IPreferencesService>(),
                provider.GetRequiredService<DeviceUserScopeProvider>(),
                provider.GetRequiredService<IHttpMessageHandlerFactory>(),
                provider.GetRequiredService<ILogger<AiGatewayClient>>(),
                apiRoot));
        services.TryAddSingleton<IOwnerBoundNativeRealtimeSecrets>(provider =>
            new OwnerBoundNativeAiGateway(
                provider.GetRequiredService<IAuthService>(),
                provider.GetRequiredService<IPreferencesService>(),
                provider.GetRequiredService<DeviceUserScopeProvider>(),
                provider.GetRequiredService<IHttpMessageHandlerFactory>(),
                provider.GetRequiredService<ILogger<AiGatewayClient>>(),
                apiRoot));
        // Conversation voice mode opens its realtime session with a secret minted for the owner.
        services.TryAddSingleton<INativeConversationVoice>(provider =>
            new NativeConversationVoiceService(
                provider.GetRequiredService<IOwnerBoundNativeRealtimeSecrets>(),
                provider,
                provider.GetRequiredService<ILoggerFactory>()));
        services.TryAddSingleton<IOwnerBoundNativeReasoningAiGateway>(provider =>
            new OwnerBoundNativeAiGateway(
                provider.GetRequiredService<IAuthService>(),
                provider.GetRequiredService<IPreferencesService>(),
                provider.GetRequiredService<DeviceUserScopeProvider>(),
                provider.GetRequiredService<IHttpMessageHandlerFactory>(),
                provider.GetRequiredService<ILogger<AiGatewayClient>>(),
                apiRoot));
        return services;
    }
}
