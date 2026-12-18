using System.Collections.Immutable;
using Microsoft.Extensions.Logging;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Services.Progress;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native;

// The Study screen's day data (Study dashboard redesign): what today's study changed,
// for the header, and the Self study combinations studied before, for the Recent list.
public sealed partial class NativeDashboardPresenter
{
    /// <summary>How many Recent rows the Study screen shows.</summary>
    public const int RecentShown = StudyBoardRules.RecentShown;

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
            var today = await StudyDayData.ReadTodayAsync(db, owner, dayStartUtc, cancellationToken);
            // The owner may have changed while this read: another owner's counts are never kept.
            if (!TryCurrentUser(out var current) || current != owner)
                return;
            _studyToday = new(today.Known, today.MovedUp);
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
            // More than are shown: the current choice is left out of the list.
            var rows = await StudyDayData.ReadRecentAsync(db, owner, _targetLanguage, RecentShown + 1, cancellationToken);
            if (!TryCurrentUser(out var current) || current != owner)
                return;
            _recentSelfStudy = [.. rows.Select(row => new NativeSelfStudyRecent(
                row.Id, row.ResourceIds, row.SkillId, row.LastStudiedAt))];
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

    /// <summary>Today's counts from the day's stage changes (<see cref="StudyDayData.Today"/>).</summary>
    public static NativeStudyToday Today(
        IEnumerable<(string WordId, VocabularyStage From, VocabularyStage To, DateTime At)> changes)
    {
        var today = StudyDayData.Today(changes);
        return new(today.Known, today.MovedUp);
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
            // The same write as every other client's (StudyDayData), so the combination reaches
            // the owner's Recent list everywhere.
            var recorded = await StudyDayData.RecordSelfStudyAsync(
                lease.Database, owner, resources, selection.SkillId, DateTime.UtcNow, cancellationToken);
            if (recorded is not { } stored)
                return;
            var (entry, language) = stored;
            if (!TryCurrentUser(out var current) || current != owner || _stateOwner != owner
                || !string.Equals(language, _targetLanguage?.Trim(), StringComparison.Ordinal))
                return;
            // The list shows it at once; the next load reads the same from the table.
            var studied = new NativeSelfStudyRecent(entry.Id, entry.ResourceIds, entry.SkillId, entry.LastStudiedAt);
            _recentSelfStudy = [studied, .. _recentSelfStudy.Where(recent => recent.Id != entry.Id).Take(RecentShown)];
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
