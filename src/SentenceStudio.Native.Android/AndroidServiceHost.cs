using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using SentenceStudio.Abstractions;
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

    private AndroidServiceHost(ServiceProvider provider)
    {
        _provider = provider;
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
        // .NET's handler, which sign-in and sync use (NativeConnections), does not know the device's proxy by itself.
        HttpClient.DefaultProxy = new AndroidSystemProxy();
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
        // The Debug preview keeps its fixture in a device root of its own, apart from any account's.
        var deviceRoot = Path.Combine(dataRoot, preview ? "device-debug-preview" : "device");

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

        services.AddHttpClient("AuthClient", client =>
        {
            client.BaseAddress = apiUri;
            client.Timeout = TimeSpan.FromSeconds(15);
        });
        if (!preview)
        {
            services.AddOwnerBoundNativeAiGateway(apiUri);
            // Owner-bound sentence grading (Reasoning tier) for Translation and Writing.
            services.AddOwnerBoundNativeSentenceGateway(apiUri);
            services.AddOwnerBoundNativeSam(apiUri);
            services.AddOwnerBoundNativeReadingAudio(apiUri);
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
        AndroidPlanServiceRegistrations.AddCommon(services);
        // Conversation voice mode: microphone and speaker (offered only with an API origin).
        services.AddTransient<INativeVoiceAudio>(sp => new AndroidVoiceAudio(context,
            sp.GetRequiredService<ILogger<AndroidVoiceAudio>>()));
        services.AddTransient<INativeShadowingPlayer>(_ => new AndroidShadowingPlayer(
            Path.Combine(context.CacheDir?.AbsolutePath ?? dataRoot, "shadowing")));
        services.AddSingleton<ProgressCacheService>();
        services.AddScoped<ILlmPlanGenerationService, UnavailableNativeLlmPlanGeneration>();
        services.AddScoped<VocabQuizLaunchValidator>();
        AndroidPlanServiceRegistrations.AddStudySettings(services);
        services.AddScoped<IPostLoginRouter, PostLoginRouter>();
        services.AddScoped<INativeQuizChoices, NativeQuizChoicesAdapter>();
        services.AddScoped<INativeQuizEligibility, NativeQuizEligibilityAdapter>();
        services.AddSingleton<INativeQuizGrader, NativeQuizGraderAdapter>();
        services.AddSingleton<IAudioPlayerFactory>(new AndroidAudioPlayerFactory(activity));
        services.AddSentenceStudioNativeSliceCore();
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
            services.AddSentenceStudioNativeQuizAdapters();
            // The source GradeSentence template and Reasoning tier, through the
            // owner-bound sentence gateway registered above.
            services.Replace(ServiceDescriptor.Scoped<INativeQuizSentenceGrader,
                NativeQuizSentenceGrader>());
        }

        AndroidDeviceDataRegistrations.AddDeviceData(services, deviceRoot, preview ? null : apiUri);

        var provider = services.BuildServiceProvider(
            new ServiceProviderOptions { ValidateScopes = true });
        AndroidTelemetry.WatchUnhandled(provider.GetRequiredService<ILogger<AndroidServiceHost>>());
        return new AndroidServiceHost(provider);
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
