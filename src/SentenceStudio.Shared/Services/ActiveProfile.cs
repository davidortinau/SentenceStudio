namespace SentenceStudio.Services;

/// <summary>
/// Where the signed-in learner's profile ID is kept on a device. Lives outside the EF
/// repositories so code that needs only the key (the device build's stores and presenters) does
/// not name an EF type.
/// </summary>
public static class ActiveProfile
{
    /// <summary>Preference key storing the active profile's ID (set during login).</summary>
    public const string PreferenceKey = "active_profile_id";
}
