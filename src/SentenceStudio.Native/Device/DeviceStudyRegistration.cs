using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SentenceStudio.Native.Device.Study;
using SentenceStudio.Services;

namespace SentenceStudio.Native.Device;

public static class DeviceStudyRegistration
{
    /// <summary>
    /// The Study screen's queries and the activity sessions on the device database
    /// (<c>DeviceDatabases</c> must be registered). Replaces the EF registrations whichever of the
    /// two is added first.
    /// </summary>
    public static IServiceCollection AddDeviceStudyStores(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.Replace(ServiceDescriptor.Transient<INativeStudyQueries, DeviceNativeStudyQueries>());
        services.Replace(ServiceDescriptor.Singleton<IActivitySessionService, DeviceActivitySessionService>());
        return services;
    }
}
