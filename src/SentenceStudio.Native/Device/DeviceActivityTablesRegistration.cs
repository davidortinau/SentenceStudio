using Microsoft.Extensions.DependencyInjection;

namespace SentenceStudio.Native.Device;

public static class DeviceActivityTablesRegistration
{
    /// <summary>
    /// The activities with tables of their own, quiz sentences and the Debug preview on the device data layer (docs/nativeaot-phase2-plan.md, batch D). Only batch D edits
    /// this file; the head calls it after the shared registrations, so what it adds replaces them.
    /// </summary>
    public static IServiceCollection AddDeviceActivityTableStores(this IServiceCollection services) => services;
}
