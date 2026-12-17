using Microsoft.EntityFrameworkCore;
using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Data;

/// <summary>
/// The profile's one level (<see cref="UserProfile.TargetCEFRLevel"/>) becomes the current level
/// of the language the learner is studying, once (docs/settings-by-language.md). A learner who
/// has a current-level row for any language, with or without a value, has been through it and is
/// left alone, so a language taken up later never inherits the old level.
/// </summary>
public static class LearnerLevelBackfill
{
    /// <summary>
    /// The change time of a row made here. A device that has not yet downloaded the learner's
    /// rows makes one too, and a level the learner chose anywhere, at any time, must win the
    /// sync over it.
    /// </summary>
    public static readonly DateTime ChangedAt = DateTime.UnixEpoch;

    /// <summary>
    /// Adds the first current-level row of every learner who has none; the caller saves.
    /// Returns how many rows were added.
    /// </summary>
    /// <param name="owner">One learner, or null for every learner (API startup).</param>
    public static async Task<int> AddFirstLevelsAsync(
        ApplicationDbContext db, string? owner, CancellationToken cancellationToken = default)
    {
        var profiles = await db.UserProfiles.AsNoTracking()
            .Where(profile => (owner == null || profile.Id == owner)
                && profile.TargetCEFRLevel != null && profile.TargetCEFRLevel != ""
                && profile.TargetLanguage != null && profile.TargetLanguage != ""
                && !db.LearnerSettings.Any(setting =>
                    setting.UserProfileId == profile.Id && setting.Name == LearnerSettings.CurrentLevel))
            .Select(profile => new { profile.Id, profile.TargetLanguage, profile.TargetCEFRLevel })
            .ToListAsync(cancellationToken);

        var added = 0;
        foreach (var profile in profiles)
        {
            var level = new LanguageLevel(LanguageLevelScales.Cefr, profile.TargetCEFRLevel!.Trim().ToUpperInvariant());
            if (LearnerProfileOptions.NormalizeLanguage(profile.TargetLanguage) is not { } language
                || !LearnerSettings.IsAcceptable(LearnerSettings.CurrentLevel, language, level.Stored))
                continue;
            db.LearnerSettings.Add(new LearnerSetting
            {
                Id = SyncIds.LearnerSetting(profile.Id, language, LearnerSettings.CurrentLevel),
                UserProfileId = profile.Id, Language = language, Name = LearnerSettings.CurrentLevel,
                Value = level.Stored, UpdatedAt = ChangedAt,
            });
            added++;
        }
        return added;
    }
}
