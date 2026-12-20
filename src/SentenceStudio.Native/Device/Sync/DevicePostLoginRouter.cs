using Microsoft.Extensions.Logging;
using SentenceStudio.Data.Stores;
using SentenceStudio.Services;

namespace SentenceStudio.Native.Device.Sync;

/// <summary>
/// <see cref="PostLoginRouter"/>'s rule over the device data layer. Native callers always name
/// the owner; without one there is no profile to read, and no guess is made.
/// </summary>
public sealed class DevicePostLoginRouter(IUserProfileStore profiles, ILogger<DevicePostLoginRouter> logger)
    : IPostLoginRouter
{
    public Task<PostLoginRoute> DecideRouteAsync() =>
        throw new UnauthorizedAccessException("The native route needs the signed-in owner.");

    public async Task<PostLoginRoute> DecideRouteAsync(string? activeProfileId)
    {
        if (string.IsNullOrWhiteSpace(activeProfileId))
            throw new UnauthorizedAccessException("The native route needs the signed-in owner.");
        var profile = await profiles.GetByIdAsync(activeProfileId);
        return PostLoginRouter.RouteFor(profile, logger);
    }
}
