using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SentenceStudio.Native.Device.Quiz;
using SentenceStudio.Services;
using SentenceStudio.Services.Progress;

namespace SentenceStudio.Native.Device;

public static class DeviceQuizRegistration
{
    /// <summary>
    /// The vocabulary quiz on the device data layer: its attempt committer, its plan-row and
    /// sample-sentence reads, activity sessions and the plan-item members of
    /// <see cref="IProgressService"/>. Call after the head's own registrations: these replace
    /// them. Needs <see cref="SentenceStudio.DeviceData.DeviceDatabases"/> and the store
    /// interfaces' device implementations registered.
    /// </summary>
    public static IServiceCollection AddDeviceQuizStores(this IServiceCollection services)
    {
        services.RemoveAll<INativeQuizAttemptCommitter>();
        services.AddSingleton<INativeQuizAttemptCommitter, DeviceQuizAttemptCommitter>();
        services.RemoveAll<INativeQuizQueries>();
        // The EF build's sentence repository; the device quiz queries read sentences themselves.
        services.RemoveAll<SentenceStudio.Data.ExampleSentenceRepository>();
        services.AddSingleton<INativeQuizQueries, DeviceQuizQueries>();
        services.RemoveAll<IActivitySessionService>();
        services.AddSingleton<IActivitySessionService, Study.DeviceActivitySessionService>();
        // Sentence questions still grade and commit through EF (docs/nativeaot-phase0.md, open gaps).
        services.RemoveAll<INativeQuizSentenceGrader>();
        services.AddSingleton<INativeQuizSentenceGrader, UnavailableNativeQuizSentenceGrader>();
        services.RemoveAll<INativeQuizSentenceCommitter>();
        services.AddSingleton<INativeQuizSentenceCommitter, UnavailableNativeQuizSentenceCommitter>();
        services.RemoveAll<INativeQuizLearnerWrites>();
        services.AddSingleton<INativeQuizLearnerWrites, DeviceQuizLearnerWrites>();
        services.RemoveAll<IProgressService>();
        services.AddSingleton<IProgressService, DeviceProgressService>();
        return services;
    }
}
