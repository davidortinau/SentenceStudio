using Microsoft.Extensions.Logging;
using SentenceStudio.DeviceData;
using SentenceStudio.Services.Plans;

namespace SentenceStudio.Native.Device.Plans;

/// <summary>
/// Makes the device build's plan service for one owner; <see cref="NativePlanLeaseFactory"/> uses
/// it when the head registered it (<see cref="DevicePlanRegistration.AddDevicePlanStores"/>).
/// </summary>
public sealed class DevicePlanServiceFactory(
    DeviceDatabases databases,
    IDeterministicPlanGenerator deterministic,
    IPlanCopyProvider copy,
    ILoggerFactory loggers)
{
    public DevicePlanService Create(IUserScopeProvider owner, IPlanDateContext dateContext) =>
        new(databases, owner, dateContext, deterministic, copy, loggers.CreateLogger<DevicePlanService>());
}
