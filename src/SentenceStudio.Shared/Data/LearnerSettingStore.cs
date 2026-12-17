using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Data;

/// <summary>
/// Reads and writes a learner's per-language settings (docs/settings-by-language.md), for every
/// client and the API. Every call names the owner; an absent owner reads nothing and writes
/// nothing.
/// </summary>
public static class LearnerSettingStore
{
    /// <summary>The owner's own values; none for an absent owner.</summary>
    public static async Task<LearnerSettingValues> LoadAsync(
        ApplicationDbContext db, string? owner, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(owner))
            return LearnerSettingValues.Empty;
        var rows = await db.LearnerSettings.AsNoTracking()
            .Where(row => row.UserProfileId == owner)
            .Select(row => new { row.Language, row.Name, row.Value })
            .ToListAsync(cancellationToken);
        return new LearnerSettingValues(rows.Select(row => (row.Language, row.Name, row.Value)));
    }

    /// <summary>
    /// Gives <paramref name="language"/> its own value for a setting, or with a null
    /// <paramref name="value"/> takes it away so the language uses the all-languages value again.
    /// False, with nothing written, for an absent owner or a name, language or value the
    /// catalogue does not allow.
    /// </summary>
    /// <param name="changedAtUtc">When the learner made the change; the later copy wins a sync.</param>
    public static async Task<bool> SetAsync(
        ApplicationDbContext db, string? owner, string? language, string name, string? value,
        DateTime changedAtUtc, ILogger logger, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(owner))
        {
            logger.LogWarning("A per-language setting was not saved: no owner.");
            return false;
        }
        var key = language is { Length: 0 } ? language : LearnerProfileOptions.NormalizeLanguage(language);
        if (!LearnerSettings.IsAcceptable(name, key, value))
        {
            logger.LogWarning("A per-language setting was not saved: {Name} does not accept that language or value.", name);
            return false;
        }

        var id = SyncIds.LearnerSetting(owner, key, name);
        var changedAt = UtcInstantModelConfiguration.ToUtcInstant(changedAtUtc);
        var row = await db.LearnerSettings.SingleOrDefaultAsync(
            stored => stored.Id == id && stored.UserProfileId == owner, cancellationToken);
        if (row is null)
        {
            // Nothing to take away: a language with no row already uses the all-languages value.
            if (value is null)
                return true;
            db.LearnerSettings.Add(new LearnerSetting
            {
                Id = id, UserProfileId = owner, Language = key!, Name = name, Value = value, UpdatedAt = changedAt,
            });
        }
        else if (row.Value != value)
        {
            row.Value = value;
            // The copy changed last wins a sync. A change made after a row stamped by a faster
            // clock must still be the later one, or the server would hand the old value back.
            row.UpdatedAt = changedAt > row.UpdatedAt ? changedAt : row.UpdatedAt.AddMilliseconds(1);
        }
        else
        {
            return true;
        }
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}
