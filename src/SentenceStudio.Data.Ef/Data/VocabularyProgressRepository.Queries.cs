using SentenceStudio.Services.Plans;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SentenceStudio.Application.Vocabulary;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Data;

/// <summary>
/// The projection-only read side of a learner's vocabulary.
/// </summary>
/// <remarks>
/// <para>
/// Every query starts from <c>VocabularyProgress</c> and joins outward to <c>VocabularyWord</c>,
/// because a word row is shared content and the progress row is what makes it this learner's.
/// Starting from the word and filtering afterwards would let a guessed identifier reach a word the
/// learner has never met.
/// </para>
/// <para>
/// <see cref="GetProgressFactsAsync"/> deliberately carries no terms. A caller that reports how
/// much work is due should not be holding the answers to it, and the way to guarantee that is for
/// the terms never to be selected.
/// </para>
/// </remarks>
public partial class VocabularyProgressRepository
{
    public async Task<int> CountTrackedWordsAsync(
        string userProfileId,
        CancellationToken cancellationToken = default)
    {
        if (!HasWordOwner(userProfileId, nameof(CountTrackedWordsAsync)))
        {
            return 0;
        }

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        // Progress follows its word: only the learner's own words (the one ownership rule).
        return await db.VocabularyProgresses
            .AsNoTracking()
            .CountAsync(p => p.UserId == userProfileId && db.VocabularyWords.Any(w => w.Id == p.VocabularyWordId && w.UserProfileId == userProfileId), cancellationToken);
    }

    /// <summary>
    /// For each of the owner's resources asked about: how many of the owner's words it holds,
    /// and how many of those are Known by the one Known rule in the learner's mode. A resource
    /// that is not the owner's is left out; one with no words reads 0 of 0.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, ResourceWordStats>> GetResourceWordStatsAsync(
        string userProfileId, IReadOnlyCollection<string> resourceIds,
        CancellationToken cancellationToken = default)
    {
        if (!HasWordOwner(userProfileId, nameof(GetResourceWordStatsAsync)) || resourceIds.Count == 0)
            return new Dictionary<string, ResourceWordStats>(StringComparer.Ordinal);

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var ids = resourceIds.Distinct(StringComparer.Ordinal).ToArray();
        var owned = await db.LearningResources.AsNoTracking()
            .Where(resource => resource.UserProfileId == userProfileId && ids.Contains(resource.Id))
            .Select(resource => resource.Id)
            .ToListAsync(cancellationToken);
        if (owned.Count == 0)
            return new Dictionary<string, ResourceWordStats>(StringComparer.Ordinal);

        // Only words in the learner's target language count (TargetLanguageScope).
        var inLanguage = db.VocabularyWords.InLanguage(
            await TargetLanguageQueries.ForOwnerAsync(db, userProfileId, cancellationToken));
        var words = await db.ResourceVocabularyMappings.AsNoTracking()
            .Where(mapping => owned.Contains(mapping.ResourceId)
                && inLanguage.Any(word => word.Id == mapping.VocabularyWordId
                    && word.UserProfileId == userProfileId))
            .Select(mapping => new { mapping.ResourceId, mapping.VocabularyWordId })
            .ToListAsync(cancellationToken);
        var wordIds = words.Select(row => row.VocabularyWordId).Distinct(StringComparer.Ordinal).ToArray();
        var progress = await db.VocabularyProgresses.AsNoTracking()
            .Where(row => row.UserId == userProfileId && wordIds.Contains(row.VocabularyWordId))
            .Select(row => new
            {
                row.VocabularyWordId, row.VerificationState, row.MasteryScore,
                row.ProductionInStreak, row.TotalAttempts
            })
            .ToListAsync(cancellationToken);
        var mode = await db.GetLearningModeAsync(userProfileId, cancellationToken);
        var known = progress
            .Where(row => VocabularyKnownRule.IsKnown(mode, row.VerificationState, row.MasteryScore,
                row.ProductionInStreak, row.TotalAttempts))
            .Select(row => row.VocabularyWordId)
            .ToHashSet(StringComparer.Ordinal);

        var stats = owned.ToDictionary(id => id, _ => new ResourceWordStats(0, 0), StringComparer.Ordinal);
        foreach (var group in words.GroupBy(row => row.ResourceId, StringComparer.Ordinal))
        {
            var distinct = group.Select(row => row.VocabularyWordId).Distinct(StringComparer.Ordinal).ToArray();
            stats[group.Key] = new(distinct.Length, distinct.Count(known.Contains));
        }
        return stats;
    }

    public async Task<VocabularyCountFacts> GetVocabularyCountsAsync(
        string userProfileId,
        CancellationToken cancellationToken = default)
    {
        // Checked here, not left to GetVocabSummaryCountsAsync: that method falls back to the
        // active user when it is handed no owner, and a coach read must never guess one.
        if (!HasWordOwner(userProfileId, nameof(GetVocabularyCountsAsync)))
        {
            return VocabularyCountFacts.Empty;
        }

        // The dashboard's own query, so the two numbers cannot drift apart.
        var (newCount, learning, familiar, review, known) = await GetVocabSummaryCountsAsync(userProfileId);
        cancellationToken.ThrowIfCancellationRequested();

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var allOwned = await db.VocabularyWords
            .AsNoTracking()
            .MetBy(userProfileId, await TargetLanguageQueries.ForOwnerAsync(db, userProfileId, cancellationToken))
            .CountAsync(cancellationToken);

        var due = await GetDueVocabCountAsync(scope.ServiceProvider.GetRequiredService<IPlanDateContext>().DueCutoffUtc(), userProfileId);

        return new VocabularyCountFacts(newCount, learning, familiar, review, known, allOwned) { Due = due };
    }

    public async Task<IReadOnlyList<VocabularyProgressFacts>> GetProgressFactsAsync(
        string userProfileId,
        CancellationToken cancellationToken = default)
    {
        if (!HasWordOwner(userProfileId, nameof(GetProgressFactsAsync)))
        {
            return [];
        }

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        return await db.VocabularyProgresses
            .AsNoTracking()
            .Where(p => p.UserId == userProfileId && db.VocabularyWords.Any(w => w.Id == p.VocabularyWordId && w.UserProfileId == userProfileId))
            .Select(p => new VocabularyProgressFacts(
                p.MasteryScore,
                p.ProductionInStreak,
                p.TotalAttempts,
                p.CorrectAttempts,
                p.IsUserDeclared,
                p.VerificationState,
                p.NextReviewDate))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<string?>> GetDueWordTagsAsync(
        string userProfileId,
        DateTime asOfUtc,
        CancellationToken cancellationToken = default)
    {
        if (!HasWordOwner(userProfileId, nameof(GetDueWordTagsAsync)))
        {
            return [];
        }

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        // A Known word is never due, so its tags are not focus areas.
        var mode = await db.GetLearningModeAsync(userProfileId, cancellationToken);
        return await db.VocabularyProgresses
            .AsNoTracking()
            .Where(p => p.UserId == userProfileId
                        && p.NextReviewDate != null
                        && p.NextReviewDate <= asOfUtc)
            .Where(VocabularyKnownRule.IsNotKnownExpression(mode))
            .Join(
                db.VocabularyWords.AsNoTracking(),
                progress => progress.VocabularyWordId,
                word => word.Id,
                (progress, word) => new { word.UserProfileId, word.Tags })
            .Where(row => row.UserProfileId == userProfileId)
            .Select(row => row.Tags)
            .ToListAsync(cancellationToken);
    }

    public async Task<VocabularyWordPage> SearchUndueWordsAsync(
        string userProfileId,
        string? query,
        int maxResults,
        DateTime asOfUtc,
        CancellationToken cancellationToken = default)
    {
        if (!HasWordOwner(userProfileId, nameof(SearchUndueWordsAsync)) || maxResults <= 0)
        {
            return new VocabularyWordPage(0, 0, []);
        }

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        // The learner's tracked words, narrowed by the query but not yet by the review schedule.
        // Counting here is what lets a caller say "four of your matches are due" without the four
        // terms ever being selected.
        var matchedQuery = db.VocabularyProgresses
            .AsNoTracking()
            .Where(p => p.UserId == userProfileId && db.VocabularyWords.Any(w => w.Id == p.VocabularyWordId && w.UserProfileId == userProfileId));

        // Deliberately `is not null` rather than a whitespace test: the caller has already
        // decided whether it has a query, and it signals "no query" with null. An empty string
        // that survived sanitising is still a query the caller asked for, and treating it as
        // absent would quietly widen the result set.
        if (query is not null)
        {
            matchedQuery = matchedQuery.Where(p =>
                db.VocabularyWords.Any(w =>
                    w.Id == p.VocabularyWordId &&
                    (EF.Functions.Like(w.TargetLanguageTerm!, $"%{query}%") ||
                     EF.Functions.Like(w.NativeLanguageTerm!, $"%{query}%") ||
                     EF.Functions.Like(w.Lemma!, $"%{query}%"))));
        }

        var matchedCount = await matchedQuery.CountAsync(cancellationToken);

        // Being due for review is a scheduling fact the learner can see in their own app, not a
        // secret (issue 258): a due word is listed like any other.
        var progressQuery = matchedQuery;

        var totalCount = await progressQuery.CountAsync(cancellationToken);

        // Ordered and paged on the joined rows before the record is built. EF can translate an
        // ORDER BY over an anonymous member; it cannot see through a record constructor, so
        // projecting first would silently push the whole undue set into memory to sort it.
        var rows = await progressQuery
            .Join(db.VocabularyWords.AsNoTracking(),
                p => p.VocabularyWordId,
                w => w.Id,
                (p, w) => new
                {
                    w.Id,
                    w.TargetLanguageTerm,
                    w.NativeLanguageTerm,
                    w.Lemma,
                    w.Language,
                    w.Tags,
                    p.MasteryScore,
                    p.LastPracticedAt,
                    p.IsUserDeclared
                })
            .OrderByDescending(x => x.MasteryScore)
            .Take(maxResults)
            .ToListAsync(cancellationToken);

        var words = rows
            .Select(r => new VocabularyWordSummary(
                r.Id,
                r.TargetLanguageTerm,
                r.NativeLanguageTerm,
                r.Lemma,
                r.Language,
                r.Tags,
                r.MasteryScore,
                r.LastPracticedAt,
                r.IsUserDeclared))
            .ToList();

        return new VocabularyWordPage(matchedCount, totalCount, words);
    }

    public async Task<VocabularyWordPage> SearchOwnedWordsAsync(
        string userProfileId,
        VocabularySearchFilter filter,
        int maxResults,
        DateTime asOfUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        if (!HasWordOwner(userProfileId, nameof(SearchOwnedWordsAsync)) || maxResults <= 0)
        {
            return new VocabularyWordPage(0, 0, []);
        }

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var words = db.VocabularyWords.AsNoTracking().OwnedBy(userProfileId);

        if (filter.Query is { } query)
        {
            words = words.Where(w =>
                EF.Functions.Like(w.TargetLanguageTerm!, $"%{query}%") ||
                EF.Functions.Like(w.NativeLanguageTerm!, $"%{query}%") ||
                EF.Functions.Like(w.Lemma!, $"%{query}%"));
        }

        if (filter.Tag is { } tag)
        {
            // Tags are stored comma separated, sometimes with spaces. Matched whole, so "food"
            // does not find "seafood", and without case, so "Food" finds "food". The tag is
            // escaped, so "%" or "_" in it is a character, not a wildcard.
            var needle = "%," + EscapeLike(tag.Replace(" ", string.Empty).ToLowerInvariant()) + ",%";
            words = words.Where(w => w.Tags != null
                && EF.Functions.Like("," + w.Tags.Replace(" ", "").ToLower() + ",", needle, LikeEscape));
        }

        if (filter.ResourceId is { } resourceId)
        {
            // Only the learner's own resource counts; another learner's identifier matches nothing.
            words = words.Where(w => db.ResourceVocabularyMappings.Any(m =>
                m.VocabularyWordId == w.Id
                && m.ResourceId == resourceId
                && db.LearningResources.Any(r => r.Id == m.ResourceId && r.UserProfileId == userProfileId)));
        }

        // Scheduling facts only, no terms; terms are read for the returned page alone.
        var rows =
            from w in words
            join p in db.VocabularyProgresses.AsNoTracking().Where(p => p.UserId == userProfileId)
                on w.Id equals p.VocabularyWordId into progress
            from p in progress.DefaultIfEmpty()
            select new
            {
                w.Id,
                HasProgress = p != null,
                MasteryScore = p != null ? p.MasteryScore : 0f,
                ProductionInStreak = p != null ? p.ProductionInStreak : 0,
                TotalAttempts = p != null ? p.TotalAttempts : 0,
                IsUserDeclared = p != null && p.IsUserDeclared,
                VerificationState = p != null ? p.VerificationState : VerificationStatus.None,
                NextReviewDate = p != null ? p.NextReviewDate : null,
                LastPracticedAt = p != null ? (DateTime?)p.LastPracticedAt : null,
                w.CreatedAt
            };

        if (!filter.IncludeNeverPracticed)
        {
            rows = rows.Where(r => r.HasProgress);
        }

        int matched;
        int eligibleCount;
        List<(string Id, float Mastery, DateTime? LastPracticedAt, bool Declared, bool HasProgress)> page;

        if (filter.Status is not { } status)
        {
            // No status rule to apply, so counting, ordering and paging all run in the database,
            // like SearchUndueWordsAsync. A due word is listed like any other (issue 258).
            matched = await rows.CountAsync(cancellationToken);
            var eligible = rows;
            eligibleCount = await eligible.CountAsync(cancellationToken);
            page = (await eligible
                    .OrderByDescending(r => r.HasProgress)
                    .ThenByDescending(r => r.MasteryScore)
                    .ThenBy(r => r.CreatedAt)
                    .Take(maxResults)
                    .Select(r => new { r.Id, r.MasteryScore, r.LastPracticedAt, r.IsUserDeclared, r.HasProgress })
                    .ToListAsync(cancellationToken))
                .Select(r => (r.Id, r.MasteryScore, r.LastPracticedAt, r.IsUserDeclared, r.HasProgress))
                .ToList();
        }
        else
        {
            // A status search classifies term-free rows in memory with the one Known rule, so a status
            // search classifies term-free rows in memory, as the dashboard's own count does.
            var mode = await db.GetLearningModeAsync(userProfileId, cancellationToken);
            var loaded = await rows.ToListAsync(cancellationToken);
            var inStatus = loaded
                .Where(r => IsInStatus(status, r.HasProgress, r.MasteryScore, r.ProductionInStreak,
                    r.TotalAttempts, r.VerificationState, r.NextReviewDate, asOfUtc, mode))
                .ToList();
            matched = inStatus.Count;
            var eligible = inStatus;
            eligibleCount = eligible.Count;
            page = eligible
                .OrderByDescending(r => r.HasProgress)
                .ThenByDescending(r => r.MasteryScore)
                .ThenBy(r => r.CreatedAt)
                .Take(maxResults)
                .Select(r => (r.Id, r.MasteryScore, r.LastPracticedAt, r.IsUserDeclared, r.HasProgress))
                .ToList();
        }

        var ids = page.Select(r => r.Id).ToList();
        var terms = await db.VocabularyWords
            .AsNoTracking()
            .OwnedBy(userProfileId)
            .Where(w => ids.Contains(w.Id))
            .Select(w => new { w.Id, w.TargetLanguageTerm, w.NativeLanguageTerm, w.Lemma, w.Language, w.Tags })
            .ToDictionaryAsync(w => w.Id, cancellationToken);

        var summaries = page
            .Where(r => terms.ContainsKey(r.Id))
            .Select(r =>
            {
                var t = terms[r.Id];
                return new VocabularyWordSummary(
                    t.Id, t.TargetLanguageTerm, t.NativeLanguageTerm, t.Lemma, t.Language, t.Tags,
                    r.Mastery, r.LastPracticedAt, r.Declared, r.HasProgress);
            })
            .ToList();

        return new VocabularyWordPage(matched, eligibleCount, summaries);
    }

    private const string LikeEscape = "\\";

    private static string EscapeLike(string value) =>
        value.Replace(LikeEscape, LikeEscape + LikeEscape)
            .Replace("%", LikeEscape + "%")
            .Replace("_", LikeEscape + "_");

    /// <summary>
    /// The dashboard's predicate for one tile (GetVocabSummaryCountsAsync), with Known from the one
    /// rule and the learner's mode. A Known word is in no other tile; Familiar is no longer a status.
    /// </summary>
    private static bool IsInStatus(
        VocabularySearchStatus status, bool hasProgress, float mastery, int productionInStreak,
        int totalAttempts, VerificationStatus mark, DateTime? nextReview,
        DateTime asOfUtc, LearningMode mode)
    {
        var known = hasProgress && VocabularyKnownRule.IsKnown(mode, mark, mastery, productionInStreak, totalAttempts);
        var due = nextReview != null && nextReview <= asOfUtc;

        return status switch
        {
            VocabularySearchStatus.New => !hasProgress || (totalAttempts == 0 && !known && !due),
            VocabularySearchStatus.Familiar => false,
            VocabularySearchStatus.Known => known,
            VocabularySearchStatus.Learning => hasProgress && !known && totalAttempts > 0 && !due,
            VocabularySearchStatus.Review => hasProgress && !known && due,
            _ => false
        };
    }

    public async Task<IReadOnlyList<VocabularyWordSummary>> GetOwnedWordsAsync(
        string userProfileId,
        IReadOnlyCollection<string> wordIds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(wordIds);
        if (!HasWordOwner(userProfileId, nameof(GetOwnedWordsAsync)) || wordIds.Count == 0)
        {
            return [];
        }

        var ids = wordIds.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal).ToList();

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var rows = await (
            from w in db.VocabularyWords.AsNoTracking().OwnedBy(userProfileId)
            where ids.Contains(w.Id)
            join p in db.VocabularyProgresses.AsNoTracking().Where(p => p.UserId == userProfileId)
                on w.Id equals p.VocabularyWordId into progress
            from p in progress.DefaultIfEmpty()
            select new VocabularyWordSummary(
                w.Id,
                w.TargetLanguageTerm,
                w.NativeLanguageTerm,
                w.Lemma,
                w.Language,
                w.Tags,
                p != null ? p.MasteryScore : 0f,
                p != null ? (DateTime?)p.LastPracticedAt : null,
                p != null && p.IsUserDeclared,
                p != null))
            .ToListAsync(cancellationToken);

        return rows;
    }

    public async Task<VocabularyWordDetailFacts?> GetTrackedWordAsync(
        string userProfileId,
        string wordId,
        CancellationToken cancellationToken = default)
    {
        if (!HasWordOwner(userProfileId, nameof(GetTrackedWordAsync)) || string.IsNullOrWhiteSpace(wordId))
        {
            return null;
        }

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        // The word's owner is the check; progress is read when it exists. A word the learner owns
        // and has never practised has no progress row (issue 804).
        return await (
            from w in db.VocabularyWords.AsNoTracking().OwnedBy(userProfileId)
            where w.Id == wordId
            join p in db.VocabularyProgresses.AsNoTracking().Where(p => p.UserId == userProfileId)
                on w.Id equals p.VocabularyWordId into progress
            from p in progress.DefaultIfEmpty()
            select new VocabularyWordDetailFacts(
                w.Id,
                w.TargetLanguageTerm,
                w.NativeLanguageTerm,
                w.Lemma,
                w.Language,
                w.Tags,
                p != null ? p.MasteryScore : 0f,
                p != null ? (DateTime?)p.LastPracticedAt : null,
                p != null ? p.TotalAttempts : 0,
                p != null ? p.CorrectAttempts : 0,
                p != null && p.IsUserDeclared))
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<VocabularyExampleSentencePage?> GetWordExampleSentencesAsync(
        string userProfileId,
        string wordId,
        int maxResults,
        DateTime asOfUtc,
        CancellationToken cancellationToken = default)
    {
        if (!HasWordOwner(userProfileId, nameof(GetWordExampleSentencesAsync))
            || string.IsNullOrWhiteSpace(wordId))
        {
            return null;
        }

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var word = await db.VocabularyWords
            .AsNoTracking()
            .OwnedBy(userProfileId)
            .Where(w => w.Id == wordId)
            .Select(w => new { w.Id, w.TargetLanguageTerm })
            .FirstOrDefaultAsync(cancellationToken);
        if (word is null)
        {
            return null;
        }

        // This learner's progress row says the review is due now. Reported as a fact only.
        var isDue = await db.VocabularyProgresses
            .AsNoTracking()
            .AnyAsync(p => p.UserId == userProfileId
                           && p.VocabularyWordId == wordId
                           && p.NextReviewDate != null
                           && p.NextReviewDate <= asOfUtc,
                cancellationToken);

        var owned = db.ExampleSentences
            .AsNoTracking()
            .OwnedBy(userProfileId)
            .Where(e => e.VocabularyWordId == wordId);

        var total = await owned.CountAsync(cancellationToken);
        if (total == 0 || maxResults <= 0)
        {
            return new VocabularyExampleSentencePage(word.Id, word.TargetLanguageTerm, isDue, total, []);
        }

        var sentences = await owned
            .OrderByDescending(e => e.IsCore)
            .ThenBy(e => e.CreatedAt)
            .Take(maxResults)
            .Select(e => new VocabularyExampleSentenceFacts(e.Id, e.TargetSentence, e.NativeSentence, e.IsCore))
            .ToListAsync(cancellationToken);

        // Due or not, the learner's own sentences are returned (issue 258); the flag is a fact.
        return new VocabularyExampleSentencePage(word.Id, word.TargetLanguageTerm, isDue, total, sentences);
    }

    private bool HasWordOwner(string userProfileId, string method)
    {
        if (!string.IsNullOrWhiteSpace(userProfileId))
        {
            return true;
        }

        _logger.LogWarning(
            "VocabularyProgressRepository.{Method} called without an owner — returning empty to prevent cross-tenant data leak.",
            method);
        return false;
    }
}
