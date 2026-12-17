using Microsoft.Extensions.Logging;
using SentenceStudio.Services;

namespace SentenceStudio.Native;

/// <summary>
/// The apply call of docs/settings-by-language.md ("Quiz and voice") as the native heads make
/// it: once the owner is known (<see cref="NativeAuthPresenter"/>), after a sync that brought
/// rows down (<see cref="Adapters.OwnerBoundNativeSyncReadiness"/>) and after the studied
/// language changed (<see cref="Features.Profile.ProfileCoordinator"/>). A change in Settings
/// applies inside <see cref="DeviceStudySettings.SetAsync"/>.
/// </summary>
internal static class NativeStudySettingsApply
{
    /// <summary>
    /// Copies <paramref name="owner"/>'s quiz and voice settings onto this device. A failure is
    /// logged and answered false: it never fails the sign-in, sync or save it follows.
    /// </summary>
    internal static async Task<bool> ApplyLoggedAsync(
        this DeviceStudySettings? settings, string? owner, ILogger logger,
        CancellationToken cancellationToken = default)
    {
        if (settings is null)
            return false;
        try
        {
            return await settings.ApplyAsync(owner, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "The quiz and voice settings could not be applied to this device.");
            return false;
        }
    }
}
