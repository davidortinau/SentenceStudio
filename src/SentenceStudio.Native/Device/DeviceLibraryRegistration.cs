using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using SentenceStudio.Data;
using SentenceStudio.DeviceData;
using SentenceStudio.Native.Device.Library;
using SentenceStudio.Native.Features.Import;
using SentenceStudio.Services;
using SentenceStudio.Services.Plans;
using SentenceStudio.Services.Progress;

namespace SentenceStudio.Native.Device;

public static class DeviceLibraryRegistration
{
    /// <summary>
    /// The Library (resources and vocabulary), lookups and import on the device data layer (docs/nativeaot-phase2-plan.md, batch B). Only batch B edits
    /// this file; the head calls it after the shared registrations, so what it adds replaces them.
    /// </summary>
    public static IServiceCollection AddDeviceLibraryStores(this IServiceCollection services)
    {
        services.RemoveAll<DeviceResourceStore>();
        services.AddSingleton(sp => new DeviceResourceStore(
            sp.GetRequiredService<DeviceDatabases>(), sp.GetRequiredService<IUserScopeProvider>(),
            sp.GetRequiredService<ILogger<DeviceResourceStore>>(), sp.GetService<IOwnerBoundNativeAiGateway>(),
            sp.GetService<ILoggerFactory>()));
        services.RemoveAll<INativeResourceStore>();
        services.AddSingleton<INativeResourceStore>(sp => sp.GetRequiredService<DeviceResourceStore>());

        // The example sentences a native activity saves (Translate's "Save to words") and the word
        // editor reads, on the device database: the shared registration of the MAUI heads, which the
        // native heads never call.
        services.TryAddSingleton<SentenceStudio.Native.Device.Quiz.DeviceQuizQueries>();
        services.RemoveAll<SentenceStudio.Data.Stores.IExampleSentenceStore>();
        services.AddSingleton<SentenceStudio.Data.Stores.IExampleSentenceStore,
            SentenceStudio.Native.Device.SharedUi.DeviceExampleSentenceStore>();

        // The lookup history on the device database: the Recent lookups screen and the activities
        // that record lookups.
        services.RemoveAll<INativeLookupStore>();
        services.AddSingleton<INativeLookupStore>(sp => new DeviceVocabularyLookupRepository(
            sp.GetRequiredService<DeviceDatabases>(), sp.GetRequiredService<IUserScopeProvider>(),
            new DeviceLookupVocabularyWriter(sp.GetRequiredService<DeviceResourceStore>()),
            sp.GetRequiredService<ILogger<SentenceStudio.Native.Device.Library.DeviceVocabularyLookupRepository>>()));

        services.RemoveAll<INativeResourceStudySummaries>();
        services.AddSingleton<INativeResourceStudySummaries>(sp => new DeviceResourceStudySummaryService(
            sp.GetRequiredService<DeviceDatabases>(), sp.GetRequiredService<IUserScopeProvider>(),
            sp.GetRequiredService<ILogger<DeviceResourceStudySummaryService>>()));

        // YouTube import's profile read and video resource write (one resource.create).
        services.RemoveAll<INativeYouTubeResources>();
        services.AddSingleton<INativeYouTubeResources>(sp => new DeviceYouTubeResources(
            sp.GetRequiredService<DeviceResourceStore>()));

        services.RemoveAll<INativeContentImport>();
        services.RemoveAll<DeviceContentImport>();
        services.AddSingleton(sp => new DeviceContentImport(sp,
            sp.GetRequiredService<DeviceDatabases>(), sp.GetRequiredService<IUserScopeProvider>(),
            sp.GetRequiredService<ILoggerFactory>(), sp.GetService<IOwnerBoundNativeAiGateway>()));
        services.AddSingleton<INativeContentImport>(sp => sp.GetRequiredService<DeviceContentImport>());
        services.RemoveAll<IContentImportCommitter>();
        services.AddSingleton<IContentImportCommitter, DeviceContentImportCommitter>();
        return services;
    }
}
