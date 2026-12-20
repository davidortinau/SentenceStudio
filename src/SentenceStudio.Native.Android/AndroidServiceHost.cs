// The Release device build compiles no EF registration, so NativeAOT neither keeps nor warns on
// EF Core; the Debug device build keeps the EF preview fixture.
#if DEVICE_DATA && !DEBUG
#define DEVICE_ONLY
#endif
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using SentenceStudio.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Native;
using SentenceStudio.Native.Adapters;
using SentenceStudio.Services;
using SentenceStudio.Services.PlanGeneration;
using SentenceStudio.Services.Plans;
using SentenceStudio.Services.Progress;
using SentenceStudio.Shared.Models.DailyPlanGeneration;
using AndroidContext = global::Android.Content.Context;

namespace SentenceStudio.Native.Android;

internal sealed class AndroidServiceHost : IDisposable
{
    private readonly ServiceProvider _provider;
    private readonly string _databasePath;
    private readonly bool _preview;
    private readonly bool _deviceData;

    private AndroidServiceHost(ServiceProvider provider, string databasePath, bool preview, bool deviceData)
    {
        _provider = provider;
        _databasePath = databasePath;
        _preview = preview;
        _deviceData = deviceData;
        ShellLogger = provider.GetRequiredService<ILogger<AndroidSliceShell>>();
    }

    /// <summary>The shell's own log: logcat and the on-phone file (<see cref="AndroidAppLog"/>).</summary>
    public ILogger ShellLogger { get; }

    public IServiceScope CreateScope() => _provider.CreateScope();

    public static AndroidServiceHost Create(AndroidContext context) =>
        CreateCore(context, preview: false);

#if DEBUG
    public static AndroidServiceHost CreatePreview(AndroidContext context)
    {
        if (!IsIsolatedDebugPackage(context.PackageName))
            throw new InvalidOperationException("Preview is limited to the isolated Debug packages.");
        return CreateCore(context, preview: true);
    }

    // The developer's Debug app, and the copy a fix session builds for the shared phones
    // (scripts/session-android.sh), which must not replace the developer's.
    internal static bool IsIsolatedDebugPackage(string? packageName) =>
        packageName is "com.simplyprofound.sentencestudio.compose.debug"
            || IsSessionPackage(packageName);

    internal static bool IsSessionPackage(string? packageName) =>
        packageName == "com.simplyprofound.sentencestudio.compose.session";

    internal const int SessionAilohaPort = 9234;
#endif

    private static AndroidServiceHost CreateCore(AndroidContext context, bool preview)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context is not MainActivity activity)
            throw new ArgumentException("The Android service host requires MainActivity.",
                nameof(context));
        var apiUri = GetApiUri();
        var dataRoot = context.FilesDir?.AbsolutePath
            ?? throw new DirectoryNotFoundException("Android app-private storage is unavailable.");
#if !DEBUG
        AndroidReplacementGuard.RefuseLegacyDatabase(dataRoot);
#endif
        var databasePath = Path.Combine(dataRoot, preview
            ? "sentence-studio-debug-preview-word-owner.sqlite"
            : "sentence-studio-native.sqlite");

        var services = new ServiceCollection();
        services.AddLogging(logging =>
        {
            logging.AddProvider(new AndroidLogProvider());
            // The app's own file on the device, as on iOS (docs/native-app-log.md).
            AndroidAppLog.AddTo(logging, context);
            // Beside logcat, never in place of it: Warning and above, from a production
            // Release build only, without the learner's data (issue 630).
            AndroidTelemetry.AddTo(logging, context);
        });
        services.AddSingleton<IPreferencesService>(new AndroidPreferences(context, preview));
        if (!preview)
            services.AddSingleton<ISecureStorageService>(new AndroidSecureStorage(context));
        services.AddSingleton<IConnectivityService>(new AndroidConnectivity(context));
        services.AddSingleton<IFileSystemService>(new AndroidFiles(context));
        services.AddSingleton<DeviceUserScopeProvider>();
        services.AddSingleton<IUserScopeProvider>(sp =>
            sp.GetRequiredService<DeviceUserScopeProvider>());

#if DEVICE_ONLY
        const bool deviceData = true;
#elif DEVICE_DATA
        // The device data layer has no EF database; the Debug preview keeps its EF fixture.
        var deviceData = !preview;
#else
        var deviceData = false;
#endif
#if !DEVICE_ONLY
        // One database (and CoreSync store) per signed-in owner; the existing
        // file stays in place for the owner its rows prove.
        if (!deviceData)
        {
            services.AddNativeOwnerSqlite(sp => preview
                ? NativeOwnerStores.Fixed(databasePath,
                    sp.GetRequiredService<DeviceUserScopeProvider>(),
                    sp.GetRequiredService<ILogger<NativeOwnerStores>>())
                : new NativeOwnerStores(dataRoot, Path.GetFileName(databasePath),
                    sp.GetRequiredService<DeviceUserScopeProvider>(),
                    sp.GetRequiredService<ILogger<NativeOwnerStores>>(),
                    // Copies go to the no-backup folder so they don't count toward Auto Backup's 25 MB cap.
                    global::Android.App.Application.Context.NoBackupFilesDir?.AbsolutePath));
        }
#endif
        services.AddHttpClient("AuthClient", client =>
        {
            client.BaseAddress = apiUri;
            client.Timeout = TimeSpan.FromSeconds(15);
        });
        if (!preview)
        {
#if !DEVICE_ONLY
            if (!deviceData)
            {
                services.AddSyncServices(databasePath, apiUri, downloadOnlyProfile: true);
                services.AddSingleton<ISyncService, SyncService>();
            }
#endif
            services.AddOwnerBoundNativeAiGateway(apiUri);
            // Owner-bound sentence grading (Reasoning tier) for Translation and Writing.
            services.AddOwnerBoundNativeSentenceGateway(apiUri);
            services.AddOwnerBoundNativeSam(apiUri);
            services.AddOwnerBoundNativeReadingAudio(apiUri);
            services.AddOwnerBoundNativeSyncResend(apiUri);
            // Shadowing audio: the owner-bound /api/v1/speech/synthesize path.
            services.AddOwnerBoundNativeQuizSpeech(apiUri);
            services.AddOwnerBoundNativeYouTubeApi(apiUri);
        }

        services.AddTransient<IPlanDateContext>(_ =>
            new PlanDateContext(TimeZoneInfo.Local));
#if DEBUG
        if (preview)
        {
            services.AddSingleton<DebugPreviewPlanGenerator>();
            services.AddSingleton<IDeterministicPlanGenerator>(sp =>
                sp.GetRequiredService<DebugPreviewPlanGenerator>());
        }
        else
#endif
        {
            AndroidPlanServiceRegistrations.AddProduction(services);
        }
#if DEVICE_ONLY
        AndroidPlanServiceRegistrations.AddDeviceCommon(services);
#else
        AndroidPlanServiceRegistrations.AddCommon(services, efStores: !deviceData);
        services.AddScoped<UserActivityRepository>();
        services.AddScoped<StreamHistoryRepository>();
#endif
        // Conversation voice mode: microphone and speaker (offered only with an API origin).
        services.AddTransient<INativeVoiceAudio>(sp => new AndroidVoiceAudio(context,
            sp.GetRequiredService<ILogger<AndroidVoiceAudio>>()));
        services.AddTransient<INativeShadowingPlayer>(_ => new AndroidShadowingPlayer(
            Path.Combine(context.CacheDir?.AbsolutePath ?? dataRoot, "shadowing")));
#if !DEVICE_ONLY
        services.AddScoped<VocabularyLearningContextRepository>();
        // The device data layer registers its own IVocabularyProgressService.
        if (!deviceData)
        {
            services.AddScoped<VocabularyProgressService>();
            services.AddScoped<IVocabularyProgressService>(sp =>
                sp.GetRequiredService<VocabularyProgressService>());
        }
#endif
        services.AddSingleton<ProgressCacheService>();
        services.AddScoped<ILlmPlanGenerationService, UnavailableNativeLlmPlanGeneration>();
#if !DEVICE_ONLY
        services.AddScoped<IProgressService, ProgressService>();
#endif
        services.AddScoped<VocabQuizLaunchValidator>();
#if !DEVICE_ONLY
        services.AddScoped<ActivitySessionService>();
        services.AddScoped<IActivitySessionService>(sp =>
            sp.GetRequiredService<ActivitySessionService>());
#endif
        AndroidPlanServiceRegistrations.AddStudySettings(services, deviceData);
        services.AddScoped<IPostLoginRouter, PostLoginRouter>();
#if !DEVICE_ONLY
        services.AddSingleton<INativePlanCreation, NativePlanCreationAdapter>();
        services.AddSingleton<INativeQuizAttemptCommitter, NativeQuizAttemptCommitterAdapter>();
        // "Use in a sentence": the same owner-scoped receipt writer as iOS.
        services.AddSingleton<INativeQuizSentenceCommitter, NativeQuizSentenceAttemptCommitter>();
#endif
        services.AddScoped<INativeQuizChoices, NativeQuizChoicesAdapter>();
        services.AddScoped<INativeQuizEligibility, NativeQuizEligibilityAdapter>();
        services.AddSingleton<INativeQuizGrader, NativeQuizGraderAdapter>();
        services.AddSingleton<IAudioPlayerFactory>(new AndroidAudioPlayerFactory(activity));
#if DEVICE_ONLY
        services.AddSentenceStudioNativeSliceCore();
#else
        services.AddSentenceStudioNativeSlice();
#endif
        services.AddSentenceStudioNativeIdentityAuth();
        // Quiz audio: the source speech service with the learner's selected voice and
        // the owner's StreamHistory cache (as iOS). The isolated preview has no
        // account or API, so it plays only clips it already has.
        services.AddSingleton(sp => new AndroidQuizMedia(
            activity, apiUri,
            sp.GetRequiredService<DeviceUserScopeProvider>(),
            sp.GetRequiredService<IPreferencesService>(),
            sp.GetRequiredService<IConnectivityService>(),
            sp.GetRequiredService<IFileSystemService>(),
            sp.GetRequiredService<SpeechVoicePreferences>(),
            sp.GetRequiredService<IServiceScopeFactory>(),
            sp.GetRequiredService<ILoggerFactory>(),
            preview ? null : sp.GetRequiredService<IAuthService>(),
            preview ? null : sp.GetRequiredService<INativeQuizSpeechSource>(),
            sp.GetRequiredService<ILogger<AndroidQuizMedia>>()));
        services.Replace(ServiceDescriptor.Singleton<INativeQuizMedia>(sp =>
            sp.GetRequiredService<AndroidQuizMedia>()));
        if (!preview)
        {
#if DEVICE_ONLY
            services.AddSentenceStudioNativeQuizAdapters();
#else
            services.AddSentenceStudioNativeProductionAdapters();
            if (!deviceData)
                services.AddOwnerBoundNativeSyncReadiness();
#endif
            // The source GradeSentence template and Reasoning tier, through the
            // owner-bound sentence gateway registered above. Scoped because its
            // LearningResourceRepository is scoped in this head.
            services.Replace(ServiceDescriptor.Scoped<INativeQuizSentenceGrader,
                NativeQuizSentenceGrader>());
        }

        if (deviceData)
            AndroidDeviceDataRegistrations.AddDeviceData(services,
                Path.Combine(dataRoot, "device"), apiUri);

        var provider = services.BuildServiceProvider(
            new ServiceProviderOptions { ValidateScopes = true });
        AndroidTelemetry.WatchUnhandled(provider.GetRequiredService<ILogger<AndroidServiceHost>>());
        return new AndroidServiceHost(provider, databasePath, preview, deviceData);
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
#if DEBUG
        if (_preview)
        {
            var existingDatabase = File.Exists(_databasePath);
            using var scope = CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            if (!existingDatabase)
                await db.Database.EnsureCreatedAsync(cancellationToken);
            return;
        }
#endif
        // The device data layer migrates each owner's database when it is first opened.
        if (_deviceData)
            return;
#if !DEVICE_ONLY
        // GetMigrations reads the compiled model only; no owner database is opened here.
        await using var probe = new ApplicationDbContext(
            new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseSqlite($"Data Source={_databasePath};Pooling=False").Options);
        if (!probe.Database.GetMigrations().Any())
            throw new InvalidOperationException(
                "No Android SQLite migrations were discovered; native startup refused.");

        // Each owner database is copied and verified before pending migrations apply
        // when that owner signs in (NativeOwnerStores.ActivateAsync); if the copy fails,
        // nothing is migrated and sign-in fails closed.
#else
        await Task.CompletedTask;
#endif
    }

    internal sealed class UnavailableNativeLlmPlanGeneration : ILlmPlanGenerationService
    {
        public Task<DailyPlanResponse?> GeneratePlanAsync(CancellationToken ct = default) =>
            throw new NotSupportedException(
                "Native AI plan generation requires a configured API-backed shared client.");
    }

    public void Dispose() => _provider.Dispose();

    private static Uri GetApiUri()
    {
        var value = typeof(AndroidServiceHost).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .SingleOrDefault(attribute => attribute.Key == "SentenceStudioNativeApiUrl")?.Value;
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || uri.AbsolutePath != "/"
            || uri.UserInfo.Length != 0
            || uri.Query.Length != 0
            || uri.Fragment.Length != 0)
            throw new InvalidOperationException(
                "Native API URL must be an absolute root URL without credentials or query.");
#if DEBUG
        if (uri.Scheme is not ("http" or "https")
            || uri.Scheme == "http" && !AndroidDebugHttp.IsAllowedHost(uri.Host))
            throw new InvalidOperationException(
                "Debug HTTP must target the emulator's host alias or the phone's loopback (adb reverse).");
#else
        if (uri.Scheme != Uri.UriSchemeHttps)
            throw new InvalidOperationException("Native Release requires an HTTPS API URL.");
#endif
        return uri;
    }
}

internal sealed class AndroidLogProvider : ILoggerProvider
{
    public ILogger CreateLogger(string categoryName) => new AndroidLogger(categoryName);
    public void Dispose() { }

    private sealed class AndroidLogger(string category) : ILogger
    {
        public IDisposable BeginScope<TState>(TState state) where TState : notnull =>
            EmptyScope.Instance;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information
            && logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state,
            Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
                return;
            var message = $"{category}: {formatter(state, exception)}";
            if (exception is not null)
                message = $"{message} ({exception.GetType().Name}: {exception.Message})";
            if (logLevel >= LogLevel.Error)
                global::Android.Util.Log.Error("SentenceStudio.Native", message);
            else if (logLevel == LogLevel.Warning)
                global::Android.Util.Log.Warn("SentenceStudio.Native", message);
            else
                global::Android.Util.Log.Info("SentenceStudio.Native", message);
        }
    }

    private sealed class EmptyScope : IDisposable
    {
        public static EmptyScope Instance { get; } = new();
        public void Dispose() { }
    }
}
