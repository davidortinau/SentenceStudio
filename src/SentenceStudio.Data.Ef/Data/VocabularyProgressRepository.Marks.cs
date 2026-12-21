using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace SentenceStudio.Data;

/// <summary>
/// The learner's marks (docs/known-words-plan.md): Mark Known, Practice again and Start over, for
/// one word or many in one save. Only words recorded to the learner are touched (the one ownership
/// rule); an absent learner writes nothing.
/// </summary>
public partial class VocabularyProgressRepository
{
    /// <summary>The learner's mode, from their own profile.</summary>
    public async Task<LearningMode> GetLearningModeAsync(string userId = "", CancellationToken ct = default)
    {
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.GetLearningModeAsync(string.IsNullOrEmpty(userId) ? ActiveUserId : userId, ct);
    }

    /// <summary>
    /// Applies <paramref name="action"/> to each of <paramref name="wordIds"/> that is the
    /// learner's own word, creating its progress row when it has none. Mark Known is refused in
    /// Practice-led, where marks are not read. Practice again changes only words that are Known.
    /// Words that are not the learner's are left out.
    /// </summary>
    public async Task<VocabularyMarkResult> ApplyLearnerActionAsync(
        IReadOnlyCollection<string> wordIds, VocabularyLearnerAction action, string userId = "",
        CancellationToken ct = default)
    {
        var owner = string.IsNullOrEmpty(userId) ? ActiveUserId : userId;
        var ids = wordIds.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal).ToArray();
        if (string.IsNullOrEmpty(owner) || ids.Length == 0)
        {
            _logger.LogWarning("ApplyLearnerActionAsync called without a learner or a word; nothing written.");
            return VocabularyMarkResult.Refused("Vocabulary_MarkRefusedNotYours");
        }

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var result = await ApplyLearnerActionAsync(db, ids, action, owner, _logger, ct);
        if (result.RefusalKey is not null)
            return result;
        await db.SaveChangesAsync(ct);
        _syncService?.TriggerSyncAsync().ConfigureAwait(false);
        _logger.LogInformation("Learner action {Action} applied to {Count} of {Asked} words.",
            action, result.Changed, ids.Length);
        return result;
    }

    /// <summary>
    /// <see cref="ApplyLearnerActionAsync(IReadOnlyCollection{string}, VocabularyLearnerAction, string, CancellationToken)"/>
    /// in the caller's context, without saving: the device sync endpoint applies a synced mark in
    /// the transaction that records the change. Tracks the changed progress rows on
    /// <paramref name="db"/>; a refusal tracks nothing.
    /// </summary>
    /// <param name="madeAt">
    /// When the learner made the mark on a device (a synced mark), else now. A synced mark is older
    /// than a row's mark made after it, on another device or the web, and leaves that row as it is:
    /// between two marks the later one stands, whichever arrives last. When that is so for every
    /// word, <see cref="VocabularyMarkResult.Changed"/> is 0 with no refusal key.
    /// </param>
    public static async Task<VocabularyMarkResult> ApplyLearnerActionAsync(ApplicationDbContext db,
        IReadOnlyCollection<string> wordIds, VocabularyLearnerAction action, string owner, ILogger logger,
        CancellationToken ct = default, DateTime? madeAt = null)
    {
        var ids = wordIds.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal).ToArray();
        if (string.IsNullOrEmpty(owner) || ids.Length == 0)
            return VocabularyMarkResult.Refused("Vocabulary_MarkRefusedNotYours");
        if (action == VocabularyLearnerAction.MarkKnown
            && await db.GetLearningModeAsync(owner, ct) != LearningMode.LearnerLed)
        {
            logger.LogWarning("Mark Known refused: the learner is in Practice-led, where marks are not read.");
            return VocabularyMarkResult.Refused("Vocabulary_MarkKnownPracticeLed");
        }

        var owned = await db.VocabularyWords.AsNoTracking().OwnedBy(owner)
            .Where(word => ids.Contains(word.Id))
            .Select(word => word.Id)
            .ToListAsync(ct);
        if (owned.Count == 0)
        {
            logger.LogWarning("ApplyLearnerActionAsync: none of {Count} words is the learner's own; nothing written.", ids.Length);
            return VocabularyMarkResult.Refused("Vocabulary_MarkRefusedNotYours");
        }

        // A word can hold more than one of the learner's progress rows until sync reconciles
        // them; each gets the same mark, so every reader agrees.
        var rows = (await db.VocabularyProgresses
                .Where(progress => progress.UserId == owner && owned.Contains(progress.VocabularyWordId))
                .ToListAsync(ct))
            .ToLookup(progress => progress.VocabularyWordId, StringComparer.Ordinal);
        var now = DateTime.UtcNow;
        // A device clock ahead of the server's would otherwise outrank every later web mark.
        var at = madeAt is { } made && Utc(made) < now ? Utc(made) : now;
        var mode = await db.GetLearningModeAsync(owner, ct);
        var changed = 0;
        var superseded = 0;
        foreach (var wordId in owned)
        {
            var existing = rows[wordId].ToList();
            if (madeAt is not null && existing.Count > 0 && existing.All(progress => HasMarkAfter(progress, at)))
            {
                superseded++;
                continue;
            }
            // Practice again is for a Known word: on any other it would raise or lower a score
            // practice earned (a new word to typing level, a strong one down to it).
            if (action == VocabularyLearnerAction.PracticeAgain
                && !existing.Any(progress => VocabularyKnownRule.IsKnown(progress, mode)))
                continue;
            changed++;
            if (existing.Count == 0)
            {
                var created = new VocabularyProgress
                {
                    VocabularyWordId = wordId, UserId = owner, FirstSeenAt = at, LastPracticedAt = at,
                    CreatedAt = now, UpdatedAt = now, ReviewInterval = 1, EaseFactor = 2.5f,
                };
                db.VocabularyProgresses.Add(created);
                existing.Add(created);
            }
            foreach (var progress in existing.Where(progress => madeAt is null || !HasMarkAfter(progress, at)))
            {
                switch (action)
                {
                    case VocabularyLearnerAction.MarkKnown:
                        VocabularyKnownMarks.MarkKnown(progress, at);
                        break;
                    case VocabularyLearnerAction.PracticeAgain:
                        VocabularyKnownMarks.PracticeAgain(progress, at);
                        break;
                    default:
                        VocabularyKnownMarks.StartOver(progress, at);
                        break;
                }
            }
        }
        if (superseded > 0)
        {
            logger.LogInformation("{Action} made before a later mark on {Count} words; the later mark stands.",
                action, superseded);
            return new VocabularyMarkResult(changed, Superseded: superseded);
        }
        if (changed == 0)
        {
            logger.LogInformation("Practice again asked for {Count} words, none of them Known; nothing written.", ids.Length);
            return VocabularyMarkResult.Refused("Vocabulary_PracticeAgainNotKnown");
        }
        return new VocabularyMarkResult(changed);
    }

    /// <summary>Whether the row holds a mark (a learner's, or the stamp of a word grown back) made after <paramref name="at"/>.</summary>
    private static bool HasMarkAfter(VocabularyProgress progress, DateTime at) =>
        (progress.IsUserDeclared || VocabularyKnownRule.IsMark(progress.VerificationState))
        && progress.UserDeclaredAt is { } declared && Utc(declared) > at;

    // PostgreSQL's timestamptz can read back as local time under the legacy Npgsql switch.
    private static DateTime Utc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
    };
}
