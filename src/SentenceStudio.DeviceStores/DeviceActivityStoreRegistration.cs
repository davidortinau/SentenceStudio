using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SentenceStudio.Data.Stores;
using SentenceStudio.Native.Device.ActivityTables;

namespace SentenceStudio.Native.Device;

/// <summary>
/// The device implementations of the activity stores the shared pages use (diary, minimal pairs,
/// lookups, history and the rest), for a host on the device data layer. Needs
/// <see cref="SentenceStudio.DeviceData.DeviceDatabases"/>, the user scope and
/// <see cref="Stores.IDevicePendingWrites"/> registered.
/// </summary>
public static class DeviceActivityStoreRegistration
{
    public static IServiceCollection AddDeviceSharedPageStores(this IServiceCollection services)
    {
        services.RemoveAll<IDiaryEntryStore>();
        services.AddTransient<IDiaryEntryStore, DeviceDiaryStore>();
        services.RemoveAll<IMinimalPairStore>();
        services.RemoveAll<IMinimalPairSessionStore>();
        services.AddTransient<DeviceMinimalPairStore>();
        services.AddTransient<IMinimalPairStore>(sp => sp.GetRequiredService<DeviceMinimalPairStore>());
        services.AddTransient<IMinimalPairSessionStore>(sp => sp.GetRequiredService<DeviceMinimalPairStore>());
        services.RemoveAll<IUserActivityStore>();
        services.AddSingleton<IUserActivityStore, Activities.DeviceUserActivityWriter>();
        services.RemoveAll<ISceneImageStore>();
        services.AddSingleton<ISceneImageStore, Activities.DeviceSceneImageRows>();
        services.RemoveAll<IScenarioStore>();
        services.AddSingleton<IScenarioStore, Activities.DeviceScenarioStore>();
        services.RemoveAll<INumberDrillReadStore>();
        services.AddSingleton<INumberDrillReadStore, Activities.DeviceNumberDrillReadStore>();
        services.RemoveAll<ITranscriptHarvestStore>();
        services.AddSingleton<ITranscriptHarvestStore, Activities.DeviceTranscriptHarvestStore>();
        services.RemoveAll<IDataHealthProbe>();
        services.AddSingleton<IDataHealthProbe, Activities.DeviceDataHealthProbe>();
        services.RemoveAll<IConversationStore>();
        services.AddSingleton<IConversationStore, Activities.DeviceConversationStore>();
        // The lookup history; the host registers the resource write it adds words with.
        services.RemoveAll<IVocabularyLookupStore>();
        services.AddSingleton<IVocabularyLookupStore>(sp => new Library.DeviceVocabularyLookupRepository(
            sp.GetRequiredService<SentenceStudio.DeviceData.DeviceDatabases>(),
            sp.GetRequiredService<SentenceStudio.Services.Plans.IUserScopeProvider>(),
            sp.GetRequiredService<Library.IDeviceLookupVocabularyWriter>(),
            sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<SentenceStudio.Native.Device.Library.DeviceVocabularyLookupRepository>>()));
        return services;
    }
}
