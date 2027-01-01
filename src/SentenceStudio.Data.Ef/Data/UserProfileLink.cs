using Microsoft.EntityFrameworkCore;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Data;

/// <summary>
/// Whether a login's profile link can be trusted. Shared by the API login and the web app's
/// sign-in handoff so that both mend a login the same way.
/// </summary>
public static class UserProfileLink
{
    /// <summary>
    /// True when the login names a profile (<see cref="ApplicationUser.UserProfileId"/>) whose row
    /// is gone, as after an account deletion that stopped once the profile was removed. Such a
    /// login must be linked to an existing profile or given a new one, or the learner is sent to
    /// onboarding for a profile that never loads.
    /// </summary>
    public static async Task<bool> IsStaleAsync(ApplicationDbContext db, ApplicationUser user, CancellationToken cancellationToken = default) =>
        !string.IsNullOrEmpty(user.UserProfileId)
        && !await db.UserProfiles.AnyAsync(p => p.Id == user.UserProfileId, cancellationToken);
}
