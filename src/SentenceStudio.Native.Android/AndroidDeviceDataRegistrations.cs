using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Native.Device;

namespace SentenceStudio.Native.Android;

/// <summary>
/// The device data layer on Android (-p:NativeDataLayer=Device): plain SQL on one database per
/// owner and the device sync protocol (docs/sync-contract.md), the same registrations as the iOS
/// head's NativeServices. Registered after the slice and the production adapters, so these replace
/// their EF registrations. Kept free of Android types so the composition is tested off the device.
/// </summary>
internal static class AndroidDeviceDataRegistrations
{
    internal static void AddDeviceData(IServiceCollection services, string deviceRoot, Uri? apiUri)
    {
        services.AddSingleton(sp => DeviceSyncRegistration.CreateDatabases(sp, deviceRoot));
        services.AddDeviceSliceStores();
        services.AddDeviceStudyStores();
        services.AddDevicePlanStores();
        services.AddDeviceQuizStores();
        services.AddDeviceAnswerStores();
        services.AddDeviceProfileStores();
        services.AddDeviceLibraryStores();
        services.AddDeviceActivityStores();
        services.AddDeviceActivityTableStores();
        if (apiUri is not null)
            services.AddDeviceSync(deviceRoot, apiUri);
    }
}
