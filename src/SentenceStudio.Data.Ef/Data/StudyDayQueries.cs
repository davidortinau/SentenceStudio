using System.Collections.Immutable;
using Microsoft.EntityFrameworkCore;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Data;

/// <summary>
/// The server's reads and write for <see cref="StudyDayData"/>: today's counts, the Recent list and
/// a Self study start, the given owner's only. Devices answer in plain SQL (DeviceStudyDayStore).
/// </summary>
public static class StudyDayQueries
{
    /// <summary>
    /// Today's counts from the owner's stage changes since <paramref name="dayStartUtc"/>, in the
    /// target language only, like every other count (TargetLanguageScope).
    /// </summary>
    public static async Task<StudyDayCounts> ReadTodayAsync(
        ApplicationDbContext db, string owner, DateTime dayStartUtc, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        var words = db.VocabularyWords.InLanguage(await TargetLanguageQueries.ForOwnerAsync(db, owner, cancellationToken));
        var changes = await db.VocabularyStageChanges.AsNoTracking()
            .Where(change => change.UserProfileId == owner && change.ChangedAt >= dayStartUtc
                && words.Any(word => word.Id == change.VocabularyWordId && word.UserProfileId == owner))
            .Select(change => new { change.VocabularyWordId, change.FromStage, change.ToStage, change.ChangedAt })
            .ToListAsync(cancellationToken);
        return StudyDayData.Today(changes.Select(change =>
            (change.VocabularyWordId, change.FromStage, change.ToStage, change.ChangedAt)));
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
}

/// <summary>The server's reads for <see cref="StudyLanguageChoices"/>, the given owner's only.</summary>
public static class StudyLanguageQueries
{
    /// <summary>
    /// Whether the owner has anything to study in <paramref name="language"/>: a resource of their
    /// own (the app's smart lists do not count), a skill, or a word. Without one the Study page
    /// shows the start view for that language.
    /// </summary>
    public static async Task<bool> HasStudyContentAsync(
        ApplicationDbContext db, string owner, string language, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        return await db.LearningResources.AsNoTracking()
                .Where(resource => resource.UserProfileId == owner && !resource.IsSmartResource)
                .InLanguage(language).AnyAsync(cancellationToken)
            || await db.SkillProfiles.AsNoTracking()
                .Where(skill => skill.UserProfileId == owner)
                .InLanguage(language).AnyAsync(cancellationToken)
            || await db.VocabularyWords.AsNoTracking()
                .Where(word => word.UserProfileId == owner)
                .InLanguage(language).AnyAsync(cancellationToken);
    }

    /// <summary>
    /// The owner's switch: the language being studied, the languages listed and those that can
    /// be added. Null for an absent owner or one with no profile here.
    /// </summary>
    public static async Task<StudyLanguageMenu?> ForOwnerAsync(
        ApplicationDbContext db, string? owner, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(owner))
            return null;
        var profile = await db.UserProfiles.AsNoTracking()
            .Where(row => row.Id == owner)
            .Select(row => new { row.TargetLanguage, row.TargetLanguages, row.NativeLanguage })
            .SingleOrDefaultAsync(cancellationToken);
        if (profile is null)
            return null;
        return StudyLanguageChoices.Menu(profile.TargetLanguage, profile.TargetLanguages, profile.NativeLanguage,
            await TargetLanguageQueries.ContentLanguagesAsync(db, owner, cancellationToken));
    }
}
