using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Data.Stores;
using SentenceStudio.DeviceData;
using SentenceStudio.Native.Device.Profile;
using SentenceStudio.Native.Device.Stores;
using SentenceStudio.Native.Features.ActivityLog;
using SentenceStudio.Services.Plans;

namespace SentenceStudio.Native.Device;

public static class DeviceProfileRegistration
{
    /// <summary>
    /// Profile, settings, skills, the activity log and library counts on the device data layer (docs/nativeaot-phase2-plan.md, batch A). Only batch A edits
    /// this file; the head calls it after the shared registrations, so what it adds replaces them.
    /// </summary>
    public static IServiceCollection AddDeviceProfileStores(this IServiceCollection services)
    {
        // The profile and skill stores the slice registered also answer the write interfaces.
        services.AddSingleton<IUserProfileWriteStore>(sp => sp.GetRequiredService<DeviceUserProfileStore>());
        services.AddSingleton<ISkillProfileEditStore>(sp => new DeviceSkillProfileStore(
            sp.GetRequiredService<DeviceDatabases>(), sp.GetRequiredService<IUserScopeProvider>(),
            sp.GetRequiredService<ILogger<DeviceSkillProfileStore>>()));
        services.AddSingleton<DeviceProfileReads>();
        services.AddSingleton<ILibraryCountSource>(sp => sp.GetRequiredService<DeviceProfileReads>());
        services.AddSingleton<IActivityLogSource>(sp => sp.GetRequiredService<DeviceProfileReads>());
        return services;
    }
}
