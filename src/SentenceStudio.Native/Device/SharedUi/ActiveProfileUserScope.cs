using SentenceStudio.Abstractions;
using SentenceStudio.Services;
using SentenceStudio.Services.Plans;

namespace SentenceStudio.Native.Device.SharedUi;

/// <summary>
/// The owner on a host that runs the shared Razor UI (the MAUI apps): the profile the sign-in stored
/// as the active profile (<see cref="ActiveProfile.PreferenceKey"/>, set by <c>IdentityAuthService</c>
/// from the server's answer and removed at sign-out), and none without it. The EF layer on those
/// hosts read the same preference (<c>ActiveOwner</c>).
/// </summary>
public sealed class ActiveProfileUserScope(IPreferencesService preferences) : IUserScopeProvider
{
    public string UserProfileId => TryGetUserProfileId(out var id)
        ? id
        : throw new UnauthorizedAccessException("No signed-in learner on this device.");

    public bool TryGetUserProfileId(out string userProfileId)
    {
        userProfileId = preferences.Get(ActiveProfile.PreferenceKey, string.Empty) ?? string.Empty;
        return !string.IsNullOrWhiteSpace(userProfileId);
    }
}
