using Microsoft.Extensions.Logging;
using SentenceStudio.Abstractions;
using SentenceStudio.Data;

namespace SentenceStudio;

/// <summary>
/// MAUI startup service: reads the saved UserProfile.DisplayLanguage and applies it
/// to LocalizationManager + process-wide culture so the client launches in the user's
/// preferred language. Safe on MAUI only — do not register in the WebApp (multi-user).
/// 
/// ONLY applies locale if active_profile_id is already set in preferences (user has
/// logged in before). For fresh login flow, locale is applied in IdentityAuthService
/// after SignInAsync sets the preference.
/// </summary>
public sealed class LocalizationInitializer : IMauiInitializeService
{
    public void Initialize(IServiceProvider services)
    {
        var logger = services.GetService<ILoggerFactory>()?.CreateLogger<LocalizationInitializer>();
        try
        {
            var preferences = services.GetService<IPreferencesService>();
            var repo = services.GetService<SentenceStudio.Data.Stores.IUserProfileStore>();

            if (repo is null)
            {
                logger?.LogDebug("LocalizationInitializer: IUserProfileStore not registered; skipping.");
                return;
            }

            if (preferences is null)
            {
                logger?.LogDebug("LocalizationInitializer: IPreferencesService not registered; skipping.");
                return;
            }

            // CRITICAL: Only apply locale if active_profile_id is already set.
            // If not set, we're in fresh-launch state before login and GetAsync would
            // return the first profile by DB order (wrong user). Let SignInAsync handle it.
            var activeId = preferences.Get("active_profile_id", string.Empty);
            if (string.IsNullOrEmpty(activeId))
            {
                logger?.LogDebug("LocalizationInitializer: no active_profile_id set; skipping boot-time locale (will apply after login).");
                return;
            }

            // GetAsync is async; block on startup — fast local DB read, acceptable for single-user MAUI boot.
            var profile = Task.Run(async () => await repo.GetByIdAsync(activeId)).GetAwaiter().GetResult();
            
            if (profile is null)
            {
                logger?.LogWarning("LocalizationInitializer: active_profile_id {ProfileId} set but no profile found in DB.", activeId);
                return;
            }

            if (profile.Id != activeId)
            {
                logger?.LogWarning("LocalizationInitializer: expected active profile {ExpectedId} but GetAsync returned {ActualId}.", 
                    activeId, profile.Id);
            }

            LocaleProfileApplication.ApplyLocaleFromProfile(profile, logger, ReadLanguageSettings(repo, profile.Id, logger));
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "LocalizationInitializer: failed to apply saved culture; continuing with defaults.");
        }
    }

    // This runs before the database is migrated. On the first launch of a build that adds the
    // per-language table the read fails, and the profile's value for all languages is shown
    // until sign-in restore applies the studied language's choice.
    private static SentenceStudio.Contracts.Profiles.LearnerSettingsOverview ReadLanguageSettings(
        SentenceStudio.Data.Stores.IUserProfileStore repo, string owner, ILogger logger)
    {
        try
        {
            return Task.Run(async () => await repo.GetLanguageSettingsAsync(owner)).GetAwaiter().GetResult();
        }
        catch (System.Data.Common.DbException ex)
        {
            logger?.LogWarning(ex, "LocalizationInitializer: per-language settings are not readable yet; using the profile's display language.");
            return null;
        }
    }

}
