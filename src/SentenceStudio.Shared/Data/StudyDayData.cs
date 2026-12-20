using System.Collections.Immutable;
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
