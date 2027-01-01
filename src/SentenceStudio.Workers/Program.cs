using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Azure.AI.OpenAI;
using Azure.Identity;
using OpenAI;
using SentenceStudio.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Services.LanguageSegmentation;
using SentenceStudio.Services.Vocabulary;
using SentenceStudio.Workers;
using SentenceStudio.Workers.Platform;
using SentenceStudio.Workers.Startup;

var builder = Host.CreateApplicationBuilder(args);
// AzureMonitor:Authentication=ManagedIdentity sends telemetry with this identity (#168).
builder.AddServiceDefaults("SentenceStudio.Workers", azureMonitorCredential: () => new Azure.Identity.DefaultAzureCredential());

// PostgreSQL requires UTC DateTimes — enable legacy mode for SQLite-era DateTime.Now values
AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);

// Database - Aspire-managed PostgreSQL
builder.AddNpgsqlDbContext<ApplicationDbContext>("sentencestudio", configureDbContextOptions: options =>
{
    // Nothing is saved for an account that was deleted meanwhile.
    options.AddInterceptors(new OwnerExistsInterceptor());
    WordPlaceLinkInterceptor.AddTo(options);
    options.ConfigureWarnings(w =>
        // code-rules: allow pending-model-changes (the legacy timestamp switch makes every DateTime column differ from the snapshot; ApplicationModelDriftTests checks every other change; issue 712)
        w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning));
});

// Platform abstractions. In Linux containers LocalApplicationData resolves under
// /app, which is read-only for the ACA runtime user.
var appDataDirectory = Path.Combine(GetWritableAppDataRoot(), "sentencestudio", "worker");
builder.Services.AddSingleton<IConnectivityService, WorkerConnectivityService>();
builder.Services.AddSingleton<IFileSystemService>(_ => new WorkerFileSystemService(appDataDirectory));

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

// OpenAI client. Chat -> Foundry uses keyless Entra auth (DefaultAzureCredential).
// AiService still reads Settings:OpenAIKey for the OpenAI audio (TTS) fallback client, so
// keep it optional and never make production Foundry deploys depend on an API key secret.
var openAiApiKey = builder.Configuration["AI:OpenAI:ApiKey"];
if (!string.IsNullOrWhiteSpace(openAiApiKey))
{
    builder.Configuration["Settings:OpenAIKey"] = openAiApiKey;
}
else if (string.IsNullOrWhiteSpace(builder.Configuration["Settings:OpenAIKey"]))
{
    builder.Configuration["Settings:OpenAIKey"] = "not-configured";
}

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

    // Default (fast) + keyed fast/reasoning chat clients via AzureOpenAIClient + Entra.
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

// StartAsync on this hosted service blocks both background jobs until the API migration
// owner responds with the expected contract and this process sees the migrated schema.
// Workers may also start independently of Aspire, so AppHost.WaitFor(api) is not enough.
var apiBaseUrl = builder.Configuration.GetValue<string>("ApiBaseUrl") ?? "https+http://api";
WorkerApiReadinessGate.RegisterClient(builder.Services, new Uri(apiBaseUrl));
builder.Services.AddScoped<IWorkerMigrationMetadata, EfWorkerMigrationMetadata>();
builder.Services.AddSingleton<WorkerStartupReadiness>();
builder.Services.AddSingleton<IWorkerStartupReadiness>(sp => sp.GetRequiredService<WorkerStartupReadiness>());
builder.Services.Configure<HostOptions>(options => options.ServicesStartConcurrently = false);
builder.Services.AddHostedService<WorkerStartupReadiness>(sp => sp.GetRequiredService<WorkerStartupReadiness>());

builder.Services.AddHostedService<Worker>();

// Opt-in part-of-speech backfill. Registered unconditionally because it is inert by default:
// VocabularyPartOfSpeechBackfillOptions arrives disabled with an empty allowlist, and both the
// worker and the service refuse to query in that state. Enabling it also requires naming the
// profiles to process — there is no all-tenant mode.
builder.Services.Configure<VocabularyPartOfSpeechBackfillOptions>(
    builder.Configuration.GetSection(VocabularyPartOfSpeechBackfillOptions.SectionName));
builder.Services.AddScoped<VocabularyPartOfSpeechBackfillService>();
builder.Services.AddHostedService<PartOfSpeechBackfillWorker>();

var host = builder.Build();
host.Run();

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
