using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using SentenceStudio.Data;
using SentenceStudio.DeviceData;
using SentenceStudio.Native.Device.Library;
using SentenceStudio.Native.Features.Import;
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
            sp.GetRequiredService<ILogger<DeviceResourceStore>>(), sp.GetService<IOwnerBoundNativeAiGateway>()));
        services.RemoveAll<INativeResourceStore>();
        services.AddSingleton<INativeResourceStore>(sp => sp.GetRequiredService<DeviceResourceStore>());

        // The shared lookup repository's own surface, on the device database: the Recent lookups screen and
        // the activities that record lookups call it unchanged.
        services.RemoveAll<VocabularyLookupRepository>();
        services.AddSingleton<VocabularyLookupRepository>(sp => new DeviceVocabularyLookupRepository(
            sp.GetRequiredService<DeviceDatabases>(), sp.GetRequiredService<IUserScopeProvider>(),
            sp.GetRequiredService<DeviceResourceStore>(), sp.GetRequiredService<ILogger<VocabularyLookupRepository>>()));

        services.RemoveAll<ResourceStudySummaryService>();
        services.AddSingleton<ResourceStudySummaryService>(sp => new DeviceResourceStudySummaryService(
            sp.GetRequiredService<DeviceDatabases>(), sp.GetRequiredService<IUserScopeProvider>(), sp,
            sp.GetRequiredService<ILogger<ResourceStudySummaryService>>()));

        services.RemoveAll<INativeContentImport>();
        services.AddSingleton<INativeContentImport>(sp => new DeviceContentImport(sp,
            sp.GetRequiredService<DeviceDatabases>(), sp.GetRequiredService<IUserScopeProvider>(),
            sp.GetRequiredService<ILoggerFactory>(), sp.GetService<IOwnerBoundNativeAiGateway>()));
        return services;
    }
}
