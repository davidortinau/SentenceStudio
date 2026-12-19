using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SentenceStudio.Native.Device.Activities;

namespace SentenceStudio.Native.Device;

public static class DeviceActivityRegistration
{
    /// <summary>
    /// The vocabulary-driven activities on the device data layer (docs/nativeaot-phase2-plan.md, batch C). Only batch C edits
    /// this file; the head calls it after the shared registrations, so what it adds replaces them.
    /// Their answers and progress go through batch 0's <see cref="DeviceAnswerRegistration"/>
    /// (<c>DeviceHistoryWriter</c>, <c>DeviceVocabularyProgressService</c>), which the head registers first.
    /// </summary>
    public static IServiceCollection AddDeviceActivityStores(this IServiceCollection services)
    {
        services.RemoveAll<INativeUserActivityWriter>();
        services.AddSingleton<INativeUserActivityWriter, DeviceUserActivityWriter>();
        services.RemoveAll<INativeActivityVocabulary>();
        services.AddSingleton<INativeActivityVocabulary, DeviceActivityVocabulary>();
        services.RemoveAll<INativeLookupRecorder>();
        services.AddSingleton<INativeLookupRecorder, DeviceLookupRecorder>();
        services.RemoveAll<INativeWordAssociationScoreStore>();
        services.AddSingleton<INativeWordAssociationScoreStore, DeviceWordAssociationScoreStore>();
        services.RemoveAll<INativeSceneImageRows>();
        services.AddSingleton<INativeSceneImageRows, DeviceSceneImageRows>();
        services.RemoveAll<INativeConversationScenarios>();
        services.AddSingleton<INativeConversationScenarios, DeviceConversationScenarios>();
        return services;
    }
}
