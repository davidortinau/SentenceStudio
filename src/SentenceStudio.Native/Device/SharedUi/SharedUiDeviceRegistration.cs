using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using SentenceStudio.Data;
using SentenceStudio.DeviceData;
using SentenceStudio.Native.Device.Quiz;
using SentenceStudio.Native.Device.Stores;
using SentenceStudio.Services;
using SentenceStudio.Services.PlanGeneration;
using SentenceStudio.Services.Plans;

namespace SentenceStudio.Native.Device.SharedUi;

/// <summary>
/// The device data layer for a host that runs the shared Razor UI (the MAUI apps,
/// docs/maui-device-layer-plan.md): plain SQL on one database per learner under
/// <paramref name="root"/>, and the device sync against the API, in place of EF Core and CoreSync.
/// Call after <c>AddSentenceStudioCoreServices</c>, <c>AddAuthServices</c> and <c>AddApiClients</c>:
/// these replace their data registrations, and the EF ones are taken out so nothing on the device
/// can reach them.
/// </summary>
public static class SharedUiDeviceRegistration
{
    public static IServiceCollection AddSharedUiDeviceData(this IServiceCollection services, string root, Uri endpoint)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentNullException.ThrowIfNull(endpoint);
        RemoveEf(services);

        services.Replace(ServiceDescriptor.Singleton<ActiveProfileUserScope, ActiveProfileUserScope>());
        services.Replace(ServiceDescriptor.Singleton<IUserScopeProvider>(sp =>
            sp.GetRequiredService<ActiveProfileUserScope>()));
        services.Replace(ServiceDescriptor.Singleton(sp =>
            new DeviceDatabases(root, sp.GetRequiredService<ILoggerFactory>())));

        // The sync's status, which the shared pages' Sync now and sync notice read; the web has none.
        services.Replace(ServiceDescriptor.Singleton<DeviceSyncStatus, DeviceSyncStatus>());
        services.Replace(ServiceDescriptor.Singleton<ActiveProfileDeviceSync, ActiveProfileDeviceSync>());
        services.Replace(ServiceDescriptor.Singleton<ISyncService>(sp => sp.GetRequiredService<ActiveProfileDeviceSync>()));
        services.Replace(ServiceDescriptor.Singleton<IDevicePendingWrites>(sp =>
            sp.GetRequiredService<ActiveProfileDeviceSync>()));
        // Channels and video imports live on the server (as on the native heads).
#pragma warning disable EXTEXP0001 // RemoveAllResilienceHandlers, as AddApiClients uses it
        services.TryAddSingleton<SentenceStudio.Services.Plans.IPlanCopyProvider, SentenceStudio.Services.Plans.EnglishPlanCopyProvider>();
        services.AddHttpClient(ApiYouTubeLibrary.HttpClientName, client =>
        {
            client.BaseAddress = endpoint;
            client.Timeout = TimeSpan.FromSeconds(30);
        }).AddHttpMessageHandler<SentenceStudio.Services.AuthenticatedHttpMessageHandler>()
            // A retried POST would start a second import or add the channel twice.
            .RemoveAllResilienceHandlers();
#pragma warning restore EXTEXP0001
        services.Replace(ServiceDescriptor.Singleton<ApiYouTubeLibrary, ApiYouTubeLibrary>());
        services.Replace(ServiceDescriptor.Singleton<SentenceStudio.Services.IChannelMonitor>(sp => sp.GetRequiredService<ApiYouTubeLibrary>()));
        services.Replace(ServiceDescriptor.Singleton<SentenceStudio.Services.IVideoImportPipeline>(sp => sp.GetRequiredService<ApiYouTubeLibrary>()));
        services.AddHttpClient(ActiveProfileDeviceSync.HttpClientName, client =>
        {
            client.BaseAddress = endpoint;
            client.Timeout = TimeSpan.FromSeconds(60);
        });

        services.AddDeviceSliceStores();
        services.AddDevicePlanStores();
        services.AddDeviceQuizStores();
        services.AddDeviceAnswerStores();
        services.AddDeviceProfileStores();
        services.AddDeviceLibraryStores();
        services.AddDeviceActivityStores();
        // The native registration drops the shared video service; the shared page uses it, on the stores.
        services.TryAddSingleton<VideoWatchingService>();
        services.AddDeviceActivityTableStores();
        services.Replace(ServiceDescriptor.Singleton<SentenceStudio.Native.Device.Library.IDeviceLookupVocabularyWriter>(sp =>
            new SentenceStudio.Native.Device.Library.DeviceLookupVocabularyWriter(
                sp.GetRequiredService<SentenceStudio.Native.Device.Library.DeviceResourceStore>())));
        services.AddDeviceSharedPageStores();
        // The shared Study page's own reads and its Recent write, on the native Study screen's SQL.
        services.Replace(ServiceDescriptor.Transient<SentenceStudio.Data.Stores.IStudyDayStore,
            SentenceStudio.Native.Device.Study.DeviceStudyDayStore>());
        services.Replace(ServiceDescriptor.Singleton<SentenceStudio.Data.Stores.IVocabularyLearningContextStore,
            SentenceStudio.Native.Device.Progress.DeviceLearningContextStore>());
        services.Replace(ServiceDescriptor.Singleton<DeviceQuizQueries, DeviceQuizQueries>());
        services.Replace(ServiceDescriptor.Singleton<SentenceStudio.Data.Stores.IExampleSentenceStore, DeviceExampleSentenceStore>());
        services.Replace(ServiceDescriptor.Singleton<SentenceStudio.Data.Stores.IWordAssociationScoreStore>(sp =>
            sp.GetRequiredService<INativeWordAssociationScoreStore>()));
        services.Replace(ServiceDescriptor.Singleton<SentenceStudio.Data.Stores.IResourceStudySummaryStore>(sp =>
            sp.GetRequiredService<INativeResourceStudySummaries>()));
        services.Replace(ServiceDescriptor.Singleton(sp => new DeterministicPlanBuilder(
            sp.GetRequiredService<SentenceStudio.Data.Stores.IUserProfileStore>(),
            sp.GetRequiredService<SentenceStudio.Data.Stores.ILearningResourceStore>(),
            sp.GetRequiredService<SentenceStudio.Data.Stores.ISkillProfileStore>(),
            sp.GetRequiredService<SentenceStudio.Data.Stores.IVocabularyProgressStore>(),
            sp.GetRequiredService<IPlanBuildQueries>(), sp,
            sp.GetRequiredService<ILogger<DeterministicPlanBuilder>>())));
        return services;
    }

    /// <summary>The EF Core context and the repositories and services built on it.</summary>
    internal static readonly Type[] EfTypes =
    [
        typeof(ApplicationDbContext),
        typeof(SentenceStudio.Services.ChannelMonitorService),
        // EF-only services nothing on a device calls.
        typeof(SentenceStudio.Services.StorytellerService),
        typeof(SentenceStudio.Services.VocabularyFilterService),
        typeof(SentenceStudio.Services.SmartResourceService),
        typeof(SentenceStudio.Data.IConversationOwnerDataService),
        typeof(SentenceStudio.Services.VideoImportPipelineService),
        typeof(SentenceStudio.Services.EfContentImportCommitter),
        typeof(SentenceStudio.Data.Stores.EfTranscriptHarvestStore),
        typeof(SentenceStudio.Data.Stores.EfNumberDrillReadStore),
        typeof(SentenceStudio.Data.Stores.EfDataHealthProbe),
        typeof(Microsoft.EntityFrameworkCore.DbContextOptions<ApplicationDbContext>),
        typeof(Microsoft.EntityFrameworkCore.DbContextOptions),
        typeof(UserProfileRepository),
        typeof(LearningResourceRepository),
        typeof(SkillProfileRepository),
        typeof(UserActivityRepository),
        typeof(DiaryEntryRepository),
        typeof(StoryRepository),
        typeof(ConversationRepository),
        typeof(StreamHistoryRepository),
        typeof(VocabularyLookupRepository),
        typeof(VocabularyProgressRepository),
        typeof(VocabularyLearningContextRepository),
        typeof(ExampleSentenceRepository),
        typeof(VocabularyEncodingRepository),
        typeof(ScenarioRepository),
        typeof(SentenceStudio.Repositories.MinimalPairRepository),
        typeof(SentenceStudio.Repositories.MinimalPairSessionRepository),
        typeof(VocabularyProgressService),
        typeof(SentenceStudio.Services.Progress.ProgressService),
        typeof(SentenceStudio.Services.Progress.ResourceStudySummaryService),
        typeof(ActivitySessionService),
        typeof(SentenceStudio.Services.Numbers.NumberSessionService),
        typeof(SentenceStudio.Services.Numbers.NumberContentSeeder),
        typeof(SentenceStudio.Data.Stores.EfWordAssociationScoreStore),
    ];

    private static void RemoveEf(IServiceCollection services)
    {
        for (var i = services.Count - 1; i >= 0; i--)
        {
            var descriptor = services[i];
            if (EfTypes.Contains(descriptor.ServiceType)
                || (descriptor.ImplementationType is { } implementation && EfTypes.Contains(implementation)))
                services.RemoveAt(i);
        }
    }
}
