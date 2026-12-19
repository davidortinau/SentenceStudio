using Microsoft.Extensions.DependencyInjection;

namespace SentenceStudio.Native.Device;

public static class DeviceLibraryRegistration
{
    /// <summary>
    /// The Library (resources and vocabulary), lookups and import on the device data layer (docs/nativeaot-phase2-plan.md, batch B). Only batch B edits
    /// this file; the head calls it after the shared registrations, so what it adds replaces them.
    /// </summary>
    public static IServiceCollection AddDeviceLibraryStores(this IServiceCollection services) => services;
}
