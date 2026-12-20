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
        // Lookups: the shared forwarder to the device lookup repository batch B registers in place of
        // the EF one (DeviceLibraryRegistration), so there is one device lookup writer.
        services.RemoveAll<INativeLookupRecorder>();
        services.AddTransient<INativeLookupRecorder, RepositoryLookupRecorder>();
        services.RemoveAll<INativeWordAssociationScoreStore>();
        services.AddSingleton<INativeWordAssociationScoreStore, DeviceWordAssociationScoreStore>();
        services.RemoveAll<INativeSceneImageRows>();
        services.AddSingleton<INativeSceneImageRows, DeviceSceneImageRows>();
        services.RemoveAll<INativeConversationScenarios>();
        services.AddSingleton<INativeConversationScenarios, DeviceConversationScenarios>();
        // Conversation saves its transcript and reads its history through the shared store.
        services.RemoveAll<SentenceStudio.Data.Stores.IConversationStore>();
        services.AddSingleton<SentenceStudio.Data.Stores.IConversationStore, DeviceConversationStore>();
        // The EF build's video service; the device uses only its static video-ID parser.
        services.RemoveAll<SentenceStudio.Services.VideoWatchingService>();
        return services;
    }
}
