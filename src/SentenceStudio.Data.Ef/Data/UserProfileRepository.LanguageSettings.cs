using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SentenceStudio.Contracts.Profiles;

namespace SentenceStudio.Data;

// Settings by language (docs/settings-by-language.md): the one read and the one write every
// client and the API use. Both name the owner.
public partial class UserProfileRepository
{
    /// <summary>
    /// The owner's languages, the profile's values for all languages and the owner's own
    /// per-language values. Null, with nothing read, for an absent owner or one with no profile.
    /// </summary>
    public async Task<LearnerSettingsOverview?> GetLanguageSettingsAsync(
        string? owner, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(owner))
        {
            _logger.LogWarning("Per-language settings were not read: no owner.");
            return null;
        }
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await GetLanguageSettingsAsync(db, owner, _logger, cancellationToken);
    }

    /// <summary><see cref="GetLanguageSettingsAsync(string?, CancellationToken)"/> on a context the caller holds.</summary>
    public static async Task<LearnerSettingsOverview?> GetLanguageSettingsAsync(
        ApplicationDbContext db, string? owner, ILogger logger, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(owner))
        {
            logger.LogWarning("Per-language settings were not read: no owner.");
            return null;
        }
        var profile = await db.UserProfiles.AsNoTracking()
            .Where(row => row.Id == owner)
            .Select(row => new
            {
                row.NativeLanguage, row.TargetLanguage, row.TargetLanguages, row.DisplayLanguage,
                row.PreferredSessionMinutes,
            })
            .FirstOrDefaultAsync(cancellationToken);
        if (profile is null)
            return null;

        var studied = LearnerProfileOptions.NormalizeLanguage(profile.TargetLanguage);
        var languages = LearnerProfileOptions.StudyLanguages(
            studied, profile.TargetLanguages,
            await TargetLanguageQueries.ContentLanguagesAsync(db, owner, cancellationToken));
        return new LearnerSettingsOverview(
            profile.NativeLanguage, studied, languages, profile.DisplayLanguage,
            profile.PreferredSessionMinutes,
            await LearnerSettingStore.LoadAsync(db, owner, logger, cancellationToken));
    }

    /// <summary>
    /// Saves the app language for all languages alone (the profile's display language, a
    /// single-column update) and starts a sync. False for an absent owner, an owner with no
    /// profile or a value the profile does not list.
    /// </summary>
    public async Task<bool> SaveDisplayLanguageAsync(
        string? owner, string displayLanguage, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(owner) || !LearnerProfileOptions.DisplayLanguages.Contains(displayLanguage))
        {
            _logger.LogWarning("The app language was not saved: no owner, or not a listed display language.");
            return false;
        }
        using (var scope = _serviceProvider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var profile = await db.UserProfiles.FirstOrDefaultAsync(row => row.Id == owner, cancellationToken);
            if (profile is null)
            {
                _logger.LogWarning("The app language was not saved: the owner has no profile.");
                return false;
            }
            if (profile.DisplayLanguage == displayLanguage)
                return true;
            profile.DisplayLanguage = displayLanguage;
            await db.SaveChangesAsync(cancellationToken);
        }
        if (_syncService is { } sync)
            sync.TriggerSyncAsync().Observe(error =>
                _logger.LogWarning(error, "The sync after an app language change failed."));
        return true;
    }

    /// <summary>
    /// Gives <paramref name="language"/> its own value for a setting, or takes it away with a
    /// null <paramref name="value"/>, and starts a sync. False, with nothing written, for an
    /// absent owner or what the settings list does not allow.
    /// </summary>
    public async Task<bool> SetLanguageSettingAsync(
        string? owner, string? language, string name, string? value,
        CancellationToken cancellationToken = default)
    {
        bool saved;
        using (var scope = _serviceProvider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            saved = await LearnerSettingStore.SetAsync(
                db, owner, language, name, value, _clock.GetUtcNow().UtcDateTime, _logger, cancellationToken);
        }
        if (saved && _syncService is { } sync)
            sync.TriggerSyncAsync().Observe(error =>
                _logger.LogWarning(error, "The sync after a per-language setting change failed."));
        return saved;
    }

    /// <summary>
    /// Moves the values a device held before a setting was a row into rows, each only where the
    /// learner has none (<see cref="LearnerSettingStore.AddWhereAbsentAsync"/>), and starts a
    /// sync when any was added. False, with nothing written, for an absent owner.
    /// </summary>
    public async Task<bool> AddDeviceSettingsWhereAbsentAsync(
        string? owner, IReadOnlyCollection<(string Language, string Name, string Value)> values,
        CancellationToken cancellationToken = default)
    {
        int added;
        using (var scope = _serviceProvider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            added = await LearnerSettingStore.AddWhereAbsentAsync(db, owner, values, _logger, cancellationToken);
        }
        if (added > 0 && _syncService is { } sync)
            sync.TriggerSyncAsync().Observe(error =>
                _logger.LogWarning(error, "The sync after moving a device's settings to rows failed."));
        return added >= 0;
    }
}
