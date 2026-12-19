using Microsoft.Extensions.DependencyInjection;

namespace SentenceStudio.Native.Device;

public static class DeviceActivityRegistration
{
    /// <summary>
    /// The vocabulary-driven activities on the device data layer (docs/nativeaot-phase2-plan.md, batch C). Only batch C edits
    /// this file; the head calls it after the shared registrations, so what it adds replaces them.
    /// </summary>
    public static IServiceCollection AddDeviceActivityStores(this IServiceCollection services) => services;
}
