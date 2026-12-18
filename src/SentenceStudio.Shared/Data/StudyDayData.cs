using System.Collections.Immutable;
using Microsoft.EntityFrameworkCore;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Data;

/// <summary>Words newly Known today and words that moved up a stage today (Known ones included).</summary>
public sealed record StudyDayCounts(int Known, int MovedUp)
{
    public bool HasStudied => MovedUp > 0;
}

/// <summary>A Self study combination studied before: its resources, its skill, and when it was last used.</summary>
public sealed record SelfStudyRecentEntry(
    string Id, ImmutableArray<string> ResourceIds, string? SkillId, DateTime LastStudiedAt);

/// <summary>
/// The Study page's day data, the same on every client (web, MAUI, the native heads): what today's
/// study changed, for the header, and the Self study combinations studied before, for the Recent
/// list. Every read and write is the given owner's only.
/// </summary>
public static class StudyDayData
{
    /// <summary>
    /// Today's counts from the owner's stage changes since <paramref name="dayStartUtc"/>, in the
    /// target language only, like every other count (TargetLanguageScope).
    /// </summary>
    public static async Task<StudyDayCounts> ReadTodayAsync(
        ApplicationDbContext db, string owner, DateTime dayStartUtc, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        var words = db.VocabularyWords.InLanguage(await TargetLanguageScope.ForOwnerAsync(db, owner, cancellationToken));
        var changes = await db.VocabularyStageChanges.AsNoTracking()
            .Where(change => change.UserProfileId == owner && change.ChangedAt >= dayStartUtc
                && words.Any(word => word.Id == change.VocabularyWordId && word.UserProfileId == owner))
            .Select(change => new { change.VocabularyWordId, change.FromStage, change.ToStage, change.ChangedAt })
            .ToListAsync(cancellationToken);
        return Today(changes.Select(change =>
            (change.VocabularyWordId, change.FromStage, change.ToStage, change.ChangedAt)));
    }

    /// <summary>
    /// Today's counts from the day's stage changes: a word counts by where the day took it, from
    /// its stage before its first change today to its stage after its last.
    /// </summary>
    public static StudyDayCounts Today(
        IEnumerable<(string WordId, VocabularyStage From, VocabularyStage To, DateTime At)> changes)
    {
        int known = 0, movedUp = 0;
        foreach (var word in changes.GroupBy(change => change.WordId, StringComparer.Ordinal))
        {
            var ordered = word.OrderBy(change => change.At).ToArray();
            var start = ordered[0].From;
            var end = ordered[^1].To;
            if (end > start)
                movedUp++;
            if (end == VocabularyStage.Known && start != VocabularyStage.Known)
                known++;
        }
        return new(known, movedUp);
    }

    /// <summary>The owner's Recent combinations in <paramref name="language"/>, last used first.</summary>
    public static async Task<ImmutableArray<SelfStudyRecentEntry>> ReadRecentAsync(
        ApplicationDbContext db, string owner, string? language, int take, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        var studied = language ?? string.Empty;
        var rows = await db.SelfStudyRecents.AsNoTracking()
            .Where(row => row.UserProfileId == owner && row.Language == studied)
            .OrderByDescending(row => row.LastStudiedAt)
            .Take(take)
            .ToListAsync(cancellationToken);
        return [.. rows.Select(row => new SelfStudyRecentEntry(
            row.Id, [.. row.ResourceIdList], row.SkillId, row.LastStudiedAt))];
    }

    /// <summary>
    /// The owner's Recent combinations in their profile's target language (as a row records it),
    /// last used first; none without a target language.
    /// </summary>
    public static async Task<ImmutableArray<SelfStudyRecentEntry>> ReadRecentInTargetLanguageAsync(
        ApplicationDbContext db, string owner, int take, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        var language = await db.UserProfiles.AsNoTracking()
            .Where(profile => profile.Id == owner)
            .Select(profile => profile.TargetLanguage)
            .SingleOrDefaultAsync(cancellationToken);
        return string.IsNullOrWhiteSpace(language)
            ? []
            : await ReadRecentAsync(db, owner, language.Trim(), take, cancellationToken);
    }

    /// <summary>
    /// Records that an activity started with a Self study choice in the owner's target language:
    /// the combination enters Recent, or moves to its top. The caller has checked that the
    /// resources and skill are the owner's. Null when there is nothing to record (no resource and
    /// no skill, or no target language); the row as stored otherwise. Every client writes it the
    /// same way, so a combination studied on one appears in every other's Recent list.
    /// </summary>
    public static async Task<(SelfStudyRecentEntry Entry, string Language)?> RecordSelfStudyAsync(
        ApplicationDbContext db, string owner, IEnumerable<string>? resourceIds, string? skillId,
        DateTime nowUtc, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        var resources = resourceIds?.ToArray() ?? [];
        var stored = SyncIds.SelfStudyResourceIds(resources);
        var skill = string.IsNullOrWhiteSpace(skillId) ? null : skillId.Trim();
        if (stored.Length == 0 && skill is null)
            return null;
        var language = await db.UserProfiles.AsNoTracking()
            .Where(profile => profile.Id == owner)
            .Select(profile => profile.TargetLanguage)
            .SingleOrDefaultAsync(cancellationToken);
        if (string.IsNullOrWhiteSpace(language))
            return null;
        language = language.Trim();
        var id = SyncIds.SelfStudyRecent(owner, language, resources, skill);
        var row = await db.SelfStudyRecents.SingleOrDefaultAsync(
            recent => recent.Id == id && recent.UserProfileId == owner, cancellationToken);
        if (row is null)
        {
            db.SelfStudyRecents.Add(new SelfStudyRecent
            {
                Id = id,
                UserProfileId = owner,
                Language = language,
                ResourceIds = stored,
                SkillId = skill,
                LastStudiedAt = nowUtc,
                CreatedAt = nowUtc,
            });
        }
        else
        {
            row.LastStudiedAt = nowUtc;
        }
        await db.SaveChangesAsync(cancellationToken);
        return (new SelfStudyRecentEntry(
            id, [.. stored.Split(',', StringSplitOptions.RemoveEmptyEntries)], skill, nowUtc), language);
    }

    /// <summary>
    /// The Recent rows a page shows: up to <paramref name="shown"/>, last used first, leaving out
    /// the current choice and any row with no resource or skill the owner still has in the
    /// language (<paramref name="resourceIds"/>, <paramref name="skillIds"/>). The resources a row
    /// keeps are those still there.
    /// </summary>
    public static ImmutableArray<SelfStudyRecentEntry> Shown(
        IEnumerable<SelfStudyRecentEntry> recent, IEnumerable<string>? currentResourceIds, string? currentSkillId,
        IReadOnlySet<string> resourceIds, IReadOnlySet<string> skillIds, int shown)
    {
        var current = SyncIds.SelfStudyResourceIds(currentResourceIds ?? []);
        var rows = ImmutableArray.CreateBuilder<SelfStudyRecentEntry>();
        foreach (var row in recent.OrderByDescending(row => row.LastStudiedAt))
        {
            if (rows.Count == shown)
                break;
            if (row.SkillId == currentSkillId && SyncIds.SelfStudyResourceIds(row.ResourceIds) == current)
                continue;
            ImmutableArray<string> kept = [.. row.ResourceIds.Where(resourceIds.Contains)];
            var skill = row.SkillId is { } id && skillIds.Contains(id) ? id : null;
            if (kept.IsEmpty && skill is null)
                continue;
            rows.Add(row with { ResourceIds = kept, SkillId = skill });
        }
        return rows.ToImmutable();
    }
}
