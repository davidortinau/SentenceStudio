using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Data.Stores;
using SentenceStudio.DeviceData;
using SentenceStudio.Native.Device.Stores;
using SentenceStudio.Services.Plans;

namespace SentenceStudio.Native.Device;

public static class DeviceStoreRegistration
{
    /// <summary>
    /// The device (plain SQL) implementations of the slice's four stores. The head registers
    /// <see cref="DeviceDatabases"/>, <see cref="IUserScopeProvider"/> and <see cref="IPlanDateContext"/>.
    /// </summary>
    public static IServiceCollection AddDeviceSliceStores(this IServiceCollection services)
    {
        services.AddSingleton<DeviceUserProfileStore>();
        services.AddSingleton<IUserProfileStore>(sp => sp.GetRequiredService<DeviceUserProfileStore>());
        services.AddSingleton<IUserProfileAppStore>(sp => sp.GetRequiredService<DeviceUserProfileStore>());
        services.AddSingleton<DeviceLearningResourceStore>();
        services.AddSingleton<ILearningResourceStore>(sp => sp.GetRequiredService<DeviceLearningResourceStore>());
        services.AddSingleton<ILearningResourceAppStore>(sp => sp.GetRequiredService<DeviceLearningResourceStore>());
        services.AddSingleton<ISkillProfileStore, DeviceSkillProfileStore>();
        services.AddSingleton<DeviceStreamHistoryStore>();
        services.AddSingleton<IStreamHistoryStore>(sp => sp.GetRequiredService<DeviceStreamHistoryStore>());
        services.AddSingleton<IStreamHistoryPageStore>(sp => sp.GetRequiredService<DeviceStreamHistoryStore>());
        services.AddSingleton<IVocabularyProgressStore>(sp => new DeviceVocabularyProgressStore(
            sp.GetRequiredService<DeviceDatabases>(), sp.GetRequiredService<IUserScopeProvider>(),
            () => sp.GetRequiredService<IPlanDateContext>(),
            sp.GetRequiredService<ILogger<DeviceVocabularyProgressStore>>()));
        services.AddSingleton<DeviceMountainWordStore>();
        services.AddSingleton<IMountainWordStore>(sp => sp.GetRequiredService<DeviceMountainWordStore>());
        services.AddSingleton<ITodaysMountainStore>(sp => sp.GetRequiredService<DeviceMountainWordStore>());
        services.AddSingleton<IMountainHistoryStore>(sp => sp.GetRequiredService<DeviceMountainWordStore>());
        services.AddSingleton<SentenceStudio.Services.Starting.IStartStore, DeviceStartStore>();
        services.AddSingleton<IDailyReviewStore, DailyReview.DeviceDailyReviewStore>();
        return services;
    }
}
