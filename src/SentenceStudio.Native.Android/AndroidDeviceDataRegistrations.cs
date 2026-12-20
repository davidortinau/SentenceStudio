using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Native.Device;

namespace SentenceStudio.Native.Android;

/// <summary>
/// The device data layer on Android: plain SQL on one database per owner and the device sync
/// protocol (docs/sync-contract.md), the same registrations as the iOS head's NativeServices.
/// Kept free of Android types so the composition is tested off the device.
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
