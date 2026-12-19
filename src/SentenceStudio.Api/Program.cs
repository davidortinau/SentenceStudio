using System.Security.Claims;
using System.Reflection;
using System.Text;
using System.Text.Json;
using CoreSync;
using CoreSync.Http.Server;
using CoreSync.PostgreSQL;
using SentenceStudio.Api.Sync;
using ElevenLabs;
using Microsoft.EntityFrameworkCore;
using ElevenLabs.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.AI;
using Microsoft.IdentityModel.Tokens;
using Azure.AI.OpenAI;
using Azure.Identity;
using OpenAI;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;
using SentenceStudio.Application;
using SentenceStudio.Application.AppOperations;
using SentenceStudio;
using SentenceStudio.Abstractions;
using SentenceStudio.Api;
using SentenceStudio.Api.Admin;
using SentenceStudio.Api.Auth;
using SentenceStudio.Api.Coach.Application;
using SentenceStudio.Api.Coach.Endpoints;
using SentenceStudio.Api.Coach.Persistence;
using SentenceStudio.Api.Coach.Persistence.Cleanup;
using SentenceStudio.Api.Coach.Opportunities;
using SentenceStudio.Api.Coach.Opportunities.Endpoints;
using SentenceStudio.Api.Coach.Persistence.Deletion;
using SentenceStudio.Api.Coach.Reports;
using SentenceStudio.Api.Coach.Reports.Endpoints;
using SentenceStudio.Api.Coach.Runtime;
using SentenceStudio.Api.Coach.Telemetry;
using SentenceStudio.Data.AppOperations;
using SentenceStudio.Api.Coach.Tools;
using SentenceStudio.Api.Diagnostics;
using SentenceStudio.Api.Feedback;
using SentenceStudio.Api.Platform;
using SentenceStudio.Api.Plans;
using SentenceStudio.Api.Security.DataProtection;
using SentenceStudio.Api.Speech;
using SentenceStudio.Api.Startup;
using SentenceStudio.Contracts;
using SentenceStudio.Contracts.Ai;
using SentenceStudio.Contracts.Auth;
using SentenceStudio.Contracts.Plans;
using SentenceStudio.Contracts.Speech;
using SentenceStudio.Contracts.Vocabulary;
using SentenceStudio.Data;
using SentenceStudio.Domain.Abstractions;
using SentenceStudio.Infrastructure;
using SentenceStudio.Services;
using SentenceStudio.Services.LanguageSegmentation;
using SentenceStudio.Shared.Models;

var builder = WebApplication.CreateBuilder(args);
// AzureMonitor:Authentication=ManagedIdentity sends telemetry with this identity (#168).
builder.AddServiceDefaults("SentenceStudio.Api", azureMonitorCredential: () => new Azure.Identity.DefaultAzureCredential());

// ASP.NET Core request instrumentation — added here (not in ServiceDefaults) because the
// `OpenTelemetry.Instrumentation.AspNetCore` package references `Microsoft.AspNetCore.App`,
// which has no runtime pack for MAUI RIDs (maccatalyst/ios/android). ServiceDefaults stays
// MAUI-safe; each web host opts in locally.
builder.Services.AddOpenTelemetry()
    .WithMetrics(m => m.AddAspNetCoreInstrumentation())
    .WithTracing(t => t.AddAspNetCoreInstrumentation());

// PostgreSQL requires UTC DateTimes — enable legacy mode for SQLite-era DateTime.Now values
AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);

// Add services to the container.
// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi();

// ASP.NET Core Identity for local account management
builder.Services.AddIdentityCore<ApplicationUser>(options =>
    {
        options.SignIn.RequireConfirmedEmail = true;
        // Single source of truth shared with every client's password checklist.
        options.Password.RequireDigit = SentenceStudio.Contracts.Auth.PasswordPolicy.RequireDigit;
        options.Password.RequireUppercase = SentenceStudio.Contracts.Auth.PasswordPolicy.RequireUppercase;
        options.Password.RequireLowercase = SentenceStudio.Contracts.Auth.PasswordPolicy.RequireLowercase;
        options.Password.RequireNonAlphanumeric = SentenceStudio.Contracts.Auth.PasswordPolicy.RequireSymbol;
        options.Password.RequiredLength = SentenceStudio.Contracts.Auth.PasswordPolicy.MinimumLength;
        options.Password.RequiredUniqueChars = SentenceStudio.Contracts.Auth.PasswordPolicy.RequiredUniqueChars;
    })
    .AddEntityFrameworkStores<ApplicationDbContext>()
    .AddDefaultTokenProviders();

// Per-client limits on the anonymous auth endpoints (#89); see AuthRateLimiting.
builder.Services.AddAuthRateLimiting(builder.Configuration);

const string JwtOrDevAuthScheme = "JwtOrDev";

// JWT Bearer authentication for Identity-issued tokens
var jwtSigningKey = builder.Configuration["Jwt:SigningKey"];
var enableDevAuthFallback = builder.Environment.IsDevelopment()
    && builder.Configuration.GetValue("Auth:EnableDevAuthFallback", false);
if (!string.IsNullOrWhiteSpace(jwtSigningKey))
{
    var defaultScheme = enableDevAuthFallback
        ? JwtOrDevAuthScheme
        : JwtBearerDefaults.AuthenticationScheme;

    var authBuilder = builder.Services.AddAuthentication(options =>
    {
        options.DefaultScheme = defaultScheme;
        options.DefaultAuthenticateScheme = defaultScheme;
        options.DefaultChallengeScheme = defaultScheme;
    });

    if (enableDevAuthFallback)
    {
        authBuilder.AddPolicyScheme(JwtOrDevAuthScheme, "JWT or development auth", options =>
        {
            options.ForwardDefaultSelector = context =>
            {
                var authorizationHeader = context.Request.Headers.Authorization.ToString();
                return authorizationHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
                    ? JwtBearerDefaults.AuthenticationScheme
                    : DevAuthHandler.SchemeName;
            };
        });

        authBuilder.AddScheme<AuthenticationSchemeOptions, DevAuthHandler>(
            DevAuthHandler.SchemeName,
            _ => { });
    }

    authBuilder.AddJwtBearer(JwtBearerDefaults.AuthenticationScheme, options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = builder.Configuration["Jwt:Issuer"] ?? "SentenceStudio",
            ValidateAudience = true,
            ValidAudience = builder.Configuration["Jwt:Audience"] ?? "SentenceStudio.Api",
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(
                Encoding.UTF8.GetBytes(jwtSigningKey)),
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromMinutes(1)
        };
    });
}
else if (builder.Environment.IsDevelopment())
{
    // Fallback to dev auth handler when no JWT key is configured
    builder.Services.AddAuthentication(DevAuthHandler.SchemeName)
        .AddScheme<AuthenticationSchemeOptions, DevAuthHandler>(DevAuthHandler.SchemeName, _ => { });
}
else
{
    throw new InvalidOperationException(
        "Jwt:SigningKey must be configured in non-development environments.");
}

builder.Services.AddAuthorization();

// The admin portal's gate (Admin role and Admin:Emails, both checked per request), its
// password-again proof and its server-only audit log; see docs/admin-portal-plan.md.
builder.Services.AddAdminPortal(builder.Configuration);

builder.Services.AddScoped<JwtTokenService>();

// Email sender — ConsoleEmailSender logs to Aspire structured logs in development;
// swap for SmtpEmailSender in production.
builder.Services.AddSingleton<IAppEmailSender, ConsoleEmailSender>();

var skipDatabaseInitialization = builder.Configuration.GetValue("Database:SkipMigrateOnStartup", false);
var seedDevelopmentAccounts = builder.Environment.IsDevelopment()
    && builder.Configuration.GetValue("Auth:SeedDevTestAccounts", true);
if (skipDatabaseInitialization && seedDevelopmentAccounts)
{
    throw new InvalidOperationException(
        "Database:SkipMigrateOnStartup=true cannot be combined with Auth:SeedDevTestAccounts=true " +
        "in Development. Disable development account seeding when skipping startup migrations; " +
        "seeding requires the PostgreSQL startup advisory-lock session.");
}

if (seedDevelopmentAccounts)
{
    // Normal pre-listen seeding runs explicitly on the locked backend below.
    builder.Services.AddSingleton<DevTestAccountSeeder>();
}

builder.Services.AddScoped<ITenantContext, TenantContext>();

// Platform abstractions for API server. In Linux containers LocalApplicationData
// resolves under /app, which is read-only for the ACA runtime user.
var appDataDirectory = Path.Combine(GetWritableAppDataRoot(), "sentencestudio", "api");
builder.Services.AddSingleton<IConnectivityService, ApiConnectivityService>();
builder.Services.AddSingleton<IFileSystemService>(_ => new ApiFileSystemService(appDataDirectory));

// Language segmenters
builder.Services.AddSingleton<KoreanLanguageSegmenter>();
builder.Services.AddSingleton<GenericLatinSegmenter>();
builder.Services.AddSingleton<FrenchLanguageSegmenter>();
builder.Services.AddSingleton<GermanLanguageSegmenter>();
builder.Services.AddSingleton<SpanishLanguageSegmenter>();
builder.Services.AddSingleton<IEnumerable<ILanguageSegmenter>>(provider =>
    new List<ILanguageSegmenter>
    {
        provider.GetRequiredService<KoreanLanguageSegmenter>(),
        provider.GetRequiredService<GenericLatinSegmenter>(),
        provider.GetRequiredService<FrenchLanguageSegmenter>(),
        provider.GetRequiredService<GermanLanguageSegmenter>(),
        provider.GetRequiredService<SpanishLanguageSegmenter>()
    });

// YouTube channel monitoring services
builder.Services.AddSingleton<ChannelMonitorService>();
builder.Services.AddSingleton<VideoImportPipelineService>();
builder.Services.AddSingleton<IYouTubeImportService, YouTubeImportService>();
builder.Services.AddSingleton<AudioAnalyzer>();
builder.Services.AddSingleton<TranscriptFormattingService>();
builder.Services.AddSingleton<AiService>();

// Server chat uses Azure AI Foundry keyless auth through DefaultAzureCredential below.
// Settings:OpenAIKey is retained only for the OpenAI audio fallback client, so production
// deploys must not require an opaquely named OpenAI key secret for Foundry chat.
var openAiApiKey = builder.Configuration["Settings:OpenAIKey"];
if (string.IsNullOrWhiteSpace(openAiApiKey))
{
    openAiApiKey = Environment.GetEnvironmentVariable("AI__OpenAI__ApiKey");
}
if (string.IsNullOrWhiteSpace(openAiApiKey))
{
    openAiApiKey = "not-configured";
}
builder.Configuration["Settings:OpenAIKey"] = openAiApiKey;

// Release notes service
builder.Services.AddSingleton<ReleaseNotesService>();

// CORS — basic policies for known callers.
// Production fine-tuning is tracked in issue #62.
var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>();
builder.Services.AddCors(options =>
{
    if (allowedOrigins?.Length > 0)
    {
        options.AddPolicy("AllowWebApp", policy =>
        {
            policy.WithOrigins(allowedOrigins)
                .AllowAnyHeader()
                .AllowAnyMethod();
        });
    }

    if (builder.Environment.IsDevelopment())
    {
        options.AddPolicy("AllowDevClients", policy =>
        {
            policy.SetIsOriginAllowed(origin =>
                    Uri.TryCreate(origin, UriKind.Absolute, out var uri)
                    && uri.Host is "localhost" or "127.0.0.1")
                .AllowAnyHeader()
                .AllowAnyMethod()
                .AllowCredentials();
        });
    }
});

builder.Services.AddHsts(options =>
{
    options.MaxAge = TimeSpan.FromDays(365);
    options.IncludeSubDomains = true;
    options.Preload = true;
});

// Database - Aspire-managed PostgreSQL
builder.AddNpgsqlDbContext<ApplicationDbContext>("sentencestudio", configureDbContextOptions: options =>
{
    options.ConfigureWarnings(w =>
        // code-rules: allow pending-model-changes (the legacy timestamp switch makes every DateTime column differ from the snapshot; ApplicationModelDriftTests checks every other change; issue 712)
        w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning));
});

// Learning Coach server-only state. Shares the Aspire-managed PostgreSQL database with
// ApplicationDbContext but keeps its own migrations history table, so the two migration
// sets never see each other's rows and either can be applied independently. Coach state
// never syncs to a device, which is why it is a separate context rather than new tables
// on ApplicationDbContext (CoreSync provisions everything it owns).
builder.Services.AddDbContext<SentenceStudio.Api.Coach.Persistence.CoachDbContext>(options =>
{
    var coachConnectionString =
        builder.Configuration.GetConnectionString("coach")
        ?? builder.Configuration.GetConnectionString("sentencestudio");

    options.UseNpgsql(coachConnectionString, npgsql =>
        npgsql.MigrationsHistoryTable(StartupDbContextFactory.CoachMigrationsHistoryTable));

    // No PendingModelChangesWarning suppression here, deliberately. The coach schema is
    // single-provider and its migrations are hand-checked, so a model that has drifted from the
    // migrations is a defect rather than a known state to live with — and suppressing the warning
    // is how it would reach production silently. CoachModelMigrationParityTests asserts the same
    // thing at build time so the drift is caught before a host ever starts.
});

// Coach feature services. Registration order matters only for readability — every
// extension uses TryAdd, so a test host can substitute any piece before these run.
// None of these resolve an IChatClient at registration time: a host with no AI
// configuration still boots, and /availability still answers.
//
// Data Protection comes first because every other coach persistence piece protects content
// with it. This throws in Production when durable coach content is enabled without a durable,
// Key Vault-wrapped key ring — a host that cannot protect content must not accept traffic.
builder.Services.AddCoachDataProtection(builder.Configuration, builder.Environment);

builder.Services.AddCoachRuntime(builder.Configuration, builder.Environment);
builder.Services.AddCoachPersistence(builder.Configuration);

// The Sam opportunity ledger. Registered before deletion so its contributor is already in the
// collection when the coordinator enumerates them, which is the whole point of discovery-based
// erasure: a table added in one lane cannot be forgotten in the deletion lane.
builder.Services.AddCoachOpportunities(builder.Configuration, builder.Environment);

// Learner-initiated response reports. Registered next to the ledger and before deletion for the
// same discovery reason, and on its own configuration section: a learner pressing Report is not
// automatic capture, and turning heuristics off must never throw away a report the learner was
// told had been received.
builder.Services.AddCoachResponseReports(builder.Configuration);

// Owner-scoped erasure. Registered after persistence so the coordinator sees every contributor
// each lane has registered; account deletion calls it before it removes the profile.
//
// The legacy conversation service is registered first because AddCoachDataDeletion decides
// whether to add its contributor by looking for that descriptor. Without it, an account deletion
// would erase every coach row and silently leave the learner's older conversation history behind.
builder.Services.AddLegacyConversationOwnerData();
builder.Services.AddCoachDataDeletion();

// Retention. The pass itself already existed but nothing ever called it, so expired checkpoints
// accumulated forever; this schedules it behind a lease so replicas do not race.
builder.Services.AddCoachCleanupScheduling(builder.Configuration, builder.Environment);

builder.Services.AddCoachReadOnlyTools();
builder.Services.AddCoachBaseline();
builder.Services.AddScoped<IApplicationOperationContentProtector,
    DataProtectionApplicationOperationContentProtector>();
builder.Services.AddScoped<IApplicationOperationStore, EfApplicationOperationStore>();
builder.Services.AddScoped<ApplicationOperationCoordinator>();
builder.Services.AddScoped<CoachVocabularySetApplicationService>();

// Keep the ordinary scoped registration for runtime callers. Startup constructs
// its own seeder with the locked DbContext instead of resolving this one.
builder.Services.AddScoped<SentenceStudio.Services.Numbers.NumberContentSeeder>();

// Multi-worktree footgun: if the API binds to a fresh Postgres volume (different worktree
// or freshly-provisioned Aspire environment), AspNetUsers will be empty and login will return
// 401 with no obvious cause. Surface this loudly via a Degraded health check on the dashboard.
// The startup banner (logged after Build()) is the louder companion. Read-only by design.
builder.Services.AddHealthChecks()
    .AddCheck<EmptyUsersHealthCheck>(
        name: "aspnet-users-populated",
        failureStatus: Microsoft.Extensions.Diagnostics.HealthChecks.HealthStatus.Degraded,
        tags: new[] { "db", "users", "diagnostics" });

// CoreSync server — allows mobile clients to sync through the API endpoint
// (mobile devices can't reach the separate 'web' service directly)
builder.Services.AddCoreSyncHttpServer();
builder.Services.AddSingleton<NativeSyncDownloadSessions>();
builder.Services.AddSingleton<NativeSyncUploadSessions>();
builder.Services.AddSingleton<PostgreSQLSyncProvider>(sp =>
{
    var connectionString = sp.GetRequiredService<IConfiguration>().GetConnectionString("sentencestudio")!;
    var configurationBuilder = new PostgreSQLSyncConfigurationBuilder(connectionString)
        .ConfigureSyncTables();
    return new PostgreSQLSyncProvider(configurationBuilder.Build(), ProviderMode.Remote);
});
builder.Services.AddSingleton<NativeSyncStoreBindings>();
builder.Services.AddSingleton(sp => SyncAccessOptions.From(sp.GetRequiredService<IConfiguration>()));
builder.Services.AddSingleton<ISyncProvider, NativeOwnerSyncProvider>();

// User profile repository (lives in SentenceStudio.Shared; not pulled in via the
// AppLib core-services extension because the API project does not reference AppLib).
builder.Services.AddSingleton<UserProfileRepository>();

// Plan-generation scope + date context — both per-request (scoped). Fail-closed
// on missing user; X-Timezone header (IANA, Windows ids also accepted) drives
// per-request "today" so the daily plan rolls over at the device's local
// midnight, not server UTC.
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<SentenceStudio.Services.Plans.IUserScopeProvider,
    SentenceStudio.Api.Plans.HttpUserScopeProvider>();
builder.Services.AddScoped<SentenceStudio.Services.Plans.IPlanDateContext,
    SentenceStudio.Api.Plans.HttpPlanDateContext>();

// Daily-plan service surface (see plan.md §7). Persistence + progress are
// wired against ApplicationDbContext. Phase B (this commit) wires the full
// DeterministicPlanBuilder on the API head: every repo call now threads
// the request-scoped UserProfileId so no data leaks across users. The MAUI
// Blazor head registers the same DeterministicPlanGenerator via AppLib's
// CoreServiceExtensions and falls back to IPreferences when no id is passed.
builder.Services.AddSingleton<SentenceStudio.Services.Plans.IPlanCopyProvider,
    SentenceStudio.Services.Plans.EnglishPlanCopyProvider>();

// Repos required by DeterministicPlanBuilder. Registered as Singleton to
// match AppLib (they manage their own EF scopes internally via
// IServiceProvider.CreateScope()). NOTE: when IPreferencesService is not
// registered (this host), each repo's `ActiveUserId` returns empty — so
// EVERY caller from here must pass an explicit userProfileId or the query
// will return rows across all users. DeterministicPlanBuilder does so.
builder.Services.AddSingleton<LearningResourceRepository>();
builder.Services.AddSingleton<SkillProfileRepository>();

// The smart lists (Daily Review, New Words and the rest). Plan generation here calls
// UserProfileRepository.EnsureSmartResourcesAsync, which does nothing without this service, so
// for a learner who only uses a native app nothing on the server ever refilled the lists the
// app syncs down (issue 490). With it, generating the day's plan brings them up to date.
// Every call it makes passes the learner's ID (see the note above).
builder.Services.AddSingleton<SentenceStudio.Services.SmartResourceService>();

// DeterministicPlanBuilder is Scoped on the API because it resolves the
// per-request IPlanDateContext from the injected IServiceProvider; AppLib
// registers it Singleton because its IPlanDateContext is transient-from-
// singleton. The interface adapter below stays Scoped to match.
builder.Services.AddScoped<SentenceStudio.Services.PlanGeneration.DeterministicPlanBuilder>();
builder.Services.AddScoped<SentenceStudio.Services.Plans.IDeterministicPlanGenerator,
    SentenceStudio.Services.Plans.DeterministicPlanGenerator>();
builder.Services.AddScoped<SentenceStudio.Services.Plans.IPlanService,
    SentenceStudio.Services.Plans.PlanService>();

// Vocabulary progress services
builder.Services.AddSingleton<VocabularyProgressRepository>();
// The store interfaces the plan builder takes, answered by the repositories above.
SentenceStudio.Data.Stores.EfStoreRegistration.AddEfStores(builder.Services, ServiceLifetime.Singleton);
builder.Services.AddSingleton<VocabularyLearningContextRepository>();
builder.Services.AddSingleton<VocabularyProgressService>();
builder.Services.AddSingleton<VocabularyClassificationBackfillService>();
// The repairs devices on sync v2 no longer run themselves (docs/sync-contract.md, "Server repairs").
builder.Services.AddSingleton<SentenceStudio.Api.Sync.V2.DeviceSyncRepairs>();
builder.Services.AddSingleton<IVocabularyProgressService>(provider =>
    provider.GetRequiredService<VocabularyProgressService>());
builder.Services.AddSingleton<ActivitySessionService>();
builder.Services.AddSingleton<IActivitySessionService>(provider =>
    provider.GetRequiredService<ActivitySessionService>());

// Typed read contracts over the tables these repositories own. Coach tools — and anything else
// that needs facts rather than entities — resolve these instead of an ApplicationDbContext, so
// the tenant predicate, the ordering, and the projection have exactly one definition each.
// Registered after the repositories above because four of the five alias straight onto them.
builder.Services.AddApplicationQueries();

// Server → Foundry uses keyless Entra auth (DefaultAzureCredential): `az login` locally,
// managed identity in Azure. No OpenAI API key required for chat.
var aiEndpoint = builder.Configuration["AI:OpenAI:Endpoint"];
if (AiClientRegistration.UseStandIn(builder.Configuration, builder.Environment.EnvironmentName))
{
    // A session stack with no Azure sign-in (scripts/session-stack.sh); Development only.
    builder.Services.AddStandInChatClients();
}
else if (!string.IsNullOrWhiteSpace(aiEndpoint))
{
    // Resilient HttpClient for OpenAI — server defaults (AddServiceDefaults) provide
    // Polly retry/circuit-breaker via ConfigureHttpClientDefaults.
    builder.Services.AddResilientOpenAIHttpClient();

    // Default (fast) + keyed fast/reasoning chat clients. AzureOpenAIClient derives from
    // OpenAIClient, so the tiered registration is shared with the MAUI (key-based) path.
    var azureEndpoint = AiClientRegistration.AzureResourceEndpoint(builder.Configuration);
    builder.Services.AddTieredChatClients(builder.Configuration, sp =>
    {
        var httpClient = sp.GetRequiredService<IHttpClientFactory>().CreateClient("openai");
        var options = new AzureOpenAIClientOptions
        {
            Transport = new System.ClientModel.Primitives.HttpClientPipelineTransport(httpClient)
        };
        return new AzureOpenAIClient(new Uri(azureEndpoint), new DefaultAzureCredential(), options);
    });
}

// Mints ephemeral realtime client secrets with this host's Entra identity; see RealtimeEndpoints.
builder.Services.AddRealtimeClientSecrets();

// GitHub API client for feedback issue creation.
//
// RemoveAllResilienceHandlers is load-bearing, not tidying. AddServiceDefaults installs the
// standard resilience pipeline through ConfigureHttpClientDefaults, which applies to *every*
// named client — including this one — and its retry strategy re-sends on 5xx, 408, 429, and
// HttpRequestException up to three times. Creating a GitHub issue is not idempotent and cannot
// be undone with the credentials this app holds, so one learner pressing Submit once could file
// four public issues, and the exactly-once ledger would never see it: the retries happen inside
// the HttpClient pipeline, below the layer that holds the claim.
//
// Retrying is only ever safe for an idempotent request. This one is not, so it retries never;
// a failure is surfaced to the caller and the ledger decides what it proves.
// EXTEXP0001: RemoveAllResilienceHandlers is marked experimental for API-shape churn, not for
// behaviour. It is suppressed knowingly and narrowly here because the alternative — reaching into
// the standard handler's options through its undocumented "<client>-standard" options name —
// couples this call site to a convention that can change without a compiler error, and failing
// silently there means duplicate public issues. FeedbackSubmissionOutcomePostgresTests asserts the
// resulting behaviour (exactly one call on a retryable failure), so if this API ever changes the
// suite fails rather than the repository filling with duplicates.
#pragma warning disable EXTEXP0001
builder.Services.AddHttpClient("GitHub", client =>
{
    client.BaseAddress = new Uri("https://api.github.com");
    client.DefaultRequestHeaders.Add("Accept", "application/vnd.github+json");
    client.DefaultRequestHeaders.Add("User-Agent", "SentenceStudio");
    client.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2022-11-28");

    // Explicit, because removing the pipeline also removed its attempt timeout.
    client.Timeout = TimeSpan.FromSeconds(30);
})
.RemoveAllResilienceHandlers();
#pragma warning restore EXTEXP0001

// Feedback lane: its dedicated HMAC key, the server-only submission ledger and rate windows,
// the retention sweep, and the erasure service.
//
// AddFeedback resolves the signing key eagerly, so a non-Development host with no
// Feedback:HmacKey — or one sharing Jwt:SigningKey — throws here rather than serving a feature
// whose tokens are forgeable across a restart. That is deliberate: it fails the rollout instead
// of the first learner request.
builder.Services.AddFeedback(builder.Configuration, builder.Environment);

var elevenLabsKey = builder.Configuration["ElevenLabsKey"];
if (!string.IsNullOrWhiteSpace(elevenLabsKey))
{
    // Korean transcripts can run several thousand chars; the SDK's default HttpClient
    // timeout (100s) trips on /synthesize-timestamped with long input. Bump to 5 min.
    var elevenLabsHttp = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
    builder.Services.AddSingleton(new ElevenLabsClient(elevenLabsKey, httpClient: elevenLabsHttp));
    // One instance serves the voices endpoint and the speech voice check (one shared, cached
    // account voice list).
    builder.Services.AddSingleton<SentenceStudio.Services.Speech.VoiceDiscoveryService>();
    builder.Services.AddSingleton<SentenceStudio.Services.Speech.IVoiceDiscoveryService>(sp =>
        sp.GetRequiredService<SentenceStudio.Services.Speech.VoiceDiscoveryService>());
    builder.Services.AddSingleton<SentenceStudio.Services.Speech.IAccountVoiceSource>(sp =>
        sp.GetRequiredService<SentenceStudio.Services.Speech.VoiceDiscoveryService>());
    builder.Services.AddSingleton<ISpeechClipProvider, ElevenLabsSpeechClipProvider>();
}

// Generated speech clips are kept in the media blob container and reused across clients and
// learners, so each distinct clip is paid for once. Off when no container is configured.
builder.Services.AddSpeechClipCache(builder.Configuration, builder.Environment);
// Voice slugs and the IDs this API offers (built-in, configured, or listed by /speech/voices).
builder.Services.AddSingleton<SpeechVoiceResolver>();

var app = builder.Build();

if (skipDatabaseInitialization &&
    !app.Environment.IsDevelopment() &&
    !app.Environment.IsEnvironment("Testing"))
{
    throw new InvalidOperationException(
        "The API owns application schema migrations; Database:SkipMigrateOnStartup is only allowed in Development or Testing.");
}

if (!skipDatabaseInitialization)
{
    // The API alone owns pre-listen writes. Each startup-only EF context and CoreSync
    // provisions on this one open backend; runtime DI remains independently pooled.
    StartupDbContextFactory.RequireSingleDatabase(app.Configuration);
    var startupToken = app.Lifetime.ApplicationStopping;
    var connectionString = app.Configuration.GetConnectionString("sentencestudio")!;
    var startupAttestor = app.Services.GetService<IStartupConnectionAttestor>();
    if (app.Environment.IsEnvironment("Testing") && startupAttestor is null)
    {
        throw new InvalidOperationException(
            "Testing API startup requires a prewrite attestor for its actual PostgreSQL connection.");
    }

    await using (var startupLock = await PostgresApplicationStartupLock.AcquireAsync(
        connectionString, startupToken, startupAttestor))
    {
        var contexts = new StartupDbContextFactory(startupLock);
        using var scope = app.Services.CreateScope();
        using var db = contexts.CreateApplication();
        if (!db.Database.GetMigrations().Any())
        {
            throw new InvalidOperationException(
                "API cannot start: no application migrations were discovered.");
        }

        await db.Database.MigrateAsync(startupToken);
        startupLock.EnsureActive(startupToken);

        Action assertSession = () => startupLock.EnsureActive(startupToken);
        var backfillService = scope.ServiceProvider.GetRequiredService<VocabularyClassificationBackfillService>();
        await backfillService.BackfillLexicalUnitTypesAsync(db, assertSession, startupToken);
        assertSession();
        await backfillService.BackfillPhraseConstituentsAsync(db, assertSession, startupToken);
        assertSession();
        // MAUI devices run this at their startup; the server runs it so devices on sync v2, which
        // run no repairs, receive the moved schedules through their pull.
        var knownMoved = await SentenceStudio.Services.Spaced.KnownScheduleRepair.ApplyAsync(db, startupToken);
        assertSession();
        app.Logger.LogInformation("Known words moved to a 60-day review: {Count}", knownMoved);
        var wordOwnership = await VocabularyWordOwnership.BackfillAsync(
            db, assertSession, startupToken);
        assertSession();
        app.Logger.LogInformation(
            "Vocabulary word owners: {Stamped} stamped, {Shared} shared, {Unlinked} unlinked, {NotAProfile} left ownerless (only owner is not a profile)",
            wordOwnership.Stamped.Count, wordOwnership.Shared, wordOwnership.Unlinked, wordOwnership.OwnerNotAProfile);
        // Example sentences take their resource's or word's owner (SyncOwnersPhase3's rule), which
        // the migration could not apply to words stamped only just now; unowned rows are hidden.
        var sentenceOwners = await VocabularyWordOwnership.StampExampleSentencesAsync(
            db, assertSession, startupToken);
        assertSession();
        app.Logger.LogInformation(
            "Example sentence owners: {WithWords} stamped with their words, {AfterWords} stamped after",
            wordOwnership.SentencesStamped, sentenceOwners);

        // The profile's one level becomes the studied language's current level, once per learner
        // (docs/settings-by-language.md). Before provisioning: the first run's rows are touched
        // below with the rest of the new table.
        var firstLevels = await LearnerLevelBackfill.AddFirstLevelsAsync(db, owner: null, startupToken);
        assertSession();
        if (firstLevels > 0)
            await db.SaveChangesAsync(startupToken);
        assertSession();
        app.Logger.LogInformation("Current levels taken from profiles: {Count}", firstLevels);

        // Seed Korean number content (NumberDrill activity — idempotent upsert by natural key)
        var numberSeeder = new SentenceStudio.Services.Numbers.NumberContentSeeder(
            db, scope.ServiceProvider.GetRequiredService<
                ILogger<SentenceStudio.Services.Numbers.NumberContentSeeder>>());
        await numberSeeder.SeedAsync("ko", assertSession, startupToken);
        assertSession();

        // Tables that join sync now get their existing rows touched once, after
        // tracking exists, so every device of each owner downloads them
        // (docs/sync-all-tables-plan.md). Read before provisioning.
        var lateTables = await SyncLateTables.UntrackedAsync(db, startupToken);
        assertSession();

        // The concrete overload is required: ISyncProvider would open other connections.
        var syncProvider = app.Services.GetRequiredService<PostgreSQLSyncProvider>();
        await startupLock.ProvisionAsync(syncProvider, startupToken);
        assertSession();
        await SyncLateTables.TouchAsync(db, lateTables, owner: null, app.Logger, startupToken);
        assertSession();

        // Coach and feedback keep independent migration histories but never use
        // independent startup connections. Ordinary schema errors still degrade
        // the optional feature; cancellation or lock loss stops the whole host.
        var coachStartupLogger = scope.ServiceProvider
            .GetRequiredService<ILoggerFactory>()
            .CreateLogger("SentenceStudio.Api.Coach.Migrations");

        var keyRingPlan = scope.ServiceProvider
            .GetService<SentenceStudio.Api.Security.DataProtection.CoachKeyRingPlan>();

        if (keyRingPlan is null || !keyRingPlan.IsDurable)
        {
            coachStartupLogger.LogWarning(
                "Coach Data Protection is using the host default key ring. Protected coach rows " +
                "written now may not be readable after a restart. {KeyRing}",
                keyRingPlan?.Describe() ?? "Mode=HostDefault");
        }
        else
        {
            coachStartupLogger.LogInformation("Coach Data Protection key ring: {KeyRing}", keyRingPlan.Describe());
        }

        await OptionalStartupMigration.RunAsync(
            async ct =>
            {
                using var coachDb = contexts.CreateCoach();
                await coachDb.Database.MigrateAsync(ct);
                assertSession();
                coachStartupLogger.LogInformation("Coach schema is up to date.");
            },
            startupLock.VerifyHeldAsync,
            ex => coachStartupLogger.LogError(ex,
                "Coach migrations failed; the coach feature will be unavailable."),
            startupToken);

        var feedbackStartupLogger = scope.ServiceProvider
            .GetRequiredService<ILoggerFactory>()
            .CreateLogger("SentenceStudio.Api.Feedback.Migrations");
        await OptionalStartupMigration.RunAsync(
            async ct =>
            {
                using var feedbackDb = contexts.CreateFeedback();
                await feedbackDb.Database.MigrateAsync(ct);
                assertSession();
                feedbackStartupLogger.LogInformation("Feedback schema is up to date.");
            },
            startupLock.VerifyHeldAsync,
            ex => feedbackStartupLogger.LogError(ex,
                "Feedback migrations failed; feedback submission will be unavailable."),
            startupToken);

        // The admin portal's audit log. If its schema cannot be brought up to date the admin
        // routes fail closed on their first audit write; learners are unaffected.
        var adminStartupLogger = scope.ServiceProvider
            .GetRequiredService<ILoggerFactory>()
            .CreateLogger("SentenceStudio.Api.Admin.Migrations");
        await OptionalStartupMigration.RunAsync(
            async ct =>
            {
                using var adminDb = contexts.CreateAdmin();
                await adminDb.Database.MigrateAsync(ct);
                assertSession();
                adminStartupLogger.LogInformation("Admin schema is up to date.");
            },
            startupLock.VerifyHeldAsync,
            ex => adminStartupLogger.LogError(ex,
                "Admin migrations failed; the admin portal will be unavailable."),
            startupToken);

        if (seedDevelopmentAccounts)
        {
            // UserManager's default scoped store would silently take a different
            // connection. Give it a startup-only store bound to the fenced context.
            using var identityDb = contexts.CreateApplication();
            using var identityStore = new UserStore<ApplicationUser, IdentityRole, ApplicationDbContext>(
                identityDb);
            using var userManager = ActivatorUtilities.CreateInstance<UserManager<ApplicationUser>>(
                scope.ServiceProvider, identityStore);
            var devSeeder = scope.ServiceProvider.GetRequiredService<DevTestAccountSeeder>();
            await devSeeder.SeedAsync(userManager, identityDb, assertSession, startupToken);
            assertSession();
        }

        if (!app.Environment.IsEnvironment("Testing"))
        {
            var diagnostics = scope.ServiceProvider.GetRequiredService<ILoggerFactory>()
                .CreateLogger("SentenceStudio.Api.Diagnostics.EmptyUsersStartupCheck");
            await LogEmptyUsersStartupCheckAsync(
                db, diagnostics, app.Configuration, startupToken, startupLock.VerifyHeldAsync);
        }
    }
}

// Startup detection: warn loudly if AspNetUsers is empty. Catches the multi-worktree
// case where Aspire spun up a fresh Postgres volume separate from the one holding real
// user data. Read-only — SELECT COUNT(*) only, never mutates.
// A host deliberately skipping initialization has no lock and uses the ordinary runtime context.
if (skipDatabaseInitialization && !app.Environment.IsEnvironment("Testing"))
{
    using var scope = app.Services.CreateScope();
    var startupLogger = scope.ServiceProvider
        .GetRequiredService<ILoggerFactory>()
        .CreateLogger("SentenceStudio.Api.Diagnostics.EmptyUsersStartupCheck");
    var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
    await LogEmptyUsersStartupCheckAsync(
        db, startupLogger, app.Configuration, app.Lifetime.ApplicationStopping);
}

// Global unhandled-exception handler — MUST be the first middleware in the pipeline so it
// catches exceptions from auth, CORS, CoreSync, and endpoint code alike. ASP.NET Core OTel
// instrumentation tags exceptions on the request span but does NOT emit them as `exceptions`
// telemetry rows. Logging via ILogger.LogError pushes them through the OTel log exporter,
// which DOES land them in App Insights' `exceptions` table for KQL.
app.UseExceptionHandler(exceptionHandlerApp =>
{
    exceptionHandlerApp.Run(async context =>
    {
        var feature = context.Features.Get<IExceptionHandlerFeature>();
        if (feature?.Error is { } ex)
        {
            var logger = context.RequestServices
                .GetRequiredService<ILoggerFactory>()
                .CreateLogger("UnhandledException");

            logger.LogError(ex,
                "Unhandled exception in {Method} {Path}",
                context.Request.Method,
                context.Request.Path);
        }

        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        context.Response.ContentType = "application/problem+json";
        await context.Response.WriteAsync("""
            {"type":"about:blank","title":"Internal Server Error","status":500,"detail":"An unexpected error occurred."}
            """);
    });
});

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
}

// Skip HTTPS redirect in development — Aspire may terminate TLS at the proxy.
if (!app.Environment.IsDevelopment())
{
    app.UseHttpsRedirection();
}

app.UseSecurityHeaders();
app.UseCors(app.Environment.IsDevelopment() ? "AllowDevClients" : "AllowWebApp");
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.UseAdminPortal();
app.UseMiddleware<TenantContextMiddleware>();

// Health endpoints — exposed in Development so the Aspire dashboard can render check
// status (including aspnet-users-populated). Skipped in Production to avoid leaking
// internal diagnostics; production health is observed via App Insights / OTEL instead.
if (app.Environment.IsDevelopment())
{
    app.MapHealthChecks("/health");
    app.MapHealthChecks("/alive", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions
    {
        Predicate = static r => r.Tags.Contains("live")
    });
}
app.UseCoreSyncHttpServer(optionsConfigure: options =>
{
    options.AllEndpoints = endpoint =>
    {
        endpoint.RequireAuthorization();
        endpoint.AddEndpointFilter(async (context, next) =>
        {
            try
            {
                // Runs before every route-specific filter, on every CoreSync route.
                var services = context.HttpContext.RequestServices;
                if (NativeOwnerSyncProvider.GetNativeOwner(context.HttpContext) is null
                    && !services.GetRequiredService<SyncAccessOptions>().AllowHeaderlessClients)
                {
                    services.GetRequiredService<ILogger<SyncAccessOptions>>().LogWarning(
                        "CoreSync refused a request without the {Header} header.",
                        SharedSyncRegistration.NativeOwnerHeader);
                    return Results.StatusCode(StatusCodes.Status403Forbidden);
                }
                return await next(context);
            }
            catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status403Forbidden)
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }
        });
    };
    options.GetBulkChangeSetAsyncEndPoint = endpoint =>
        endpoint.AddEndpointFilter(NativeSyncDownloadSessions.BindDownloadAsync);
    options.GetBulkChangeSetItemEndPoint = endpoint =>
        endpoint.AddEndpointFilter(NativeSyncDownloadSessions.GuardChunkAsync);
    options.GetBulkChangeSetItemBinaryEndPoint = endpoint =>
        endpoint.AddEndpointFilter(NativeSyncDownloadSessions.GuardChunkAsync);
    options.PostBeginApplyBulkChangesEndPoint = endpoint =>
        endpoint.AddEndpointFilter(NativeSyncUploadSessions.GuardBeginAsync);
    options.PostApplyBulkChangesItemEndPoint = endpoint =>
        endpoint.AddEndpointFilter(NativeSyncUploadSessions.GuardJsonChunkAsync);
    options.PostApplyBulkChangesItemBinaryEndPoint = endpoint =>
        endpoint.AddEndpointFilter(NativeSyncUploadSessions.GuardBinaryChunkAsync);
    options.PostCompleteApplyBulkChangesAsyncEndPoint = endpoint =>
        endpoint.AddEndpointFilter(NativeSyncUploadSessions.GuardCompleteAsync);
    options.PostCompleteApplyBulkChangesBinaryAsyncEndPoint = endpoint =>
        endpoint.AddEndpointFilter(NativeSyncUploadSessions.GuardCompleteAsync);
});

// Auth endpoints (anonymous — they handle login/register)
app.MapAuthEndpoints();

// Daily plan v2 endpoints — see docs/daily-plan-server-contract.md /
// plan.md. Replaces the legacy /api/v1/plans/generate stub below (kept
// for backward compat during the MAUI Blazor v2 flip).
app.MapPlans();
app.MapActivityLog();

// Learning Coach. The whole group 404s when the feature is off or the learner is outside
// the cohort — the routes are always mapped so the flag can be flipped without a redeploy.
app.MapCoach();
app.MapCoachVocabularySets();

// The learner's response-report routes. Always mapped and gated per request on
// Coach:Reports:Enabled, so the switch can be flipped without a redeploy and a disabled feature
// is indistinguishable from an unknown route rather than advertising itself with a 403.
app.MapCoachResponseReports();

// The admin portal's routes. Always mapped; a caller who is not an admin gets the same 404 as
// for a path that does not exist. The feedback inbox under /api/admin/reports replaces the
// Development-only Sam operator routes that used to be mapped here.
app.MapAdminEndpoints();

// The session stack's sample data (scripts/session-stack.sh seed). Mapped only in Development
// with DevSampleData:Enabled, which only that script sets.
SentenceStudio.Api.Dev.DevSampleDataEndpoints.MapDevSampleDataEndpoints(app);

// YouTube channel monitoring endpoints
app.MapChannelEndpoints();
app.MapImportEndpoints();

// Feedback endpoints (GitHub issue creation)
app.MapFeedbackEndpoints();

// Version and release notes endpoints (public)
app.MapVersionEndpoints();

// User profile endpoints (per-user GET/PUT)
app.MapProfileEndpoints();

// Speech / voice discovery
app.MapSpeechEndpoints();
// Short-lived client secrets for device-side realtime voice sessions (MAUI Conversation voice mode).
app.MapRealtimeEndpoints();

app.MapGet("/api/v1/auth/bootstrap", (ClaimsPrincipal user, ITenantContext tenantContext) =>
    Results.Ok(new BootstrapResponse
    {
        TenantId = tenantContext.TenantId ?? user.FindFirstValue("tenant_id"),
        UserId = tenantContext.UserId ?? user.FindFirstValue(ClaimTypes.NameIdentifier),
        DisplayName = tenantContext.DisplayName ?? user.FindFirstValue(ClaimTypes.Name),
        Email = tenantContext.Email ?? user.FindFirstValue(ClaimTypes.Email)
    }))
    .RequireAuthorization();

app.MapPost("/api/v1/ai/chat", async (ChatRequest request, [FromServices] IServiceProvider sp, CancellationToken cancellationToken) =>
    {
        var chatClient = ResolveTieredChatClient(sp, request.Tier);
        if (chatClient == null)
        {
            return Results.Problem("OpenAI client is not configured.", statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        var responseType = ResolveResponseType(request.ResponseType);
        // If type resolution fails, fall back to string/text response rather than 400.
        // The client prompt already requests JSON format, so the client can parse it.
        if (!AiChatOptionsFactory.IsSupportedReasoningEffort(request.ReasoningEffort))
        {
            return Results.BadRequest("ReasoningEffort must be one of: minimal, low, medium, high.");
        }

        if (responseType == null || responseType == typeof(string))
        {
            var options = AiChatOptionsFactory.Create(request.Scenario, request.ReasoningEffort);

            var response = await chatClient.GetResponseAsync(
                new[]
                {
                    new ChatMessage(ChatRole.User, request.Message)
                },
                options,
                cancellationToken);

            return Results.Ok(new SentenceStudio.Contracts.Ai.ChatResponse
            {
                Response = response.Text ?? string.Empty,
                Language = null
            });
        }

        var typedResult = await GetTypedResponseAsync(
            chatClient,
            request.Message,
            request.Scenario,
            request.ReasoningEffort,
            responseType,
            cancellationToken);

        var json = JsonSerializer.Serialize(typedResult, responseType);
        return Results.Ok(new SentenceStudio.Contracts.Ai.ChatResponse
        {
            Response = json,
            Language = null
        });
    })
    .RequireAuthorization();

app.MapPost("/api/v1/ai/chat-messages", async (ChatMessagesRequest request, [FromServices] IChatClient? chatClient, CancellationToken cancellationToken) =>
    {
        if (chatClient == null)
        {
            return Results.Problem("OpenAI client is not configured.", statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        var messages = request.Messages.Select(m => new ChatMessage(
            m.Role switch
            {
                "assistant" => ChatRole.Assistant,
                "system" => ChatRole.System,
                _ => ChatRole.User
            },
            m.Content)).ToList();

        var responseType = ResolveResponseType(request.ResponseType);

        var options = string.IsNullOrWhiteSpace(request.Instructions)
            ? null
            : new ChatOptions { Instructions = request.Instructions };

        if (responseType == null || responseType == typeof(string))
        {
            var response = await chatClient.GetResponseAsync(messages, options, cancellationToken);
            return Results.Ok(new SentenceStudio.Contracts.Ai.ChatResponse
            {
                Response = response.Text ?? string.Empty
            });
        }

        // Typed response via reflection
        var method = typeof(Program)
            .GetMethods(BindingFlags.NonPublic | BindingFlags.Static)
            .FirstOrDefault(m => m.Name.Contains(nameof(GetTypedResponseFromMessagesAsync)) && m.IsGenericMethodDefinition)
            ?? throw new InvalidOperationException($"Could not find method {nameof(GetTypedResponseFromMessagesAsync)} via reflection.");
        var genericMethod = method.MakeGenericMethod(responseType);
        var task = (Task<object?>)genericMethod.Invoke(null, new object?[] { chatClient, messages, request.Instructions, cancellationToken })!;
        var typedResult = await task;

        var json = JsonSerializer.Serialize(typedResult, responseType);
        return Results.Ok(new SentenceStudio.Contracts.Ai.ChatResponse
        {
            Response = json
        });
    })
    .RequireAuthorization();

app.MapPost("/api/v1/ai/analyze-image", async (AnalyzeImageRequest request, [FromServices] IChatClient? chatClient, CancellationToken cancellationToken) =>
    {
        if (chatClient == null)
        {
            return Results.Problem("OpenAI client is not configured.", statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        if (string.IsNullOrWhiteSpace(request.ImageBase64))
        {
            return Results.BadRequest("ImageBase64 is required.");
        }

        // Hard cap on the base64-encoded payload size. 14 MB of base64 decodes
        // to ~10 MB of raw image bytes, well above any photo the client would
        // legitimately send. Strings of unbounded size let a caller hold a
        // request thread + AI quota hostage.
        const int MaxImageBase64Length = 14 * 1024 * 1024;
        if (request.ImageBase64.Length > MaxImageBase64Length)
        {
            return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        }

        // Allow-list of media types the downstream multimodal model actually
        // accepts. Anything else gets rejected before we burn a token on it.
        var allowedMediaTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "image/jpeg",
            "image/png",
            "image/webp",
            "image/gif"
        };
        if (string.IsNullOrWhiteSpace(request.MediaType) || !allowedMediaTypes.Contains(request.MediaType))
        {
            return Results.BadRequest("MediaType must be one of: image/jpeg, image/png, image/webp, image/gif.");
        }

        byte[] imageBytes;
        try
        {
            imageBytes = Convert.FromBase64String(request.ImageBase64);
        }
        catch (FormatException)
        {
            return Results.BadRequest("ImageBase64 is not valid base64.");
        }

        var dataUri = $"data:{request.MediaType};base64,{request.ImageBase64}";

        var message = new ChatMessage(ChatRole.User, request.Prompt);
        message.Contents.Add(new DataContent(new Uri(dataUri), mediaType: request.MediaType));

        var response = await chatClient.GetResponseAsync(
            new[] { message },
            cancellationToken: cancellationToken);

        return Results.Ok(new SentenceStudio.Contracts.Ai.ChatResponse
        {
            Response = response.Text ?? string.Empty
        });
    })
    .RequireAuthorization();

// Devices re-request their own rows of newly synced tables (docs/sync-all-tables-plan.md).
SentenceStudio.Api.Sync.SyncResendEndpoint.MapSyncResend(app);
// The device sync protocol that replaces CoreSync for the native apps (docs/sync-contract.md).
SentenceStudio.Api.Sync.V2.DeviceSyncEndpoints.MapDeviceSync(app);

app.MapPost("/api/v1/speech/synthesize", async (
        SynthesizeRequest request,
        [FromServices] ISpeechClipProvider? provider,
        [FromServices] SpeechClipCache clipCache,
        [FromServices] SpeechVoiceResolver voices,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken) =>
    {
        var logger = loggerFactory.CreateLogger("SpeechEndpoints");

        if (provider == null)
        {
            return Results.Problem("ElevenLabs client is not configured.", statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        // Optional voice settings (web and MAUI pages send their own). Omitted settings keep the
        // values this endpoint has always used, so those requests share the clips stored before.
        if (request.Stability is { } s && !float.IsFinite(s)
            || request.SimilarityBoost is { } b && !float.IsFinite(b)
            || request.Speed is { } r && !float.IsFinite(r))
        {
            return Results.BadRequest(new { error = "Voice settings must be finite numbers." });
        }

        var stability = Math.Clamp(request.Stability ?? SpeechClipSpec.DefaultSynthesizeStability, 0f, 1f);
        var similarityBoost = Math.Clamp(request.SimilarityBoost ?? SpeechClipSpec.DefaultSynthesizeSimilarityBoost, 0f, 1f);
        var speed = Math.Clamp(request.Speed ?? SpeechClipSpec.DefaultSynthesizeSpeed, 0.7f, 1.2f);

        var voice = await voices.ResolveAsync(request.VoiceId, cancellationToken);
        var voiceId = voice.VoiceId;
        var model = ResolveElevenLabsModel(
            app.Configuration["AI:ElevenLabs:InteractiveModel"],
            new Model("eleven_v3"));

        try
        {
            // A repeat of the same text, voice, model and settings is served from the media
            // container without a paid call; see SpeechClipCache.
            var spec = SpeechClipSpec.ForSynthesize(voiceId, model.Id, request.Text, stability, similarityBoost, speed);
            var audioBytes = await clipCache.GetOrGenerateAsync(spec, provider, cancellationToken);
            var base64 = Convert.ToBase64String(audioBytes);

            return Results.Ok(new SynthesizeResponse
            {
                AudioUrl = $"data:audio/mpeg;base64,{base64}",
                VoiceId = voiceId,
                VoiceSubstituted = voice.Substituted
            });
        }
        catch (Exception ex)
        {
            // The exception object is deliberately not passed to the logger. The text being
            // synthesized is learner content, and a provider failure routinely echoes the
            // offending input back in its message, an inner exception, or Data.
            // See CoachExceptionSanitizer.
            var facts = CoachExceptionSanitizer.Describe(ex);
            logger.LogError(
                "synthesize failed for voice {VoiceId}. " +
                "Category={FailureCategory} ProviderStatus={ProviderStatus} " +
                "ProviderCode={ProviderErrorCode} InnerDepth={InnerDepth}",
                voiceId, facts.Category, facts.ProviderStatus, facts.ProviderErrorCode, facts.InnerDepth);
            return Results.Problem(
                detail: "Failed to synthesize audio.",
                statusCode: StatusCodes.Status502BadGateway);
        }
    })
    .RequireAuthorization();

// Voice slugs and IDs are resolved by SpeechVoiceResolver: only voices this API offers are used,
// anything else falls back to the default voice.

static Model ResolveElevenLabsModel(string? configuredModel, Model fallback)
{
    if (string.IsNullOrWhiteSpace(configuredModel))
    {
        return fallback;
    }

    var normalized = configuredModel.Trim();
    return normalized switch
    {
        "V3" or "v3" or "eleven_v3" => new Model("eleven_v3"),
        "FlashV2_5" or "eleven_flash_v2_5" => Model.FlashV2_5,
        "TurboV2_5" or "eleven_turbo_v2_5" => Model.TurboV2_5,
        "TurboV2" or "eleven_turbo_v2" => Model.EnglishTurboV2,
        "FlashV2" or "eleven_flash_v2" => Model.FlashV2,
        "MultiLingualV2" or "eleven_multilingual_v2" => Model.MultiLingualV2,
        _ => fallback
    };
}

app.MapPost("/api/v1/speech/synthesize-timestamped", async (
        SynthesizeTimestampedRequest request,
        ClaimsPrincipal user,
        [FromServices] ISpeechClipProvider? provider,
        [FromServices] SpeechClipCache clipCache,
        [FromServices] SpeechVoiceResolver voices,
        [FromServices] ApplicationDbContext db,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken) =>
    {
        var logger = loggerFactory.CreateLogger("SpeechEndpoints");

        if (provider == null)
        {
            return Results.Problem("ElevenLabs client is not configured.", statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        var userProfileId = user.FindFirstValue(AuthClaimTypes.UserProfileId);
        if (string.IsNullOrWhiteSpace(userProfileId))
        {
            return Results.Unauthorized();
        }

        if (string.IsNullOrWhiteSpace(request.ResourceId))
        {
            return Results.BadRequest(new { error = "ResourceId is required." });
        }

        // Scope by caller so an authenticated user can't synthesize another
        // user's resource by GUID (IDOR). Matches LearningResourceRepository
        // contract (r.UserProfileId == userId).
        var resource = await db.LearningResources
            .AsNoTracking()
            .FirstOrDefaultAsync(
                r => r.Id == request.ResourceId && r.UserProfileId == userProfileId,
                cancellationToken);

        if (resource is null)
        {
            return Results.NotFound(new { error = $"LearningResource '{request.ResourceId}' not found." });
        }

        if (string.IsNullOrWhiteSpace(resource.Transcript))
        {
            return Results.BadRequest(new { error = "LearningResource has no transcript to synthesize." });
        }

        // Cap synthesis size: ElevenLabs is paid per character and long
        // transcripts already push the 5-minute HTTP timeout. ~20k chars is
        // a generous upper bound (a typical chapter is well under that).
        const int kMaxTranscriptChars = 20_000;
        if (resource.Transcript.Length > kMaxTranscriptChars)
        {
            return Results.BadRequest(new
            {
                error = $"Transcript exceeds maximum length of {kMaxTranscriptChars} characters."
            });
        }

        var voice = await voices.ResolveAsync(request.VoiceId, cancellationToken);
        var voiceId = voice.VoiceId;

        // Clamp VoiceSettings to documented ElevenLabs ranges so callers can't
        // pass NaN / out-of-band values that either error from upstream or
        // produce undefined behaviour.
        var stability = Math.Clamp(float.IsFinite(request.Stability) ? request.Stability : 0.5f, 0f, 1f);
        var similarityBoost = Math.Clamp(float.IsFinite(request.SimilarityBoost) ? request.SimilarityBoost : 0.75f, 0f, 1f);
        var speed = Math.Clamp(float.IsFinite(request.Speed) ? request.Speed : 1.0f, 0.7f, 1.2f);

        try
        {
            // The owner check above runs first; the cache key is the transcript text and voice
            // settings only, so learners with the same transcript share one stored clip.
            var spec = SpeechClipSpec.ForTimestamped(voiceId, stability, similarityBoost, speed, resource.Transcript);
            var clip = await clipCache.GetOrGenerateTimestampedAsync(spec, provider, cancellationToken);
            var base64 = Convert.ToBase64String(clip.Audio);

            logger.LogInformation(
                "synthesize-timestamped: resource {ResourceId} user {UserProfileId} voice {VoiceId} chars {CharCount} duration {Duration:F2}s",
                request.ResourceId, userProfileId, voiceId, clip.Characters.Count, clip.DurationSeconds);

            return Results.Ok(new SynthesizeTimestampedResponse
            {
                AudioUrl = $"data:audio/mpeg;base64,{base64}",
                DurationSeconds = clip.DurationSeconds,
                Characters = clip.Characters.ToList(),
                VoiceId = voiceId,
                VoiceSubstituted = voice.Substituted,
                // Clients check that their copy of the transcript is the one these timings belong to.
                TranscriptSha256 = SentenceStudio.Services.Speech.TimestampedSpeech.TranscriptSha256(resource.Transcript)
            });
        }
        catch (Exception ex)
        {
            // Only content-free shape facts are logged. The synthesized text is learner
            // content and a provider failure routinely echoes it back through
            // Exception.ToString(). See CoachExceptionSanitizer.
            var facts = CoachExceptionSanitizer.Describe(ex);
            logger.LogError(
                "synthesize-timestamped failed for resource {ResourceId}. " +
                "Category={FailureCategory} ProviderStatus={ProviderStatus} " +
                "ProviderCode={ProviderErrorCode} InnerDepth={InnerDepth}",
                request.ResourceId, facts.Category, facts.ProviderStatus, facts.ProviderErrorCode, facts.InnerDepth);
            return Results.Problem(
                detail: "Failed to synthesize timestamped audio.",
                statusCode: StatusCodes.Status502BadGateway);
        }
    })
    .RequireAuthorization();

app.MapPost("/api/v1/plans/generate", (
        GeneratePlanRequest request,
        ClaimsPrincipal user,
        ILogger<PlansLog> logger) =>
    {
        var userProfileId = user.FindFirstValue(AuthClaimTypes.UserProfileId);
        if (string.IsNullOrWhiteSpace(userProfileId))
        {
            return Results.Unauthorized();
        }

        logger.LogInformation("plans/generate for {UserProfileId}", userProfileId);
        return Results.Ok(BuildPlanResponse(request));
    })
    .RequireAuthorization();

app.MapPost("/api/v1/vocabulary/{wordId}/status", async (
    string wordId,
    SetVocabularyStatusRequest request,
    ClaimsPrincipal user,
    IVocabularyProgressService progressService,
    ApplicationDbContext db) =>
{
    var userId = user.FindFirstValue(AuthClaimTypes.UserProfileId);
    if (string.IsNullOrWhiteSpace(userId))
    {
        return Results.Unauthorized();
    }

    // Progress follows its word: only a word recorded to the learner (the one ownership rule).
    if (!await db.VocabularyWords.AsNoTracking().OwnedBy(userId).AnyAsync(word => word.Id == wordId))
    {
        return Results.NotFound();
    }

    // Known, Learning (Practice again) or Unknown (Start over); an older client's "Familiar" is
    // read as Known (docs/known-words-plan.md).
    if (!Enum.TryParse<LearningStatus>(request.Status, ignoreCase: true, out var status))
    {
        return Results.BadRequest($"Invalid status '{request.Status}'. Valid values: Known, Learning, Unknown.");
    }

    var action = status switch
    {
        LearningStatus.Known or LearningStatus.Familiar => VocabularyLearnerAction.MarkKnown,
        LearningStatus.Learning => VocabularyLearnerAction.PracticeAgain,
        _ => VocabularyLearnerAction.StartOver
    };
    var marked = await progressService.SetLearnerMarkAsync([wordId], action, userId);
    if (marked.Changed == 0)
    {
        return Results.BadRequest(marked.RefusalKey == "Vocabulary_MarkKnownPracticeLed"
            ? "Mark Known is not available in Practice-led learning."
            : "The word's status was not changed.");
    }

    var progress = await progressService.GetProgressAsync(wordId, userId);
    var mode = await progressService.GetLearningModeAsync(userId);

    return Results.Ok(new VocabularyProgressResponse
    {
        Id = progress.Id,
        VocabularyWordId = progress.VocabularyWordId,
        Status = VocabularyKnownRule.Status(progress, mode).ToString(),
        MasteryScore = progress.MasteryScore,
        IsUserDeclared = progress.IsUserDeclared,
        UserDeclaredAt = progress.UserDeclaredAt,
        VerificationState = progress.VerificationState.ToString(),
        CurrentStreak = progress.CurrentStreak,
        TotalAttempts = progress.TotalAttempts
    });
})
.RequireAuthorization();




static GeneratePlanResponse BuildPlanResponse(GeneratePlanRequest request)
{
    var totalMinutes = Math.Clamp(request.Minutes ?? 30, 10, 90);
    var vocabMinutes = Math.Clamp(totalMinutes / 3, 6, 12);
    var conversationMinutes = Math.Clamp(totalMinutes / 3, 5, 15);
    var remainingMinutes = totalMinutes - vocabMinutes - conversationMinutes;

    if (remainingMinutes < 5)
    {
        conversationMinutes += remainingMinutes;
        remainingMinutes = 0;
    }

    var activities = new List<GeneratePlanActivity>
    {
        new()
        {
            ActivityType = "VocabularyReview",
            EstimatedMinutes = vocabMinutes,
            Priority = 1,
            VocabWordCount = Math.Clamp(vocabMinutes * 2, 8, 24)
        },
        new()
        {
            ActivityType = "Conversation",
            EstimatedMinutes = conversationMinutes,
            Priority = 2
        }
    };

    if (remainingMinutes > 0)
    {
        activities.Add(new GeneratePlanActivity
        {
            ActivityType = "Reading",
            EstimatedMinutes = remainingMinutes,
            Priority = 3
        });
    }

    return new GeneratePlanResponse
    {
        PlanId = Guid.NewGuid().ToString("N")[..16],
        Rationale = "Locally generated API plan balancing review and production activities.",
        Activities = activities
    };
}

static async Task<object?> GetTypedResponseAsync(
    IChatClient chatClient,
    string message,
    string? instructions,
    string? reasoningEffort,
    Type responseType,
    CancellationToken cancellationToken)
{
    var method = typeof(Program)
        .GetMethods(BindingFlags.NonPublic | BindingFlags.Static)
        .FirstOrDefault(m => m.Name.Contains(nameof(GetTypedResponseCoreAsync)) && m.IsGenericMethodDefinition)
        ?? throw new InvalidOperationException($"Could not find method {nameof(GetTypedResponseCoreAsync)} via reflection.");

    var genericMethod = method.MakeGenericMethod(responseType);

    var task = (Task<object?>)genericMethod.Invoke(null, new object?[] { chatClient, message, instructions, reasoningEffort, cancellationToken })!;
    return await task;
}

static async Task<object?> GetTypedResponseCoreAsync<T>(
    IChatClient chatClient,
    string message,
    string? instructions,
    string? reasoningEffort,
    CancellationToken cancellationToken)
{
    var options = AiChatOptionsFactory.Create(instructions, reasoningEffort);

    var response = await chatClient.GetResponseAsync<T>(
        new[]
        {
            new ChatMessage(ChatRole.User, message)
        },
        options,
        cancellationToken: cancellationToken);
    return response.Result;
}

static async Task<object?> GetTypedResponseFromMessagesAsync<T>(
    IChatClient chatClient,
    IList<ChatMessage> messages,
    string? instructions,
    CancellationToken cancellationToken)
{
    var options = string.IsNullOrWhiteSpace(instructions)
        ? null
        : new ChatOptions { Instructions = instructions };

    var response = await chatClient.GetResponseAsync<T>(
        messages,
        options,
        cancellationToken: cancellationToken);
    return response.Result;
}

// Resolves the tier-keyed IChatClient for an incoming gateway request, falling back to the
// default (fast) client when the tier is unset/unknown or no keyed client is registered.
static IChatClient? ResolveTieredChatClient(IServiceProvider sp, string? requestedTier)
{
    var tier = string.Equals(requestedTier, nameof(AiTier.Reasoning), StringComparison.OrdinalIgnoreCase)
        ? AiTier.Reasoning
        : AiTier.Fast;

    return Microsoft.Extensions.DependencyInjection.ServiceProviderKeyedServiceExtensions
            .GetKeyedService<IChatClient>(sp, tier.ToKey())
        ?? (IChatClient?)sp.GetService(typeof(IChatClient));
}

static Type? ResolveResponseType(string? responseType)
{
    if (string.IsNullOrWhiteSpace(responseType))
    {
        return null;
    }

    if (responseType == typeof(string).FullName || responseType == typeof(string).AssemblyQualifiedName)
    {
        return typeof(string);
    }

    // Allow-list lookup by FullName only. The client transmits
    // typeof(T).AssemblyQualifiedName, but we strip the assembly suffix and
    // match against a hard-coded set so a caller cannot coax the server into
    // hydrating arbitrary loaded types via System.Text.Json. Adding a new DTO
    // requires editing AiResponseTypeRegistry.AllowedTypes.
    var fullName = StripAssemblyQualification(responseType);
    return AiResponseTypeRegistry.AllowedTypes.TryGetValue(fullName, out var type) ? type : null;
}

static string StripAssemblyQualification(string assemblyQualifiedName)
{
    // Find the end of the type name portion (after any generic args in [[ ]])
    int depth = 0;
    for (int i = 0; i < assemblyQualifiedName.Length; i++)
    {
        if (assemblyQualifiedName[i] == '[') depth++;
        else if (assemblyQualifiedName[i] == ']') depth--;
        else if (assemblyQualifiedName[i] == ',' && depth == 0)
        {
            return assemblyQualifiedName[..i].Trim();
        }
    }
    return assemblyQualifiedName.Trim();
}

app.Run();

static async Task LogEmptyUsersStartupCheckAsync(
    ApplicationDbContext db,
    ILogger startupLogger,
    IConfiguration configuration,
    CancellationToken cancellationToken,
    Func<CancellationToken, Task>? verifyLock = null)
{
    try
    {
        if (EmptyUsersDetector.IsPostgres(db))
        {
            var userCount = await db.Users.CountAsync(cancellationToken);
            if (verifyLock is not null)
            {
                await verifyLock(cancellationToken);
            }

            if (userCount == 0)
            {
                var connectionInfo = EmptyUsersDetector.DescribeConnection(db);
                startupLogger.LogCritical(
                    "{EmptyUsersBanner}", EmptyUsersDetector.BuildMessage(connectionInfo));
            }
            else
            {
                startupLogger.LogInformation(
                    "AspNetUsers populated at startup: {UserCount} user(s) on {Connection}.",
                    userCount,
                    EmptyUsersDetector.DescribeConnection(db));
            }
        }
        else
        {
            startupLogger.LogDebug(
                "Skipping empty-users startup check; provider is {Provider} (not Postgres).",
                db.Database.ProviderName);
        }
    }
    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
    {
        throw;
    }
    catch (Exception ex)
    {
        if (verifyLock is not null)
        {
            await verifyLock(cancellationToken);
        }

        // Only a diagnostic read may degrade, never a lost startup backend.
        startupLogger.LogWarning(ex, "Empty-users startup check failed; continuing.");
    }

    var jwtExpiryMinutes = int.TryParse(configuration["Jwt:ExpiryMinutes"], out var expiry) ? expiry : 1440;
    var graceWindowSeconds = int.TryParse(configuration["RefreshToken:GraceWindowSeconds"], out var grace) ? grace : 60;
    startupLogger.LogInformation(
        "JWT lifetime: {JwtExpiryMinutes} minutes. Refresh-token grace window: {GraceWindowSeconds} seconds.",
        jwtExpiryMinutes,
        graceWindowSeconds);
}

static string GetWritableAppDataRoot()
{
    var configuredRoot = Environment.GetEnvironmentVariable("SENTENCESTUDIO_APPDATA_ROOT");
    if (!string.IsNullOrWhiteSpace(configuredRoot))
    {
        return configuredRoot;
    }

    return string.Equals(Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER"), "true", StringComparison.OrdinalIgnoreCase)
        ? Path.GetTempPath()
        : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
}

// Marker types for ILogger<T> category names on top-level endpoint delegates.
internal sealed class PlansLog { }

// Enable WebApplicationFactory<Program> in integration tests
public partial class Program { }
