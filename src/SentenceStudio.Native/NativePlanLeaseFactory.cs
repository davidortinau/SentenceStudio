using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Contracts.Plans;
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
/// The heads register the device data layer (<see cref="DevicePlanRegistration.AddDevicePlanStores"/>),
/// so a lease is on <see cref="DevicePlanService"/>.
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
                    date.UserLocalDate, dayStartUtc, devicePlan.RemakeTodayAsync);
            }

            return services.GetRequiredService<INativePlanLeaseSource>()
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
/// Makes a lease for a host without the device plan stores: the tests' EF fixture
/// (tests/SentenceStudio.Native.EfTestSupport). No app registers one.
/// </summary>
internal interface INativePlanLeaseSource
{
    NativePlanLease Create(IServiceScope scope, IUserScopeProvider owner, IPlanDateContext date, DateTime dayStartUtc);
}

internal sealed class NativePlanLease(
    IServiceScope scope,
    object? dataContext,
    IPlanService plan,
    Func<CancellationToken, Task<TodaysPlanDto>> generateNativeToday,
    DateOnly localDate,
    DateTime dayStartUtc,
    Func<CancellationToken, Task<TodaysPlanDto>>? remakeToday = null) : IDisposable
{
    /// <summary>A data context the lease's source holds for its scope; null on the device data layer.</summary>
    public object? DataContext => dataContext;

    public IPlanService Service => plan;
    public DateOnly LocalDate => localDate;
    /// <summary>The UTC instant the learner's local day began.</summary>
    public DateTime DayStartUtc => dayStartUtc;

    public Task<TodaysPlanDto> GenerateNativeTodayAsync(CancellationToken cancellationToken) =>
        generateNativeToday(cancellationToken);

    /// <summary>Today's plan made again on the resource it has, so what is done stays.</summary>
    public Task<TodaysPlanDto> RemakeTodayAsync(CancellationToken cancellationToken) =>
        (remakeToday ?? generateNativeToday)(cancellationToken);

    public void Dispose() => scope.Dispose();
}
