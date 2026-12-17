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
    /// <summary>
    /// The owner's own values; none for an absent owner. Only the row with the contract's ID for
    /// its language and name counts, so a language and name have one value whatever else a
    /// client uploaded.
    /// </summary>
    public static async Task<LearnerSettingValues> LoadAsync(
        ApplicationDbContext db, string? owner, ILogger logger, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(owner))
        {
            logger.LogWarning("Per-language settings were not read: no owner.");
            return LearnerSettingValues.Empty;
        }
        var rows = await db.LearnerSettings.AsNoTracking()
            .Where(row => row.UserProfileId == owner)
            .Select(row => new { row.Id, row.Language, row.Name, row.Value })
            .ToListAsync(cancellationToken);
        return new LearnerSettingValues(rows
            .Where(row => !string.IsNullOrWhiteSpace(row.Name)
                && row.Id == SyncIds.LearnerSetting(owner, row.Language, row.Name))
            .Select(row => (row.Language, row.Name, row.Value)));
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
        // A context that already tracked the row returns that copy, which a sync may have replaced.
        if (row is not null)
            await db.Entry(row).ReloadAsync(cancellationToken);
        if (row is null)
        {
            // Taking a value away writes a row too: another device may hold a value this one has
            // not downloaded, and only a row carries the reset to it.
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

    /// <summary>
    /// Adds values a device held before these settings were rows, each only where the learner
    /// has no row yet (a reset counts as a row). They are stamped at the start of time, like the
    /// level moved from the profile, so a value chosen anywhere since wins a sync. Returns how
    /// many rows were added; -1, with nothing written, for an absent owner.
    /// </summary>
    public static async Task<int> AddWhereAbsentAsync(
        ApplicationDbContext db, string? owner, IEnumerable<(string Language, string Name, string Value)> values,
        ILogger logger, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(owner))
        {
            logger.LogWarning("A device's settings were not moved to rows: no owner.");
            return -1;
        }
        var held = await db.LearnerSettings.AsNoTracking()
            .Where(row => row.UserProfileId == owner)
            .Select(row => row.Id)
            .ToListAsync(cancellationToken);
        var ids = held.ToHashSet(StringComparer.Ordinal);
        var added = 0;
        foreach (var (language, name, value) in values)
        {
            var key = language is { Length: 0 } ? language : LearnerProfileOptions.NormalizeLanguage(language);
            if (!LearnerSettings.IsAcceptable(name, key, value))
            {
                logger.LogWarning("A device's value for {Name} was not moved to a row: the list does not allow it.", name);
                continue;
            }
            var id = SyncIds.LearnerSetting(owner, key, name);
            if (!ids.Add(id))
                continue;
            db.LearnerSettings.Add(new LearnerSetting
            {
                Id = id, UserProfileId = owner, Language = key!, Name = name, Value = value,
                UpdatedAt = UtcInstantModelConfiguration.ToUtcInstant(LearnerLevelBackfill.ChangedAt),
            });
            added++;
        }
        if (added > 0)
            await db.SaveChangesAsync(cancellationToken);
        return added;
    }
}
