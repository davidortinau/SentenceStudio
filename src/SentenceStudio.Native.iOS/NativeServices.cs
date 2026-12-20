using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System.Reflection;
using SentenceStudio.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Native.Adapters;
using SentenceStudio.Native.Device;
using SentenceStudio.Native.iOS.Platform;
using SentenceStudio.Services;
using SentenceStudio.Services.PlanGeneration;
using SentenceStudio.Services.Plans;
using SentenceStudio.Services.Progress;
using SentenceStudio.Shared.Models.DailyPlanGeneration;
using SentenceStudio;

namespace SentenceStudio.Native.iOS;

public sealed class NativeServices : IDisposable
{
    private readonly ServiceProvider _provider;
    private readonly string _database;

    private NativeServices(ServiceProvider provider, string database)
    {
        _provider = provider;
        _database = database;
    }

    public IServiceProvider Provider => _provider;

    public static NativeServices Create()
    {
#if MACOS
        // macOS LocalApplicationData is the user's shared Application Support, not an app sandbox.
        var folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Foundation.NSBundle.MainBundle.BundleIdentifier ?? "SentenceStudio.Native.macOS");
#else
        var folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SentenceStudio.Native.iOS");
#endif
        Directory.CreateDirectory(folder);
        // EnsureCreated previews are not migratable; a new file keeps the old sandbox intact.
        var database = Path.Combine(folder,
            PreviewSchemaEnabled()
                ? (PreviewSurface() is "mc" or "mc-feedback" or "mc-back"
                    or "mc-resume" or "mc-details"
                    or "mc-style-feedback-correct" or "mc-style-feedback-wrong")
                    ? "sentencestudio.preview.mc.v3.sqlite"
                    : "sentencestudio.preview.v3.sqlite"
                : "sentencestudio.sqlite");
        var endpoint = NativeApiEndpoint.FromAssembly();

        var services = new ServiceCollection();
        // The console is what a simulator run shows; a phone discards it, so the app's log
        // is also kept in a file in the app's container (NativeAppLog).
        services.AddLogging(logging =>
        {
            logging.AddConsole().SetMinimumLevel(LogLevel.Information);
            NativeAppLog.AddTo(logging);
        });
        // One database (and CoreSync store) per signed-in owner; the existing
        // file stays in place for the owner its rows prove.
        var preview = PreviewSchemaEnabled();
#if !DEVICE_DATA
        services.AddNativeOwnerSqlite(sp => preview
            ? NativeOwnerStores.Fixed(database,
                sp.GetRequiredService<DeviceUserScopeProvider>(),
                sp.GetRequiredService<ILogger<NativeOwnerStores>>())
            : new NativeOwnerStores(folder, Path.GetFileName(database),
                sp.GetRequiredService<DeviceUserScopeProvider>(),
                sp.GetRequiredService<ILogger<NativeOwnerStores>>(),
                afterMigrate: context => context.EnableWalMode()));
#endif
        services.AddSingleton<IPreferencesService, NativePreferences>();
        services.AddSingleton<ISecureStorageService, NativeKeychain>();
        services.AddSingleton<IConnectivityService, NativeConnectivity>();
        services.AddSingleton<IFileSystemService, NativeFileSystem>();
        if (endpoint is null)
            services.AddSingleton<ISyncService, NoOpSyncService>();
        services.AddSingleton<DeviceUserScopeProvider>();
        services.AddSingleton<IUserScopeProvider>(sp =>
            sp.GetRequiredService<DeviceUserScopeProvider>());
        services.AddTransient<IPlanDateContext>(_ => new PlanDateContext(TimeZoneInfo.Local));
#if !DEVICE_DATA
        // The EF repositories and the services built on them. The device build registers none of
        // them, so NativeAOT compiles no EF Core (docs/nativeaot-phase5.md).
        services.AddSingleton<UserProfileRepository>();
        services.AddSingleton<LearningResourceRepository>();
        services.AddSingleton<SkillProfileRepository>();
        services.AddSingleton<UserActivityRepository>();
        services.AddSingleton<StreamHistoryRepository>();
        services.AddSingleton<VocabularyProgressRepository>();
        SentenceStudio.Data.Stores.EfStoreRegistration.AddEfStores(services, ServiceLifetime.Singleton);
        services.AddSingleton<VocabularyLearningContextRepository>();
        services.AddSingleton<VocabularyProgressService>();
        services.AddSingleton<IVocabularyProgressService>(sp =>
            sp.GetRequiredService<VocabularyProgressService>());
        services.AddSingleton<IProgressService, ProgressService>();
#endif
        services.AddSingleton<ProgressCacheService>();
#if DEVICE_DATA
        services.AddSingleton(sp => new DeterministicPlanBuilder(
            sp.GetRequiredService<SentenceStudio.Data.Stores.IUserProfileStore>(),
            sp.GetRequiredService<SentenceStudio.Data.Stores.ILearningResourceStore>(),
            sp.GetRequiredService<SentenceStudio.Data.Stores.ISkillProfileStore>(),
            sp.GetRequiredService<SentenceStudio.Data.Stores.IVocabularyProgressStore>(),
            sp.GetRequiredService<IPlanBuildQueries>(), sp,
            sp.GetRequiredService<ILogger<DeterministicPlanBuilder>>()));
#else
        services.AddSingleton<DeterministicPlanBuilder>();
#endif
        services.AddSingleton<IDeterministicPlanGenerator, DeterministicPlanGenerator>();
        services.AddSingleton<ILlmPlanGenerationService, UnavailableLegacyLlmPlan>();
        services.AddSingleton<IPostLoginRouter, PostLoginRouter>();
        services.AddSingleton<VocabQuizLaunchValidator>();
#if !DEVICE_DATA
        services.AddSingleton<ActivitySessionService>();
        services.AddSingleton<IActivitySessionService>(sp =>
            sp.GetRequiredService<ActivitySessionService>());
#endif
        services.AddSingleton<SpeechVoicePreferences>();
        services.AddSingleton<VocabularyQuizPreferences>();
        services.AddSingleton<DeviceStudySettings>();
#if !DEVICE_DATA
        services.AddSingleton<INativePlanCreation, NativePlanCreationAdapter>();
        services.AddSingleton<INativeQuizAttemptCommitter, NativeQuizAttemptCommitterAdapter>();
        services.AddSingleton<INativeQuizSentenceCommitter, NativeQuizSentenceAttemptCommitter>();
#endif
        services.AddSingleton<INativeQuizChoices, NativeQuizChoicesAdapter>();
        services.AddSingleton<INativeQuizEligibility, NativeQuizEligibilityAdapter>();
        services.AddSingleton<INativeQuizGrader, NativeQuizGraderAdapter>();
        services.AddSingleton<IAudioPlayerFactory, NativeAudioPlayerFactory>();
        services.AddSingleton<INativeQuizMedia>(sp =>
            new NativeQuizMedia(
                sp.GetRequiredService<DeviceUserScopeProvider>(),
                sp.GetRequiredService<IPreferencesService>(),
                sp.GetRequiredService<IConnectivityService>(),
                sp.GetRequiredService<IFileSystemService>(),
                sp.GetRequiredService<SpeechVoicePreferences>(),
                sp.GetRequiredService<SentenceStudio.Data.Stores.IStreamHistoryStore>(),
                sp.GetService<IAuthService>(),
                sp.GetService<INativeQuizSpeechSource>(),
                endpoint));

        if (endpoint is not null)
        {
#if !DEVICE_DATA
            services.AddSyncServices(database, endpoint, downloadOnlyProfile: true);
            services.AddSingleton<ISyncService, SyncService>();
#endif
            services.AddHttpClient("AuthClient", client =>
            {
                client.BaseAddress = endpoint;
                client.Timeout = TimeSpan.FromSeconds(15);
            });
#if DEVICE_DATA
            services.AddSingleton<INativeProfileBootstrap, DeviceProfileBootstrap>();
#else
            services.AddSingleton<NativeProfileBootstrap>();
            services.AddSingleton<INativeProfileBootstrap>(sp => sp.GetRequiredService<NativeProfileBootstrap>());
#endif
            services.AddSingleton<IdentityAuthService>(sp =>
                new IdentityAuthService(
                    sp.GetRequiredService<IHttpClientFactory>(),
                    sp.GetRequiredService<ISecureStorageService>(),
                    sp.GetRequiredService<IPreferencesService>(),
                    sp.GetRequiredService<ILogger<IdentityAuthService>>()));
            services.AddSingleton<IAuthService, NativeProfileAuthService>();
            services.AddOwnerBoundNativeAiGateway(endpoint);
            services.AddOwnerBoundNativeQuizSpeech(endpoint);
            services.AddOwnerBoundNativeReadingAudio(endpoint);
            services.AddOwnerBoundNativeSyncResend(endpoint);
            services.AddOwnerBoundNativeSentenceGrader(endpoint);
            services.AddOwnerBoundNativeSam(endpoint);
            services.AddOwnerBoundNativeYouTubeApi(endpoint);
        }

        services.AddTransient<INativeShadowingPlayer, NativeShadowingPlayer>();
        // Conversation voice mode: microphone and speaker (offered only with an API origin).
        services.AddTransient<INativeVoiceAudio, NativeVoiceAudio>();
#if DEVICE_DATA
        services.AddSentenceStudioNativeSliceCore();
        // Plain SQL on one database per owner, and the device sync protocol (docs/sync-contract.md).
        // Registered after the slice so these replace its EF registrations.
        var deviceRoot = Path.Combine(folder, "device");
        services.AddSingleton(sp => SentenceStudio.Native.Device.DeviceSyncRegistration.CreateDatabases(sp, deviceRoot));
        services.AddDeviceSliceStores();
        services.AddDeviceStudyStores();
        services.AddDevicePlanStores();
        services.AddDeviceQuizStores();
        services.AddDeviceAnswerStores();
        // Phase 2 batches (docs/nativeaot-phase2-plan.md), one registration file each.
        services.AddDeviceProfileStores();
        services.AddDeviceLibraryStores();
        services.AddDeviceActivityStores();
        services.AddDeviceActivityTableStores();
        if (endpoint is not null)
            services.AddDeviceSync(deviceRoot, endpoint);
#else
        services.AddSentenceStudioNativeSlice();
        if (endpoint is not null)
            services.AddOwnerBoundNativeSyncReadiness();
#endif
        var provider = services.BuildServiceProvider(validateScopes: true);
        NativeAppLog.WatchUnhandled(provider.GetRequiredService<ILogger<NativeServices>>());
        return new NativeServices(provider, database);
    }

    /// <summary>
    /// Owner databases migrate (with a verified backup) when their owner signs in;
    /// only the isolated Debug preview database is prepared at startup.
    /// </summary>
    public async Task InitializeDatabaseAsync(CancellationToken cancellationToken = default)
    {
#if DEVICE_DATA
        // The device database is created per owner at sign-in (DeviceDatabases); there is no EF
        // preview schema to prepare.
        await Task.CompletedTask;
#else
        if (!PreviewSchemaEnabled())
            return;
        using var scope = _provider.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        if (PreviewSchemaEnabled())
        {
            var marker = _database + ".preview-schema";
            if (File.Exists(_database) && !File.Exists(marker))
                throw new InvalidOperationException(
                    "Debug preview schema cannot adopt an existing unmarked database.");
            if (!File.Exists(_database))
            {
                if (!await context.Database.EnsureCreatedAsync(cancellationToken))
                    throw new InvalidOperationException(
                        "Debug preview schema did not create the isolated database.");
                File.WriteAllText(marker, "Debug-only EF EnsureCreated; not a migratable production database.");
            }
            _provider.GetRequiredService<ILogger<NativeServices>>().LogWarning(
                "Debug preview uses EF EnsureCreated on an isolated simulator sandbox; migrations are not verified.");
        }
        context.EnableWalMode();
#endif
    }

    private static bool PreviewSchemaEnabled()
    {
#if DEBUG
        return typeof(NativeServices).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .Any(attribute =>
                attribute.Key == "SentenceStudio.Native.PreviewSchema"
                && attribute.Value == "true");
#else
        return false;
#endif
    }

    private static string? PreviewSurface()
    {
#if DEBUG
        return typeof(NativeServices).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(attribute =>
                attribute.Key == "SentenceStudio.Native.PreviewSurface")?.Value;
#else
        return null;
#endif
    }

    public void Dispose() => _provider.Dispose();

    private sealed class UnavailableLegacyLlmPlan : ILlmPlanGenerationService
    {
        public Task<DailyPlanResponse?> GeneratePlanAsync(CancellationToken cancellationToken = default) =>
            throw new NotSupportedException(
                "The legacy AI plan generator is not registered in the native iOS risk slice.");
    }
}
