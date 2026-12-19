using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SentenceStudio.Native.Adapters;
using SentenceStudio.Native.Device.ActivityTables;
using SentenceStudio.Services.Numbers;

namespace SentenceStudio.Native.Device;

public static class DeviceActivityTablesRegistration
{
    /// <summary>
    /// The activities with tables of their own, quiz sentences and the Debug preview on the device
    /// data layer (docs/nativeaot-phase2-plan.md, batch D): Minimal Pairs, Diary, Number Drill and
    /// How Do You Say's history on device SQL, and the quiz's sentence questions. Shadowing needs
    /// nothing here: it reads the store interfaces. Only batch D edits this file; the head calls it
    /// after the shared registrations, so what it adds replaces them. Needs
    /// <see cref="SentenceStudio.DeviceData.DeviceDatabases"/>, the store interfaces' device
    /// implementations and <see cref="Device.DeviceAnswerRegistration"/> registered.
    /// </summary>
    public static IServiceCollection AddDeviceActivityTableStores(this IServiceCollection services)
    {
        services.RemoveAll<INativeMinimalPairStore>();
        services.AddTransient<INativeMinimalPairStore, DeviceMinimalPairStore>();
        services.TryAddSingleton<SentenceStudio.Native.Device.Stores.IDevicePendingWrites>(sp =>
            sp.GetRequiredService<NativePendingWrites>());
        services.RemoveAll<INativeDiaryStore>();
        services.AddTransient<INativeDiaryStore, DeviceDiaryStore>();
        services.RemoveAll<INativeNumberDrillData>();
        services.AddTransient<INativeNumberDrillData, DeviceNumberDrillData>();
        // One instance per drill: it keeps the drill's sessions in memory.
        services.RemoveAll<INumberSessionService>();
        services.AddScoped<INumberSessionService, DeviceNumberSessionService>();
        // The EF build's Number Drill services; nothing on the device reaches them, and none may.
        services.RemoveAll<NumberSessionService>();
        services.RemoveAll<NumberContentSeeder>();
        services.RemoveAll<INativeStreamHistoryLog>();
        services.AddTransient<INativeStreamHistoryLog, DeviceStreamHistoryLog>();

        // Sentence questions: the committer on device SQL, and the real grader when the head has the
        // owner-bound grading gateway (the quiz registration left stand-ins).
        services.RemoveAll<INativeQuizSentenceCommitter>();
        services.AddSingleton<INativeQuizSentenceCommitter, DeviceQuizSentenceCommitter>();
        if (services.Any(descriptor => descriptor.ServiceType == typeof(IOwnerBoundNativeSentenceGateway)))
        {
            services.RemoveAll<INativeQuizSentenceGrader>();
            services.AddSingleton<INativeQuizSentenceGrader, NativeQuizSentenceGrader>();
        }
        return services;
    }
}
