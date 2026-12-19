using Microsoft.Extensions.DependencyInjection;

namespace SentenceStudio.Native.Device;

public static class DeviceProfileRegistration
{
    /// <summary>
    /// Profile, settings, skills, the activity log and library counts on the device data layer (docs/nativeaot-phase2-plan.md, batch A). Only batch A edits
    /// this file; the head calls it after the shared registrations, so what it adds replaces them.
    /// </summary>
    public static IServiceCollection AddDeviceProfileStores(this IServiceCollection services) => services;
}
