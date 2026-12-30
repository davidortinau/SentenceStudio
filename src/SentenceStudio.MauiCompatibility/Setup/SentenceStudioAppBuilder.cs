using CommunityToolkit.Maui;
using CommunityToolkit.Maui.Storage;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Logging;
using OpenAI;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;
using SentenceStudio.Abstractions;
using SentenceStudio.Services;
using SentenceStudio.Services.Theme;
using SentenceStudio.Native.Device.SharedUi;

namespace SentenceStudio;

public static class SentenceStudioAppBuilder
{
    /// <summary>The device databases' folder under the app's data directory.</summary>
    public const string DeviceDataFolder = "device";

    public static MauiAppBuilder UseSentenceStudioApp(this MauiAppBuilder builder)
    {
        builder
            .ConfigureFonts(fonts =>
            {
                fonts.AddFont("Segoe-Ui-Bold.ttf", "SegoeBold");
                fonts.AddFont("Segoe-Ui-Regular.ttf", "SegoeRegular");
                fonts.AddFont("Segoe-Ui-Semibold.ttf", "SegoeSemibold");
                fonts.AddFont("Segoe-Ui-Semilight.ttf", "SegoeSemilight");
                fonts.AddFont("bm_yeonsung.ttf", "Yeonsung");
                fonts.AddFont("fa_solid.ttf", "FontAwesome");
                fonts.AddFont("FluentSystemIcons-Regular.ttf", "FluentUI");
                fonts.AddFont("Manrope-Regular.ttf", "Manrope");
                fonts.AddFont("Manrope-SemiBold.ttf", "ManropeSemibold");
                fonts.AddFont("MaterialSymbols.ttf", MaterialSymbolsFont.FontFamily);
            });

        RegisterServices(builder.Services);

        var settings = builder.Configuration.GetSection("Settings").Get<Settings>() ?? new Settings();

        var openAiApiKey = (DeviceInfo.Idiom == DeviceIdiom.Desktop)
            ? Environment.GetEnvironmentVariable("AI__OpenAI__ApiKey")!
            : settings.OpenAIKey ?? "not-configured";

        // Resilient HttpClient for OpenAI — MAUI doesn't call AddServiceDefaults so
        // we add explicit Polly resilience (429/5xx retry, circuit breaker, timeout).
        builder.Services.AddHttpClient("openai")
            .AddStandardResilienceHandler(options =>
            {
                options.AttemptTimeout.Timeout = TimeSpan.FromSeconds(120);
                options.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(300);
                options.CircuitBreaker.SamplingDuration = TimeSpan.FromSeconds(300);
            });

        // Default (fast) + keyed fast/reasoning chat clients, all pointed at the configured
        // (Foundry) endpoint. See AiClientRegistration / AiTier.
        builder.Services.AddTieredChatClients(builder.Configuration, openAiApiKey);

        // Speech and voice lists go through the API (/api/v1/speech/*) with the learner's token
        // (AddApiClients below), so the app carries no ElevenLabs key.

        var apiBaseUri = new Uri("https+http://api");

        // Auth services — pass resolved API URI so AuthClient always has a BaseAddress
        builder.Services.AddAuthServices(builder.Configuration, apiBaseUri);

        builder.Services.AddApiClients(apiBaseUri);

        // Data: one SQLite database per signed-in learner under AppData/device, written through
        // the device stores and synced by sync v2 with the API (docs/maui-device-layer-plan.md).
        // The old EF database file (Constants.DatabaseFilename) is left where it is, unread.
        builder.Services.AddSharedUiDeviceData(
            Path.Combine(FileSystem.AppDataDirectory, DeviceDataFolder), apiBaseUri);

        // Apply saved DisplayLanguage from UserProfile at MAUI launch (client only — single-user process).
        builder.Services.AddSingleton<IMauiInitializeService, LocalizationInitializer>();

        return builder;
    }

    // Gate the UnhandledException subscription so hot-reload / re-init cannot double-wire
    // the handler. Interlocked.Exchange makes this safe even if two init paths race.
    private static int _unhandledExceptionWired;

    public static MauiApp InitializeApp(MauiApp app)
    {
        var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("MauiProgram");
        logger.LogDebug("MauiApp built successfully");

        // Wire unhandled-exception capture → OTel log pipeline (→ Azure Monitor in Release).
        // MauiExceptions normalizes iOS/MacCatalyst/Android/Windows/Desktop platform handlers into a single
        // event; we attach ONE subscriber here. Best-effort ForceFlush on the three OTel providers so
        // the crash record has a chance to reach the exporter before the process dies.
        if (Interlocked.Exchange(ref _unhandledExceptionWired, 1) == 0)
        {
            var crashLogger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("SentenceStudio.UnhandledException");
            var loggerProvider = app.Services.GetService<LoggerProvider>();
            var tracerProvider = app.Services.GetService<TracerProvider>();
            var meterProvider = app.Services.GetService<MeterProvider>();
            MauiExceptions.UnhandledException += (sender, args) =>
            {
                try
                {
                    var ex = args.ExceptionObject as Exception;
                    crashLogger.LogCritical(ex, "Unhandled exception (isTerminating={IsTerminating})", args.IsTerminating);

                    // Parallel flush bounded by a shared ~3s deadline. Serial 3s+3s+3s risked a 9s
                    // worst case that exceeds the iOS watchdog (~5-10s) on a crash path. Each
                    // provider gets 2.5s of its own (hard ceiling), then the WaitAll caps the
                    // total wall time at 3s regardless. All exceptions swallowed — exception-in-
                    // handler is worse than missed telemetry.
                    // code-rules: allow empty-catch begin (the last-chance crash handler: a failure here must not hide the crash)
                    var flushTasks = new[]
                    {
                        Task.Run(() => { try { loggerProvider?.ForceFlush(2500); } catch { } }),
                        Task.Run(() => { try { tracerProvider?.ForceFlush(2500); } catch { } }),
                        Task.Run(() => { try { meterProvider?.ForceFlush(2500); } catch { } }),
                    };
                    try { Task.WaitAll(flushTasks, TimeSpan.FromMilliseconds(3000)); } catch { }
                }
                catch
                {
                    // Never throw from the last-chance handler.
                }
                // code-rules: allow empty-catch end
            };
        }

        // CRITICAL: Initialize database schema SYNCHRONOUSLY before app starts
        logger.LogDebug("CHECKPOINT 1: About to get ISyncService");

        SentenceStudio.Services.ISyncService syncService;
        try
        {
            syncService = app.Services.GetRequiredService<SentenceStudio.Services.ISyncService>();
            logger.LogDebug("CHECKPOINT 2: Got ISyncService successfully");

            logger.LogDebug("CHECKPOINT 3: Starting InitializeDatabaseAsync with Wait()");
            Task.Run(async () => await syncService.InitializeDatabaseAsync()).Wait();
            logger.LogDebug("CHECKPOINT 4: Database initialization complete");
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "FATAL ERROR in database initialization");
            throw;
        }

        // Restore the session, then sync: the sync needs the signed-in state the restore sets
        // (the first pull, and the writes queued in the last session). Not awaited: startup goes on.
        Task.Run(async () =>
        {
            try
            {
                var authService = app.Services.GetRequiredService<IAuthService>();
                logger.LogDebug("Pre-loading auth token cache at startup");
                await authService.SignInAsync(); // Silent restore
                logger.LogDebug("Auth token cache pre-load complete");
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Auth token cache pre-load failed — non-fatal");
            }

            try
            {
                await syncService.TriggerSyncAsync();
                logger.LogInformation("[DeviceSync] Startup sync finished");
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "[DeviceSync] Startup sync failed");
            }
        });

        Connectivity.Current.ConnectivityChanged += (s, e) =>
        {
            if (e.NetworkAccess == NetworkAccess.Internet)
            {
                Task.Run(async () =>
                {
                    try
                    {
                        var connectivitySyncService = app.Services.GetRequiredService<SentenceStudio.Services.ISyncService>();
                        await connectivitySyncService.TriggerSyncAsync();
                        logger.LogInformation("[DeviceSync] Connectivity sync finished");
                    }
                    catch (Exception ex)
                    {
                        logger.LogWarning(ex, "[DeviceSync] Sync on connectivity failed");
                    }
                });
            }
        };

        return app;
    }

    private static void RegisterServices(IServiceCollection services)
    {
        // Platform-specific abstractions (MAUI implementations)
        services.AddSingleton<IFileSystemService, MauiFileSystemService>();
        services.AddSingleton<IPreferencesService, MauiPreferencesService>();
        services.AddSingleton<ISecureStorageService, MauiSecureStorageService>();
        services.AddSingleton<IFilePickerService, MauiFilePickerService>();
        services.AddSingleton<IAudioPlaybackService, MauiAudioPlaybackService>();
        services.AddSingleton<IAudioPlayerFactory, MauiAudioPlayerFactory>();
        services.AddTransient<IVoiceRecorder, MauiVoiceRecorder>();
        services.AddSingleton<IConnectivityService, MauiConnectivityService>();
        // Unhandled JavaScript errors in the Blazor WebView go to the logs and App Insights (#169).
        services.AddSingleton<IWebViewErrorSink, LoggingWebViewErrorSink>();

        // Shared core services
        services.AddSentenceStudioCoreServices();

        // Appearance state, device-scoped: one theme/mode/text-size tuple per installation, kept in
        // platform preferences. Singleton is correct on MAUI because the process is the device.
        services.AddDeviceThemePresentation();

        // MAUI-only services
        services.AddSingleton<ISpeechToText>(SpeechToText.Default);
        services.AddSingleton<IFileSaver>(FileSaver.Default);
        
        // Release notes service (reads from embedded resources in Shared assembly)
        services.AddSingleton<ReleaseNotesService>();

        // Version check service — calls API to detect available updates (mobile only)
        services.AddHttpClient<VersionCheckService>(client =>
        {
            client.BaseAddress = new Uri("https+http://api");
        })
        .AddHttpMessageHandler<SentenceStudio.Services.Observability.ApiActivityHandler>();
    }
}
