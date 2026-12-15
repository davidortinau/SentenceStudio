using System.Collections.Immutable;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native;

// The Study screen's day data (Study dashboard redesign, 2026-12-15): what today's study changed,
// for the header, and the Self study combinations studied before, for the Recent list.
public sealed partial class NativeDashboardPresenter
{
    /// <summary>How many Recent rows the Study screen shows.</summary>
    public const int RecentShown = 3;

    private NativeStudyToday? _studyToday;
    private ImmutableArray<NativeSelfStudyRecent> _recentSelfStudy = [];

    // Read with the rest of a load. A failure leaves the header's day counts and the Recent
    // list out; the rest of the screen still shows.
    private async Task LoadStudyDayAsync(
        ApplicationDbContext db, string owner, DateTime dayStartUtc, CancellationToken cancellationToken)
    {
        if (!ShowsBothFocuses)
            return;
        try
        {
            // The target language's words only, like every other count (TargetLanguageScope).
            var words = db.VocabularyWords.InLanguage(await TargetLanguageScope.ForOwnerAsync(db, owner, cancellationToken));
            var changes = await db.VocabularyStageChanges.AsNoTracking()
                .Where(change => change.UserProfileId == owner && change.ChangedAt >= dayStartUtc
                    && words.Any(word => word.Id == change.VocabularyWordId && word.UserProfileId == owner))
                .Select(change => new { change.VocabularyWordId, change.FromStage, change.ToStage, change.ChangedAt })
                .ToListAsync(cancellationToken);
            // The owner may have changed while this read: another owner's counts are never kept.
            if (!TryCurrentUser(out var current) || current != owner)
                return;
            _studyToday = Today(changes.Select(change =>
                (change.VocabularyWordId, change.FromStage, change.ToStage, change.ChangedAt)));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Native Study day counts could not be read.");
            _studyToday = null;
        }
        try
        {
            var language = _targetLanguage ?? string.Empty;
            // More than are shown: the current choice is left out of the list.
            var rows = await db.SelfStudyRecents.AsNoTracking()
                .Where(row => row.UserProfileId == owner && row.Language == language)
                .OrderByDescending(row => row.LastStudiedAt)
                .Take(RecentShown + 1)
                .ToListAsync(cancellationToken);
            if (!TryCurrentUser(out var current) || current != owner)
                return;
            _recentSelfStudy = [.. rows.Select(row => new NativeSelfStudyRecent(
                row.Id, [.. row.ResourceIdList], row.SkillId, row.LastStudiedAt))];
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Native Study recent combinations could not be read.");
            _recentSelfStudy = [];
        }
    }

    /// <summary>
    /// Today's counts from the day's stage changes: a word counts by where the day took it, from
    /// its stage before its first change today to its stage after its last.
    /// </summary>
    public static NativeStudyToday Today(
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
    /// Records that an activity started with the Self study choice (the combination then enters
    /// Recent, or moves to its top). Only the owner's own resources and skill are recorded; the
    /// launch already validated them. A failure is logged and does not stop the activity.
    /// </summary>
    public async Task RecordSelfStudyAsync(NativeQuizLaunch selection, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(selection);
        if (!ShowsBothFocuses || !TryCurrentUser(out var owner) || owner != selection.UserId)
            return;
        var resources = selection.ResourceIds.IsDefault ? [] : selection.ResourceIds.ToArray();
        if (resources.Length == 0 && string.IsNullOrWhiteSpace(selection.SkillId))
            return;
        try
        {
            using var lease = plans.ForOwner(owner);
            var db = lease.Database;
            var language = await db.UserProfiles.AsNoTracking()
                .Where(profile => profile.Id == owner)
                .Select(profile => profile.TargetLanguage)
                .SingleOrDefaultAsync(cancellationToken);
            if (string.IsNullOrWhiteSpace(language) || !TryCurrentUser(out var current) || current != owner)
                return;
            var id = SyncIds.SelfStudyRecent(owner, language, resources, selection.SkillId);
            var stored = SyncIds.SelfStudyResourceIds(resources);
            var skill = string.IsNullOrWhiteSpace(selection.SkillId) ? null : selection.SkillId.Trim();
            var now = DateTime.UtcNow;
            var row = await db.SelfStudyRecents.SingleOrDefaultAsync(
                recent => recent.Id == id && recent.UserProfileId == owner, cancellationToken);
            if (row is null)
            {
                db.SelfStudyRecents.Add(new SelfStudyRecent
                {
                    Id = id,
                    UserProfileId = owner,
                    Language = language.Trim(),
                    ResourceIds = stored,
                    SkillId = skill,
                    LastStudiedAt = now,
                    CreatedAt = now,
                });
            }
            else
            {
                row.LastStudiedAt = now;
            }
            await db.SaveChangesAsync(cancellationToken);
            if (!TryCurrentUser(out current) || current != owner || _stateOwner != owner
                || !string.Equals(language.Trim(), _targetLanguage?.Trim(), StringComparison.Ordinal))
                return;
            // The list shows it at once; the next load reads the same from the table.
            var studied = new NativeSelfStudyRecent(
                id, [.. stored.Split(',', StringSplitOptions.RemoveEmptyEntries)], skill, now);
            _recentSelfStudy = [studied, .. _recentSelfStudy.Where(recent => recent.Id != id).Take(RecentShown)];
            SetState(_state, owner);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Native Study could not record the Self study combination.");
        }
    }

    /// <summary>
    /// A Recent row tapped: its combination becomes the Self study choice and Self study the
    /// focus. Resources or a skill the owner no longer has are left out by the choice's own
    /// reconciliation.
    /// </summary>
    public NativeDashboardState SelectRecent(string recentId)
    {
        if (!TryCurrentUser(out var owner) || _stateOwner != owner
            || _recentSelfStudy.FirstOrDefault(row => row.Id == recentId) is not { } recent)
            return State;
        SetMode(NativeDashboardMode.ChooseOwn);
        return SelectChooseOwn(recent.ResourceIds, recent.SkillId);
    }
}
