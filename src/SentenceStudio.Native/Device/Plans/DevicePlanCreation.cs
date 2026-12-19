using SentenceStudio.Abstractions;
using SentenceStudio.Services;
using SentenceStudio.Services.Plans;

namespace SentenceStudio.Native.Device.Plans;

/// <summary>
/// Today's plan created if absent on the device database: one write transaction of the owner's
/// database (<see cref="DevicePlanService.CreateIfAbsentAsync"/>). The device build's
/// <see cref="INativePlanCreation"/>; <see cref="Adapters.NativePlanCreationAdapter"/> is the EF
/// build's, kept out of the device build so its EF transaction is not compiled there.
/// </summary>
public sealed class DevicePlanCreation(
    NativePlanLeaseFactory leases,
    IUserScopeProvider userScope,
    IPreferencesService preferences) : INativePlanCreation
{
    public async Task<NativePlanCreateResult> CreateIfAbsentAsync(
        string userId, DateOnly localDate, CancellationToken cancellationToken)
    {
        RequireActiveOwner(userId);
        cancellationToken.ThrowIfCancellationRequested();

        using var lease = leases.ForOwner(userId);
        if (lease.LocalDate != localDate)
            throw new InvalidOperationException("Plan creation requires the current user-local date.");
        if (lease.Service is not DevicePlanService device)
            throw new InvalidOperationException("Device plan creation requires a lease on the device database.");
        var (plan, created) = await device.CreateIfAbsentAsync(
            localDate, () => RequireActiveOwner(userId), cancellationToken);
        return new NativePlanCreateResult(plan, created);
    }

    private void RequireActiveOwner(string userId)
    {
        if (string.IsNullOrWhiteSpace(userId)
            || !userScope.TryGetUserProfileId(out var activeOwner)
            || !string.Equals(activeOwner, userId, StringComparison.Ordinal)
            || !string.Equals(preferences.Get(ActiveProfile.PreferenceKey, string.Empty), userId,
                StringComparison.Ordinal))
            throw new UnauthorizedAccessException("Plan creation requires the active owner.");
    }
}
