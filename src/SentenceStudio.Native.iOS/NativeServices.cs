using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System.Reflection;
using SentenceStudio.Abstractions;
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

    private NativeServices(ServiceProvider provider) => _provider = provider;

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
        var endpoint = NativeApiEndpoint.FromAssembly();

        var services = new ServiceCollection();
        // The console is what a simulator run shows; a phone discards it, so the app's log
        // is also kept in a file in the app's container (NativeAppLog).
        services.AddLogging(logging =>
        {
            logging.AddConsole().SetMinimumLevel(LogLevel.Information);
            NativeAppLog.AddTo(logging);
        });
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
        services.AddSingleton<ProgressCacheService>();
        services.AddSingleton(sp => new DeterministicPlanBuilder(
            sp.GetRequiredService<SentenceStudio.Data.Stores.IUserProfileStore>(),
            sp.GetRequiredService<SentenceStudio.Data.Stores.ILearningResourceStore>(),
            sp.GetRequiredService<SentenceStudio.Data.Stores.ISkillProfileStore>(),
            sp.GetRequiredService<SentenceStudio.Data.Stores.IVocabularyProgressStore>(),
            sp.GetRequiredService<IPlanBuildQueries>(), sp,
            sp.GetRequiredService<ILogger<DeterministicPlanBuilder>>()));
        services.AddSingleton<IDeterministicPlanGenerator, DeterministicPlanGenerator>();
        services.AddSingleton<ILlmPlanGenerationService, UnavailableLegacyLlmPlan>();
        services.AddSingleton<IPostLoginRouter, PostLoginRouter>();
        services.AddSingleton<VocabQuizLaunchValidator>();
        services.AddSingleton<SpeechVoicePreferences>();
        services.AddSingleton<VocabularyQuizPreferences>();
        services.AddSingleton<DeviceStudySettings>();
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
            services.AddHttpClient("AuthClient", client =>
            {
                client.BaseAddress = endpoint;
                client.Timeout = TimeSpan.FromSeconds(15);
            });
            services.AddSingleton<INativeProfileBootstrap, DeviceProfileBootstrap>();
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
        services.AddSentenceStudioNativeSliceCore();
        // Plain SQL on one database per owner, and the device sync protocol (docs/sync-contract.md).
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
        var provider = services.BuildServiceProvider(validateScopes: true);
        NativeAppLog.WatchUnhandled(provider.GetRequiredService<ILogger<NativeServices>>());
        return new NativeServices(provider);
    }

    public void Dispose() => _provider.Dispose();

    private sealed class UnavailableLegacyLlmPlan : ILlmPlanGenerationService
    {
        public Task<DailyPlanResponse?> GeneratePlanAsync(CancellationToken cancellationToken = default) =>
            throw new NotSupportedException(
                "The legacy AI plan generator is not registered in the native iOS risk slice.");
    }
}
