using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SentenceStudio.Services.Plans;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Data;

public partial class VocabularyProgressRepository : SentenceStudio.Application.Vocabulary.IVocabularyQueries,
    SentenceStudio.Data.Stores.IVocabularyProgressStore
{
    private readonly IServiceProvider _serviceProvider;
    private readonly ISyncService? _syncService;
    private readonly ILogger<VocabularyProgressRepository> _logger;
    private readonly SentenceStudio.Abstractions.IPreferencesService? _preferences;

    public VocabularyProgressRepository(IServiceProvider serviceProvider, ILogger<VocabularyProgressRepository> logger, ISyncService? syncService = null)
    {
        _serviceProvider = serviceProvider;
        _logger = logger;
        _syncService = syncService;
        _preferences = serviceProvider.GetService<SentenceStudio.Abstractions.IPreferencesService>();
    }

    private string ActiveUserId => _preferences?.Get("active_profile_id", string.Empty) ?? string.Empty;

    public async Task<List<VocabularyProgress>> ListAsync()
    {
        var userId = ActiveUserId;
        if (string.IsNullOrEmpty(userId))
        {
            _logger.LogWarning("VocabularyProgressRepository.ListAsync called without an active user — returning empty result to prevent cross-tenant data leak.");
            return new List<VocabularyProgress>();
        }

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        // Progress follows its word: only the learner's own words (the one ownership rule).
        return await db.VocabularyProgresses
            .Include(vp => vp.VocabularyWord)
            .Include(vp => vp.LearningContexts)
            .Where(vp => vp.UserId == userId && db.VocabularyWords.Any(w => w.Id == vp.VocabularyWordId && w.UserProfileId == userId))
            .ToListAsync();
    }

    public async Task<VocabularyProgress?> GetByWordIdAndUserIdAsync(string vocabularyWordId, string userId)
    {
        if (string.IsNullOrEmpty(userId))
            userId = !string.IsNullOrEmpty(ActiveUserId) ? ActiveUserId : string.Empty;

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.VocabularyProgresses
            .Include(vp => vp.VocabularyWord)
            .Include(vp => vp.LearningContexts)
                .ThenInclude(lc => lc.LearningResource)
            .FirstOrDefaultAsync(vp => vp.VocabularyWordId == vocabularyWordId && vp.UserId == userId);
    }

    public async Task<VocabularyProgress?> GetByWordIdAsync(string vocabularyWordId)
    {
        var userId = ActiveUserId;
        if (string.IsNullOrEmpty(userId))
        {
            _logger.LogWarning("VocabularyProgressRepository.GetByWordIdAsync called without an active user — returning null to prevent cross-tenant data leak.");
            return null;
        }

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.VocabularyProgresses
            .Include(vp => vp.VocabularyWord)
            .Include(vp => vp.LearningContexts)
                .ThenInclude(lc => lc.LearningResource)
            .Where(vp => vp.VocabularyWordId == vocabularyWordId)
            .Where(vp => vp.UserId == userId)
            .FirstOrDefaultAsync();
    }

    /// <summary>
    /// Get progress for specific vocabulary word IDs with batching
    /// OPTIMIZATION: Batches queries to avoid SQLite's 999 parameter limit
    /// WARNING: Returns rows for ALL users. Callers on multi-tenant surfaces
    /// MUST post-filter by UserId or use GetByWordIdsForUserAsync instead.
    /// </summary>
    public async Task<List<VocabularyProgress>> GetByWordIdsAsync(List<string> vocabularyWordIds)
    {
        if (!vocabularyWordIds.Any())
            return new List<VocabularyProgress>();

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        // OPTIMIZATION: SQLite has a limit of 999 parameters per query
        // Batch queries in chunks of 500 to stay well below the limit
        const int BATCH_SIZE = 500;
        var results = new List<VocabularyProgress>();

        for (int i = 0; i < vocabularyWordIds.Count; i += BATCH_SIZE)
        {
            var batch = vocabularyWordIds.Skip(i).Take(BATCH_SIZE).ToList();
            var batchResults = await db.VocabularyProgresses
                .Include(vp => vp.VocabularyWord)
                .Include(vp => vp.LearningContexts)
                    .ThenInclude(lc => lc.LearningResource)
                .Where(vp => batch.Contains(vp.VocabularyWordId))
                .ToListAsync();

            results.AddRange(batchResults);
        }

        return results;
    }

    /// <summary>
    /// Get progress for specific vocabulary word IDs scoped to the active user.
    /// Tenant-safe: resolves ActiveUserId and returns an empty list when no user
    /// is available (never falls through to an unfiltered query, never throws on
    /// an unresolved user). The underlying EF query can still surface transient
    /// DB errors — callers on the Blazor circuit must guard accordingly.
    /// OPTIMIZATION: Batches queries to avoid SQLite's 999 parameter limit.
    /// </summary>
    public async Task<List<VocabularyProgress>> GetByWordIdsForUserAsync(List<string> vocabularyWordIds, string? userId = null)
    {
        userId ??= ActiveUserId;
        if (string.IsNullOrEmpty(userId))
        {
            _logger.LogWarning("VocabularyProgressRepository.GetByWordIdsForUserAsync called without an active user — returning empty list to prevent cross-tenant data leak.");
            return new List<VocabularyProgress>();
        }

        if (!vocabularyWordIds.Any())
            return new List<VocabularyProgress>();

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        const int BATCH_SIZE = 500;
        var results = new List<VocabularyProgress>();

        for (int i = 0; i < vocabularyWordIds.Count; i += BATCH_SIZE)
        {
            var batch = vocabularyWordIds.Skip(i).Take(BATCH_SIZE).ToList();
            var batchResults = await db.VocabularyProgresses
                .Include(vp => vp.VocabularyWord)
                .Include(vp => vp.LearningContexts)
                    .ThenInclude(lc => lc.LearningResource)
                .Where(vp => vp.UserId == userId && db.VocabularyWords.Any(w => w.Id == vp.VocabularyWordId && w.UserProfileId == userId))
                .Where(vp => batch.Contains(vp.VocabularyWordId))
                .ToListAsync();

            results.AddRange(batchResults);
        }

        return results;
    }

    /// <summary>
    /// Get ALL progress records for a user efficiently
    /// OPTIMIZATION: Use this instead of GetByWordIdsAsync when loading all vocabulary
    /// Avoids massive WHERE IN clauses by loading everything in one query
    /// </summary>
    public async Task<List<VocabularyProgress>> GetAllForUserAsync(string userId = "")
    {
        if (string.IsNullOrEmpty(userId)) userId = !string.IsNullOrEmpty(ActiveUserId) ? ActiveUserId : string.Empty;
        if (string.IsNullOrEmpty(userId))
            return new List<VocabularyProgress>();
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        // Progress follows its word: only the learner's own words (the one ownership rule).
        return await db.VocabularyProgresses
            .AsNoTracking()
            .Where(vp => vp.UserId == userId && db.VocabularyWords.Any(w => w.Id == vp.VocabularyWordId && w.UserProfileId == userId))
            .ToListAsync();
    }

    public async Task<VocabularyProgress> GetOrCreateAsync(string vocabularyWordId)
    {
        var existing = await GetByWordIdAsync(vocabularyWordId);
        if (existing != null)
        {
            return existing;
        }

        var newProgress = new VocabularyProgress
        {
            VocabularyWordId = vocabularyWordId,
            FirstSeenAt = DateTime.UtcNow,
            LastPracticedAt = DateTime.UtcNow,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        return await SaveAsync(newProgress);
    }

    public async Task<VocabularyProgress> SaveAsync(VocabularyProgress item)
    {
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        try
        {
            item.UpdatedAt = DateTime.UtcNow;

            // Auto-set UserId for new items if not already set
            if (string.IsNullOrEmpty(item.UserId) && !string.IsNullOrEmpty(ActiveUserId))
                item.UserId = ActiveUserId;

            var existsInDb = await db.VocabularyProgresses.AnyAsync(x => x.Id == item.Id);

            if (existsInDb)
            {
                // For updates, detach any tracked navigation properties to avoid conflicts
                if (item.VocabularyWord != null)
                {
                    db.Entry(item.VocabularyWord).State = EntityState.Detached;
                    item.VocabularyWord = null;
                }

                if (item.LearningContexts?.Any() == true)
                {
                    foreach (var context in item.LearningContexts)
                    {
                        db.Entry(context).State = EntityState.Detached;
                    }
                    item.LearningContexts.Clear();
                }

                db.VocabularyProgresses.Update(item);
            }
            else
            {
                db.VocabularyProgresses.Add(item);
            }

            await db.SaveChangesAsync();

            _syncService?.TriggerSyncAsync().ConfigureAwait(false);

            return item;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error occurred in SaveAsync");
            throw;
        }
    }

    public async Task<int> DeleteAsync(VocabularyProgress item)
    {
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        try
        {
            db.VocabularyProgresses.Remove(item);
            int result = await db.SaveChangesAsync();

            _syncService?.TriggerSyncAsync().ConfigureAwait(false);

            return result;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error occurred in DeleteAsync");
            return -1;
        }
    }

    // ===== PHASE 1 OPTIMIZATION: SQL-LEVEL AGGREGATION QUERIES =====

    /// <summary>
    /// Get vocabulary summary counts using efficient SQL aggregation
    /// </summary>
    public async Task<(int New, int Learning, int Familiar, int Review, int Known)> GetVocabSummaryCountsAsync(string userId = "")
    {
        if (string.IsNullOrEmpty(userId)) userId = !string.IsNullOrEmpty(ActiveUserId) ? ActiveUserId : string.Empty;
        if (string.IsNullOrEmpty(userId))
        {
            _logger.LogWarning("GetVocabSummaryCountsAsync called with no active userId — returning empty counts");
            return (0, 0, 0, 0, 0);
        }
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        // Only words in the learner's target language count (TargetLanguageScope).
        var words = db.VocabularyWords.InLanguage(await TargetLanguageQueries.ForOwnerAsync(db, userId));

        // Count the learner's own words (the one ownership rule) that their resources link.
        var totalVocabWords = await db.Set<ResourceVocabularyMapping>()
            .Where(rvm => db.Set<LearningResource>()
                .Where(lr => lr.UserProfileId == userId)
                .Select(lr => lr.Id)
                .Contains(rvm.ResourceId)
                && words.Any(w => w.Id == rvm.VocabularyWordId && w.UserProfileId == userId))
            .Select(rvm => rvm.VocabularyWordId)
            .Distinct()
            .CountAsync();

        // PHASE 2: Load progress records for words that have been practiced
        // Apply reachability filter: only count progress for words still mapped to one of
        // this user's resources. Without this, orphan VocabularyProgress rows (e.g. left
        // over from a deleted resource) inflate Learning/Review/Known counts and skew
        // wordsNeverSeen math. See the Brot incident.
        var allProgress = await db.VocabularyProgresses
            .Where(vp => vp.UserId == userId
                && words.Any(w => w.Id == vp.VocabularyWordId && w.UserProfileId == userId)
                && db.Set<ResourceVocabularyMapping>().Any(rvm =>
                    rvm.VocabularyWordId == vp.VocabularyWordId
                    && db.Set<LearningResource>().Any(lr =>
                        lr.Id == rvm.ResourceId && lr.UserProfileId == userId)))
            .Select(vp => new
            {
                vp.TotalAttempts,
                vp.MasteryScore,
                vp.ProductionInStreak,
                vp.NextReviewDate,
                vp.VerificationState
            })
            .ToListAsync();

        // Due means due by the last instant of the learner's local day, as the plan and Daily Review
        // count it, so the Review tile and Daily Review agree for a word due later today.
        var now = scope.ServiceProvider.GetRequiredService<IPlanDateContext>().DueCutoffUtc();
        // The one Known rule with the learner's mode (docs/known-words-plan.md). A Known word is
        // in no other tile, practised or not; Familiar is no longer a status (always 0).
        var mode = await db.GetLearningModeAsync(userId);
        var rows = allProgress.Select(p => new
        {
            p.TotalAttempts, p.NextReviewDate,
            Known = VocabularyKnownRule.IsKnown(mode, p.VerificationState, p.MasteryScore,
                p.ProductionInStreak, p.TotalAttempts)
        }).ToList();

        var learning = rows.Count(p => !p.Known && p.TotalAttempts > 0
            && (p.NextReviewDate == null || p.NextReviewDate > now));
        var review = rows.Count(p => !p.Known && p.NextReviewDate != null && p.NextReviewDate <= now);
        var known = rows.Count(p => p.Known);

        // "New" = never practised and not Known (no progress record, or one with 0 attempts)
        var newFromProgress = rows.Count(p => !p.Known && p.TotalAttempts == 0
            && !(p.NextReviewDate != null && p.NextReviewDate <= now));
        var wordsNeverSeen = totalVocabWords - rows.Count;
        var newCount = wordsNeverSeen + newFromProgress;

        return (newCount, learning, 0, review, known);
    }

    /// <summary>
    /// Get 7-day success rate using efficient SQL aggregation
    /// </summary>
    public async Task<double> GetSuccessRate7dAsync(string userId = "")
    {
        if (string.IsNullOrEmpty(userId)) userId = !string.IsNullOrEmpty(ActiveUserId) ? ActiveUserId : string.Empty;
        if (string.IsNullOrEmpty(userId))
            return 0; // No learner: nothing is read (fail closed).
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var sevenDaysAgo = DateTime.UtcNow.AddDays(-7);
        // Practice of words in the learner's target language only (TargetLanguageScope).
        var words = db.VocabularyWords.InLanguage(await TargetLanguageQueries.ForOwnerAsync(db, userId));
        var recent = await db.VocabularyProgresses
            .Where(vp => vp.UserId == userId && vp.LastPracticedAt >= sevenDaysAgo
                && words.Any(w => w.Id == vp.VocabularyWordId && w.UserProfileId == userId))
            .GroupBy(vp => 1)
            .Select(g => new
            {
                TotalCorrect = g.Sum(p => p.CorrectAttempts),
                TotalAttempts = g.Sum(p => p.TotalAttempts)
            })
            .FirstOrDefaultAsync();

        if (recent == null || recent.TotalAttempts == 0)
            return 0;

        return (double)recent.TotalCorrect / recent.TotalAttempts;
    }

    /// <summary>
    /// Get count of vocabulary words due for review based on SRS schedule.
    /// Excludes words that are already Known (MasteryScore >= 0.85 AND ProductionInStreak >= 2).
    /// REACHABILITY-SCOPED: only counts words reachable via a ResourceVocabularyMapping to a
    /// LearningResource owned by the same user. Without this filter, orphan progress rows
    /// (e.g. left behind when a resource was removed in the past) count as "due forever"
    /// and pollute plan generation. See the Brot incident.
    /// </summary>
    public async Task<int> GetDueVocabCountAsync(DateTime asOfDate, string userId = "")
    {
        if (string.IsNullOrEmpty(userId)) userId = !string.IsNullOrEmpty(ActiveUserId) ? ActiveUserId : string.Empty;
        if (string.IsNullOrEmpty(userId))
        {
            _logger.LogWarning("GetDueVocabCountAsync called without an active user — returning 0 to prevent cross-tenant data leak.");
            return 0;
        }
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        // Known words are never due (the one rule, with the learner's mode), and only words in the
        // learner's target language are (TargetLanguageScope).
        var notKnown = VocabularyKnownRule.IsNotKnownExpression(await db.GetLearningModeAsync(userId));
        var words = db.VocabularyWords.InLanguage(await TargetLanguageQueries.ForOwnerAsync(db, userId));
        var dueCount = await db.VocabularyProgresses
            .Where(notKnown)
            .Where(vp => vp.UserId == userId
                && vp.NextReviewDate <= asOfDate
                && words.Any(w => w.Id == vp.VocabularyWordId && w.UserProfileId == userId)
                && db.ResourceVocabularyMappings.Any(m =>
                    m.VocabularyWordId == vp.VocabularyWordId
                    && db.LearningResources.Any(r => r.Id == m.ResourceId && r.UserProfileId == userId)))
            .CountAsync();

        return dueCount;
    }

    /// <summary>
    /// Get vocabulary words due for review with word and resource details for planning.
    /// Excludes words that are already Known (MasteryScore >= 0.85 AND ProductionInStreak >= 2)
    /// so that the Today Plan focuses on words that still need active learning.
    /// REACHABILITY-SCOPED: only returns words reachable via a ResourceVocabularyMapping to a
    /// LearningResource owned by the same user. Symmetric with GetUnseenMappedVocabularyAsync
    /// below. Without this filter, orphan progress rows (e.g. words from a resource the user
    /// removed in the past) get picked into "due review" lists. See the Brot incident.
    /// </summary>
    public async Task<List<VocabularyProgress>> GetDueVocabularyAsync(DateTime asOfDate, string userId = "")
    {
        if (string.IsNullOrEmpty(userId)) userId = !string.IsNullOrEmpty(ActiveUserId) ? ActiveUserId : string.Empty;
        if (string.IsNullOrEmpty(userId))
        {
            _logger.LogWarning("GetDueVocabularyAsync called without an active user — returning empty result to prevent cross-tenant data leak.");
            return new List<VocabularyProgress>();
        }
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        // Known words are never due (the one rule, with the learner's mode), and only words in the
        // learner's target language are (TargetLanguageScope).
        var notKnown = VocabularyKnownRule.IsNotKnownExpression(await db.GetLearningModeAsync(userId));
        var words = db.VocabularyWords.InLanguage(await TargetLanguageQueries.ForOwnerAsync(db, userId));
        var dueWords = await db.VocabularyProgresses
            .Where(notKnown)
            .Include(vp => vp.VocabularyWord)
            .Include(vp => vp.LearningContexts)
                .ThenInclude(lc => lc.LearningResource)
            .Where(vp => vp.UserId == userId
                && vp.NextReviewDate <= asOfDate
                && words.Any(w => w.Id == vp.VocabularyWordId && w.UserProfileId == userId)
                && db.ResourceVocabularyMappings.Any(m =>
                    m.VocabularyWordId == vp.VocabularyWordId
                    && db.LearningResources.Any(r => r.Id == m.ResourceId && r.UserProfileId == userId)))
            .ToListAsync();

        return dueWords;
    }

    /// <summary>
    /// Get mapped vocabulary words that have no progress row for this user.
    /// Returned records are synthetic, untracked progress objects for plan preview only.
    /// </summary>
    public async Task<List<VocabularyProgress>> GetUnseenMappedVocabularyAsync(string userId = "", int limit = 15, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(userId)) userId = !string.IsNullOrEmpty(ActiveUserId) ? ActiveUserId : string.Empty;
        if (string.IsNullOrEmpty(userId))
        {
            _logger.LogWarning("GetUnseenMappedVocabularyAsync called without an active user — returning empty result to prevent cross-tenant data leak.");
            return new List<VocabularyProgress>();
        }

        if (limit <= 0)
            return new List<VocabularyProgress>();

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        // Only words in the learner's target language (TargetLanguageScope).
        var words = db.VocabularyWords.InLanguage(await TargetLanguageQueries.ForOwnerAsync(db, userId, ct));
        var candidates = await db.ResourceVocabularyMappings
            .Join(
                db.LearningResources.Where(resource => resource.UserProfileId == userId),
                mapping => mapping.ResourceId,
                resource => resource.Id,
                (mapping, resource) => new { mapping.ResourceId, mapping.VocabularyWordId })
            .Where(candidate => words.Any(word =>
                word.Id == candidate.VocabularyWordId && word.UserProfileId == userId))
            .Where(candidate => !db.VocabularyProgresses.Any(progress =>
                progress.UserId == userId && progress.VocabularyWordId == candidate.VocabularyWordId))
            .GroupBy(candidate => candidate.VocabularyWordId)
            .Select(group => new
            {
                VocabularyWordId = group.Key,
                ResourceId = group.Min(candidate => candidate.ResourceId)
            })
            .OrderBy(candidate => candidate.VocabularyWordId)
            .Take(limit)
            .ToListAsync(ct);

        if (candidates.Count == 0)
            return new List<VocabularyProgress>();

        var wordIds = candidates.Select(candidate => candidate.VocabularyWordId).ToList();
        var wordsById = await db.VocabularyWords
            .AsNoTracking()
            .OwnedBy(userId)
            .Where(word => wordIds.Contains(word.Id))
            .ToDictionaryAsync(word => word.Id, ct);

        var now = DateTime.UtcNow;
        var unseen = new List<VocabularyProgress>(candidates.Count);
        foreach (var candidate in candidates)
        {
            if (!wordsById.TryGetValue(candidate.VocabularyWordId, out var word))
                continue;

            var syntheticProgressId = $"unseen-{candidate.VocabularyWordId}";
            unseen.Add(new VocabularyProgress
            {
                Id = syntheticProgressId,
                VocabularyWordId = candidate.VocabularyWordId,
                UserId = userId,
                MasteryScore = 0f,
                TotalAttempts = 0,
                CorrectAttempts = 0,
                CurrentStreak = 0f,
                ProductionInStreak = 0,
                ReviewInterval = 1,
                EaseFactor = 2.5f,
                NextReviewDate = null,
                FirstSeenAt = now,
                LastPracticedAt = DateTime.MinValue,
                CreatedAt = now,
                UpdatedAt = now,
                VocabularyWord = word,
                LearningContexts = new List<VocabularyLearningContext>
                {
                    new()
                    {
                        Id = $"unseen-context-{candidate.VocabularyWordId}",
                        VocabularyProgressId = syntheticProgressId,
                        LearningResourceId = candidate.ResourceId,
                        Activity = "VocabularyReview",
                        InputMode = "Bootstrap",
                        LearnedAt = now,
                        CreatedAt = now,
                        UpdatedAt = now
                    }
                }
            });
        }

        return unseen;
    }

    /// <summary>
    /// Get aggregated progress for vocabulary words in a specific resource using SQL joins
    /// </summary>
    public async Task<ResourceProgressAggregation?> GetResourceProgressAggregationAsync(string resourceId, string userId = "")
    {
        if (string.IsNullOrEmpty(userId)) userId = !string.IsNullOrEmpty(ActiveUserId) ? ActiveUserId : string.Empty;
        if (string.IsNullOrEmpty(userId))
            return null; // No learner: nothing is read (fail closed).
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var result = await db.ResourceVocabularyMappings
            .Where(rvm => rvm.ResourceId == resourceId)
            .Join(
                db.VocabularyProgresses.Where(vp => vp.UserId == userId && db.VocabularyWords.Any(w => w.Id == vp.VocabularyWordId && w.UserProfileId == userId)),
                rvm => rvm.VocabularyWordId,
                vp => vp.VocabularyWordId,
                (rvm, vp) => vp
            )
            .GroupBy(vp => 1)
            .Select(g => new ResourceProgressAggregation
            {
                AverageMasteryScore = g.Average(p => p.MasteryScore),
                TotalAttempts = g.Sum(p => p.TotalAttempts),
                TotalCorrectAttempts = g.Sum(p => p.CorrectAttempts),
                KnownCount = g.Count(p => p.MasteryScore >= 0.85f && p.ProductionInStreak >= 2)
            })
            .FirstOrDefaultAsync();

        return result;
    }

    /// <summary>
    /// Get aggregated progress for multiple resources in one query
    /// </summary>
    public async Task<Dictionary<string, ResourceProgressAggregation>> GetMultipleResourceProgressAggregationsAsync(List<string> resourceIds, string userId = "")
    {
        if (string.IsNullOrEmpty(userId)) userId = !string.IsNullOrEmpty(ActiveUserId) ? ActiveUserId : string.Empty;
        if (string.IsNullOrEmpty(userId))
            return new Dictionary<string, ResourceProgressAggregation>(); // No learner: nothing is read (fail closed).
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var results = await db.ResourceVocabularyMappings
            .Where(rvm => resourceIds.Contains(rvm.ResourceId))
            .Join(
                db.VocabularyProgresses.Where(vp => vp.UserId == userId && db.VocabularyWords.Any(w => w.Id == vp.VocabularyWordId && w.UserProfileId == userId)),
                rvm => rvm.VocabularyWordId,
                vp => vp.VocabularyWordId,
                (rvm, vp) => new { rvm.ResourceId, Progress = vp }
            )
            .GroupBy(x => x.ResourceId)
            .Select(g => new
            {
                ResourceId = g.Key,
                Aggregation = new ResourceProgressAggregation
                {
                    AverageMasteryScore = g.Average(x => x.Progress.MasteryScore),
                    TotalAttempts = g.Sum(x => x.Progress.TotalAttempts),
                    TotalCorrectAttempts = g.Sum(x => x.Progress.CorrectAttempts),
                    KnownCount = g.Count(x => x.Progress.MasteryScore >= 0.8f)
                }
            })
            .ToDictionaryAsync(x => x.ResourceId, x => x.Aggregation);

        return results;
    }

    /// <summary>
    /// Get overall vocabulary progress aggregation (for skill progress calculation)
    /// </summary>
    public async Task<ResourceProgressAggregation?> GetOverallProgressAggregationAsync(string userId = "")
    {
        if (string.IsNullOrEmpty(userId)) userId = !string.IsNullOrEmpty(ActiveUserId) ? ActiveUserId : string.Empty;
        if (string.IsNullOrEmpty(userId))
            return null; // No learner: nothing is read (fail closed).
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        // The target language's words only, like every other count (TargetLanguageScope).
        var words = db.VocabularyWords.InLanguage(await TargetLanguageQueries.ForOwnerAsync(db, userId));
        var result = await db.VocabularyProgresses
            .Where(vp => vp.UserId == userId && words.Any(w => w.Id == vp.VocabularyWordId && w.UserProfileId == userId))
            .GroupBy(vp => 1)
            .Select(g => new ResourceProgressAggregation
            {
                AverageMasteryScore = g.Average(p => p.MasteryScore),
                TotalAttempts = g.Sum(p => p.TotalAttempts),
                TotalCorrectAttempts = g.Sum(p => p.CorrectAttempts),
                KnownCount = g.Count(p => p.MasteryScore >= 0.8f)
            })
            .FirstOrDefaultAsync();

        return result;
    }
}

/// <summary>
/// DTO for aggregated resource progress data
/// </summary>
public class ResourceProgressAggregation
{
    public double AverageMasteryScore { get; set; }
    public int TotalAttempts { get; set; }
    public int TotalCorrectAttempts { get; set; }
    public int KnownCount { get; set; }

    public double CorrectRate => TotalAttempts > 0 ? (double)TotalCorrectAttempts / TotalAttempts : 0;
}
