using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SentenceStudio.Native.Device.Plans;
using SentenceStudio.Services.PlanGeneration;

namespace SentenceStudio.Native.Device;

public static class DevicePlanRegistration
{
    /// <summary>
    /// Today's plan on the device database: the planner's own queries in SQL
    /// (<see cref="DevicePlanBuildQueries"/>) and plan leases on <see cref="DevicePlanService"/>.
    /// The head registers <see cref="SentenceStudio.DeviceData.DeviceDatabases"/>, the store
    /// interfaces' device implementations, <see cref="DeterministicPlanBuilder"/>, the
    /// deterministic generator and the plan copy provider. Plans are created by
    /// <see cref="DevicePlanCreation"/>.
    /// </summary>
    public static IServiceCollection AddDevicePlanStores(this IServiceCollection services)
    {
        services.Replace(ServiceDescriptor.Singleton<IPlanBuildQueries, DevicePlanBuildQueries>());
        services.Replace(ServiceDescriptor.Scoped<DevicePlanServiceFactory, DevicePlanServiceFactory>());
        services.Replace(ServiceDescriptor.Singleton<INativePlanCreation, DevicePlanCreation>());
        return services;
    }
}
