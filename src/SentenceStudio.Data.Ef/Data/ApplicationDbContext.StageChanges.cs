using Microsoft.EntityFrameworkCore;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Data;

// Every save of a word's progress that changes its stage writes a VocabularyStageChange (Study
// dashboard redesign). Here rather than at each caller, so answers, Known marks,
// resets and imports through EF are all counted.
public partial class ApplicationDbContext
{
    // Called from the save overrides (ApplicationDbContext.VocabularyOwnership.cs).
    private List<VocabularyStageChange> RecordStageChanges() => RecordStageChanges(
        ids => VocabularyProgresses.AsNoTracking().Where(row => ids.Contains(row.Id)).Select(StoredStageOf).ToList(),
        owner => UserProfiles.AsNoTracking().Where(profile => profile.Id == owner)
            .Select(profile => (LearningMode?)profile.LearningMode).FirstOrDefault() ?? LearningMode.LearnerLed);

    private async Task<List<VocabularyStageChange>> RecordStageChangesAsync(CancellationToken cancellationToken)
    {
        var tracked = ChangedProgress();
        if (tracked.Count == 0)
            return [];
        var ids = tracked.Where(entry => entry.State == EntityState.Modified).Select(entry => entry.Entity.Id).ToList();
        var stored = ids.Count == 0 ? []
            : await VocabularyProgresses.AsNoTracking().Where(row => ids.Contains(row.Id))
                .Select(StoredStageOf).ToListAsync(cancellationToken);
        var modes = new Dictionary<string, LearningMode>(StringComparer.Ordinal);
        foreach (var owner in tracked.Select(entry => entry.Entity.UserId).Where(id => !string.IsNullOrEmpty(id)).Distinct())
            modes[owner!] = await this.GetLearningModeAsync(owner, cancellationToken);
        var added = AddStageChanges(tracked, stored, owner => modes.GetValueOrDefault(owner, LearningMode.LearnerLed));
        if (_madeAt is { } madeAt)
            await TimeAsMadeAsync(added, madeAt, cancellationToken);
        return added;
    }

    private DateTime? _madeAt;

    /// <summary>
    /// Saves what the learner did earlier on a device (a synced answer or mark): its stage changes take that
    /// time (<see cref="VocabularyStageChange.ChangedAt"/>), not the time it arrived.
    /// </summary>
    public async Task<int> SaveMadeAtAsync(DateTime madeAt, CancellationToken cancellationToken = default)
    {
        _madeAt = madeAt;
        try
        {
            return await SaveChangesAsync(cancellationToken);
        }
        finally
        {
            _madeAt = null;
        }
    }

    // A word's changes are read in the order of their times and each begins where the one before ended, so
    // one that arrives late comes just after the last. PostgreSQL keeps microseconds.
    private async Task TimeAsMadeAsync(List<VocabularyStageChange> added, DateTime madeAt, CancellationToken cancellationToken)
    {
        if (added.Count == 0)
            return;
        var owner = added[0].UserProfileId;
        var words = added.Select(change => change.VocabularyWordId).Distinct().ToList();
        var last = await VocabularyStageChanges.AsNoTracking()
            .Where(change => change.UserProfileId == owner && words.Contains(change.VocabularyWordId))
            .GroupBy(change => change.VocabularyWordId).Select(word => new { Id = word.Key, At = word.Max(change => change.ChangedAt) })
            .ToDictionaryAsync(word => word.Id, word => word.At, cancellationToken);
        var made = UtcInstantModelConfiguration.ToUtcInstant(madeAt);
        made = made.AddTicks(-(made.Ticks % TimeSpan.TicksPerMicrosecond));
        foreach (var change in added)
        {
            var at = last.TryGetValue(change.VocabularyWordId, out var before) && UtcInstantModelConfiguration.ToUtcInstant(before) is var previous && made <= previous
                ? previous.AddMicroseconds(1) : made;
            if (at < change.ChangedAt)
                change.ChangedAt = at;
        }
    }

    // A save that failed leaves the progress changes tracked for a retry; the stage changes it
    // added are taken back, so the retry records them once.
    private void ForgetStageChanges(List<VocabularyStageChange> recorded)
    {
        foreach (var change in recorded)
            Entry(change).State = EntityState.Detached;
    }

    /// <summary>The stage the Study screen counts a word at.</summary>
    public static VocabularyStage StageOf(LearningMode mode, VerificationStatus mark, float masteryScore,
        int productionInStreak, int totalAttempts) =>
        VocabularyKnownRule.StageOf(mode, mark, masteryScore, productionInStreak, totalAttempts);

    private sealed record StoredStage(
        string Id, VerificationStatus Mark, float MasteryScore, int ProductionInStreak, int TotalAttempts);

    private static readonly System.Linq.Expressions.Expression<Func<VocabularyProgress, StoredStage>> StoredStageOf =
        row => new StoredStage(row.Id, row.VerificationState, row.MasteryScore, row.ProductionInStreak, row.TotalAttempts);

    /// <summary>
    /// False on a context whose saves move progress between rows rather than record learning (a
    /// duplicate merge or its undo, the device's fold of a synced row): those saves write no stage
    /// change. Set it only on a context made for that one operation.
    /// </summary>
    public bool RecordsStageChanges { get; set; } = true;

    private List<Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry<VocabularyProgress>> ChangedProgress() =>
        !RecordsStageChanges ? []
        : [.. ChangeTracker.Entries<VocabularyProgress>()
            .Where(entry => entry.State is EntityState.Added or EntityState.Modified)];

    private List<VocabularyStageChange> RecordStageChanges(
        Func<List<string>, List<StoredStage>> readStored, Func<string, LearningMode> readMode)
    {
        var tracked = ChangedProgress();
        if (tracked.Count == 0)
            return [];
        var ids = tracked.Where(entry => entry.State == EntityState.Modified).Select(entry => entry.Entity.Id).ToList();
        var stored = ids.Count == 0 ? [] : readStored(ids);
        var modes = new Dictionary<string, LearningMode>(StringComparer.Ordinal);
        return AddStageChanges(tracked, stored, owner =>
        {
            if (!modes.TryGetValue(owner, out var mode))
                modes[owner] = mode = readMode(owner);
            return mode;
        });
    }

    // The stage before is read from the database, not the tracked original values: a row
    // attached with Update() (VocabularyProgressRepository.SaveAsync) carries none.
    private List<VocabularyStageChange> AddStageChanges(
        List<Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry<VocabularyProgress>> tracked,
        List<StoredStage> stored, Func<string, LearningMode> modeOf)
    {
        var added = new List<VocabularyStageChange>();
        var before = stored.ToDictionary(row => row.Id, StringComparer.Ordinal);
        var now = DateTime.UtcNow;
        foreach (var entry in tracked)
        {
            var progress = entry.Entity;
            if (string.IsNullOrEmpty(progress.UserId) || string.IsNullOrEmpty(progress.VocabularyWordId))
                continue;
            var mode = modeOf(progress.UserId);
            var from = entry.State == EntityState.Modified && before.TryGetValue(progress.Id, out var old)
                ? StageOf(mode, old.Mark, old.MasteryScore, old.ProductionInStreak, old.TotalAttempts)
                : VocabularyStage.New;
            var to = StageOf(mode, progress.VerificationState, progress.MasteryScore,
                progress.ProductionInStreak, progress.TotalAttempts);
            if (from == to)
                continue;
            var change = new VocabularyStageChange
            {
                Id = Guid.NewGuid().ToString("N"),
                UserProfileId = progress.UserId,
                VocabularyWordId = progress.VocabularyWordId,
                FromStage = from,
                ToStage = to,
                ChangedAt = now,
            };
            VocabularyStageChanges.Add(change);
            added.Add(change);
        }
        return added;
    }
}
