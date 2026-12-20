#nullable enable
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Services.Api;
using SentenceStudio.Services.Observability;
using SentenceStudio.Shared.Models;


namespace SentenceStudio;

public static class ServiceCollectionExtentions
{
    public static IServiceCollection AddAuthServices(this IServiceCollection services, IConfiguration configuration, Uri? apiBaseUri = null)
    {
        services.AddSingleton<IAuthService, IdentityAuthService>();
        services.AddAuthorizationCore();
        services.AddScoped<AuthenticationStateProvider, MauiAuthenticationStateProvider>();

        services.TryAddApiActivityHandler();

        // Register a named HttpClient for auth endpoints (login, register, refresh).
        // Uses the same API base URL as other clients but without the auth handler
        // to avoid a circular dependency (auth client cannot require auth).
        // The URI (https+http://api) is resolved by Aspire service discovery.
        if (apiBaseUri is not null)
        {
            // No resilience handlers (#89): the MAUI defaults retry a 429 and wait out its
            // Retry-After, so a rate-limited or locked-out sign-in would end in this client's
            // 15 second timeout and a generic error instead of the "too many attempts" message.
            // The native heads register this client without the pipeline as well.
#pragma warning disable EXTEXP0001
            services.AddHttpClient("AuthClient", client =>
            {
                client.BaseAddress = apiBaseUri;
                client.Timeout = TimeSpan.FromSeconds(15);
            })
            .AddHttpMessageHandler<ApiActivityHandler>()
            .RemoveAllResilienceHandlers();
#pragma warning restore EXTEXP0001
        }

        services.AddTransient<AuthenticatedHttpMessageHandler>();
        return services;
    }

    public static void AddApiClients(this IServiceCollection services, Uri baseUri)
    {
        services.TryAddApiActivityHandler();

        // DelegatingHandlers consumed by HttpClientFactory must be transient.
        services.TryAddTransient<PlanTimeZoneHeaderHandler>();

        services.AddHttpClient<IAiApiClient, AiApiClient>(client => client.BaseAddress = baseUri)
            .AddHttpMessageHandler<ApiActivityHandler>()
            .AddHttpMessageHandler<AuthenticatedHttpMessageHandler>();
        // Speech synthesis is a paid ElevenLabs generation on every attempt the API does not serve
        // from its cache. The standard pipeline (ServiceDefaults) retries 5xx and 408, which would pay
        // for one clip several times, so neither synthesis client has resilience handlers. Each
        // request is one attempt; the page reports a failure and the learner can play again.
        // A word or sentence gets two minutes (the per-attempt bound MAUI had before), so a stalled
        // call frees the play button well before the five minutes Reading's long transcripts need.
#pragma warning disable EXTEXP0001
        services.AddHttpClient<ISpeechApiClient, SpeechApiClient>(client =>
        {
            client.BaseAddress = baseUri;
            client.Timeout = TimeSpan.FromMinutes(2);
        })
            .AddHttpMessageHandler<ApiActivityHandler>()
            .AddHttpMessageHandler<AuthenticatedHttpMessageHandler>()
            .RemoveAllResilienceHandlers();
        // The voice list is an idempotent GET: it keeps the standard resilience pipeline.
        services.AddHttpClient<ISpeechVoicesApiClient, SpeechVoicesApiClient>(client => client.BaseAddress = baseUri)
            .AddHttpMessageHandler<ApiActivityHandler>()
            .AddHttpMessageHandler<AuthenticatedHttpMessageHandler>();
        // Reading's timestamped audio: a long transcript can take minutes on the server.
        services.AddHttpClient<ITimestampedSpeechApiClient, TimestampedSpeechApiClient>(client =>
        {
            client.BaseAddress = baseUri;
            client.Timeout = TimeSpan.FromMinutes(5);
        })
            .AddHttpMessageHandler<ApiActivityHandler>()
            .AddHttpMessageHandler<AuthenticatedHttpMessageHandler>()
            .RemoveAllResilienceHandlers();
#pragma warning restore EXTEXP0001
        services.AddHttpClient<IPlansApiClient, PlansApiClient>(client => client.BaseAddress = baseUri)
            .AddHttpMessageHandler<ApiActivityHandler>()
            .AddHttpMessageHandler<AuthenticatedHttpMessageHandler>()
            // Plan generation is keyed to the learner's local date, so it needs the same
            // X-Timezone contract the coach does.
            .AddHttpMessageHandler<PlanTimeZoneHeaderHandler>();
        // Feedback submission is the one call in this client that can produce an irreversible,
        // public side effect: a GitHub issue in the project's repository. RemoveAllResilienceHandlers
        // strips the standard pipeline that AddServiceDefaults installs on every named client
        // through ConfigureHttpClientDefaults, whose retry strategy re-sends on 5xx, 408, 429, and
        // HttpRequestException up to three times.
        //
        // The server's ledger makes a duplicate POST safe — a repeated preview token replays its
        // receipt rather than filing twice — so this is not the last line of defence. It is here
        // because of 429: a transport that silently re-sends a rate-limited submission ignores the
        // Retry-After the server just computed, turns one press of Submit into four requests, and
        // makes the honest wait shown to the learner a fiction.
#pragma warning disable EXTEXP0001
        services.AddHttpClient<IFeedbackApiClient, FeedbackApiClient>(client => client.BaseAddress = baseUri)
            .AddHttpMessageHandler<ApiActivityHandler>()
            .AddHttpMessageHandler<AuthenticatedHttpMessageHandler>()
            .RemoveAllResilienceHandlers();
#pragma warning restore EXTEXP0001
        // Coach turns are bounded server-side by a 45s request timeout; allow a little headroom
        // so a slow-but-valid turn surfaces the server's typed stop reason instead of a client abort.
        services.AddHttpClient<ICoachApiClient, CoachApiClient>(client =>
        {
            client.BaseAddress = baseUri;
            client.Timeout = TimeSpan.FromSeconds(60);
        })
            .AddHttpMessageHandler<ApiActivityHandler>()
            .AddHttpMessageHandler<AuthenticatedHttpMessageHandler>()
            // Availability and every session read are keyed to the learner's local plan date.
            // Without this header the API resolves its plan-date context to UTC and reports the
            // coach unavailable after the learner's local evening.
            .AddHttpMessageHandler<PlanTimeZoneHeaderHandler>();
        // Scene photos for a client that keeps none (the web): reads keep the standard pipeline;
        // a removal is idempotent on the API, so a retried DELETE is harmless.
        services.AddHttpClient<IScenePhotoApi, ScenePhotoApiClient>(client => client.BaseAddress = baseUri)
            .AddHttpMessageHandler<ApiActivityHandler>()
            .AddHttpMessageHandler<AuthenticatedHttpMessageHandler>();
        services.AddSingleton<IAiGatewayClient, AiGatewayClient>();
        services.AddSingleton<ISpeechGatewayClient, SpeechGatewayClient>();
    }

    /// <summary>
    /// Registers <see cref="ApiActivityHandler"/> as transient (the required lifetime
    /// for <see cref="DelegatingHandler"/>s consumed by <c>HttpClientFactory</c>).
    /// Safe to call multiple times — uses TryAdd semantics so the several
    /// entry points (<c>AddApiClients</c>, <c>AddAuthServices</c>, and the <c>VersionCheckService</c> registration) don't step on each other.
    /// </summary>
    internal static IServiceCollection TryAddApiActivityHandler(this IServiceCollection services)
    {
        services.TryAddTransient<ApiActivityHandler>();
        return services;
    }

}
