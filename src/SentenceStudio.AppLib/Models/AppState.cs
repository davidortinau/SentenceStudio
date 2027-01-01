using System.Collections.Concurrent;
using SentenceStudio.Abstractions;
using SentenceStudio.Shared.Models;

namespace SentenceStudio;

/// <summary>
/// App-wide state interface (extracted from old AppShell.cs for use by Blazor pages).
/// </summary>
public interface IAppState
{
    UserProfile CurrentUserProfile { get; set; }

    /// <summary>
    /// Drops the cached profile of <paramref name="profileId"/>, whether or not it is still the
    /// active one (sign-out clears the active id before a page can ask).
    /// </summary>
    void Evict(string profileId);
}

/// <summary>
/// Holds the signed-in learner's profile for the pages that read it.
/// </summary>
/// <remarks>
/// Registered as a singleton on every host, and on the web one process serves many learners, so the
/// profile is kept per profile id and read back only for the active profile that
/// <see cref="IPreferencesService"/> resolves (on the web, from the request's or circuit's own
/// sign-in). A single slot here showed every learner the profile, name and resources of whoever set
/// it last (issue #759). On a device the active profile is the one learner, so nothing changes.
/// </remarks>
public class AppState : IAppState
{
    private const string ActiveProfileIdKey = "active_profile_id";

    private readonly IPreferencesService _preferences;
    private readonly ConcurrentDictionary<string, UserProfile> _profiles = new(StringComparer.Ordinal);
    private UserProfile _unscopedProfile;

    public AppState(IPreferencesService preferences = null)
    {
        _preferences = preferences;
    }

    public UserProfile CurrentUserProfile
    {
        get
        {
            // Hosts without preferences (component tests) have no owner to scope by.
            if (_preferences is null)
                return _unscopedProfile;

            var activeId = ActiveProfileId();
            return activeId is not null && _profiles.TryGetValue(activeId, out var profile)
                ? profile
                : null;
        }
        set
        {
            if (_preferences is null)
            {
                _unscopedProfile = value;
                return;
            }

            if (value is null)
            {
                var activeId = ActiveProfileId();
                if (activeId is not null)
                    _profiles.TryRemove(activeId, out _);
                return;
            }

            // Kept under the profile's own id, not the active one: onboarding sets the profile
            // before it makes that profile active.
            if (!string.IsNullOrEmpty(value.Id))
                _profiles[value.Id] = value;
        }
    }

    public void Evict(string profileId)
    {
        if (string.IsNullOrEmpty(profileId))
            return;
        _profiles.TryRemove(profileId, out _);
        if (_unscopedProfile?.Id == profileId)
            _unscopedProfile = null;
    }

    private string ActiveProfileId()
    {
        var id = _preferences.Get(ActiveProfileIdKey, string.Empty);
        return string.IsNullOrEmpty(id) ? null : id;
    }
}
