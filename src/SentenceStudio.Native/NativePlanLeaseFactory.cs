using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Contracts.Plans;
using SentenceStudio.Data;
using SentenceStudio.Native.Device.Plans;
using SentenceStudio.Services.Plans;

namespace SentenceStudio.Native;

/// <summary>
/// Captures the owner before resolving a scoped plan service. The existing
/// DeviceUserScopeProvider is mutable: an account switch between checking a
/// card and MarkCompleteAsync could otherwise mark the next owner's card,
/// because deterministic plan item IDs can coincide across owners.
/// </summary>
/// <remarks>
/// A head that registers the device data layer (<see cref="DevicePlanRegistration.AddDevicePlanStores"/>)
/// gets a lease on <see cref="DevicePlanService"/>, with no EF context; otherwise the lease holds
/// EF's <see cref="PlanService"/> and its context.
/// </remarks>
public sealed class NativePlanLeaseFactory(IServiceScopeFactory scopes)
{
    internal NativePlanLease ForOwner(string owner)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        var scope = scopes.CreateScope();
        try
        {
            var services = scope.ServiceProvider;
            var date = services.GetRequiredService<IPlanDateContext>();
            var dayStartUtc = DateTime.SpecifyKind(date.ToUtcMidnight(date.UserLocalDate), DateTimeKind.Utc);
            if (services.GetService<DevicePlanServiceFactory>() is { } device)
            {
                var devicePlan = device.Create(new FixedOwnerScope(owner), date);
                return new NativePlanLease(scope, null, devicePlan, devicePlan.GenerateNativeTodayAsync,
                    date.UserLocalDate, dayStartUtc);
            }

            return services.GetRequiredService<EfPlanLeaseSource>()
                .Create(scope, new FixedOwnerScope(owner), date, dayStartUtc);
        }
        catch
        {
            scope.Dispose();
            throw;
        }
    }

    internal sealed class FixedOwnerScope(string owner) : IUserScopeProvider
    {
        public string UserProfileId => owner;

        public bool TryGetUserProfileId(out string userProfileId)
        {
            userProfileId = owner;
            return true;
        }
    }
}

/// <summary>
/// The EF build's plan service for a lease, registered by <c>AddEfNativeSliceData</c>. A registered type,
/// not inline code in the factory, so the device build references no EF (docs/nativeaot-phase5.md).
/// </summary>
internal sealed class EfPlanLeaseSource
{
    public NativePlanLease Create(IServiceScope scope, IUserScopeProvider owner, IPlanDateContext date,
        DateTime dayStartUtc)
    {
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<ApplicationDbContext>();
        var plan = new PlanService(
            db,
            owner,
            date,
            services.GetRequiredService<IDeterministicPlanGenerator>(),
            services.GetRequiredService<IPlanCopyProvider>(),
            services.GetRequiredService<ILogger<PlanService>>(),
            services.GetService<ILlmPlanGenerator>());
        return new NativePlanLease(scope, db, plan, plan.GenerateNativeTodayAsync, date.UserLocalDate, dayStartUtc);
    }
}

internal sealed class NativePlanLease(
    IServiceScope scope,
    ApplicationDbContext? db,
    IPlanService plan,
    Func<CancellationToken, Task<TodaysPlanDto>> generateNativeToday,
    DateOnly localDate,
    DateTime dayStartUtc) : IDisposable
{
    /// <summary>The EF context of the EF build; null on the device build.</summary>
    public ApplicationDbContext? Database => db;

    /// <summary>The EF context, or a clear error on the device build, which has none.</summary>
    public ApplicationDbContext RequireDatabase() =>
        db ?? throw new NotSupportedException("This plan lease is on the device database, which has no EF context.");

    public IPlanService Service => plan;
    public DateOnly LocalDate => localDate;
    /// <summary>The UTC instant the learner's local day began.</summary>
    public DateTime DayStartUtc => dayStartUtc;

    public Task<TodaysPlanDto> GenerateNativeTodayAsync(CancellationToken cancellationToken) =>
        generateNativeToday(cancellationToken);

    public void Dispose() => scope.Dispose();
}
