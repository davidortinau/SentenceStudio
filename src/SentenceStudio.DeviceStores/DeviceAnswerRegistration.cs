using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SentenceStudio.Native.Device.History;
using SentenceStudio.Native.Device.Progress;
using SentenceStudio.Services;

namespace SentenceStudio.Native.Device;

public static class DeviceAnswerRegistration
{
    /// <summary>
    /// The answer path every activity shares on the device data layer (docs/nativeaot-phase2-plan.md,
    /// batch 0): <see cref="IVocabularyProgressService"/> on device SQL and the history writer.
    /// Call after the head's own registrations: these replace them.
    /// </summary>
    public static IServiceCollection AddDeviceAnswerStores(this IServiceCollection services)
    {
        services.RemoveAll<IVocabularyProgressService>();
        services.AddSingleton<IVocabularyProgressService, DeviceVocabularyProgressService>();
        services.TryAddSingleton<DeviceHistoryWriter>();
        return services;
    }
}
