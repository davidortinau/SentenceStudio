using SentenceStudio.Shared.Services;
using SentenceStudio.Data;
using SentenceStudio.Services.PlanGeneration;
using SentenceStudio.Services.Plans;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace SentenceStudio.Services.Progress;

public class ProgressService : IProgressService
{
    private readonly LearningResourceRepository _resourceRepo;
    private readonly SkillProfileRepository _skillRepo;
    private readonly UserActivityRepository _activityRepo;
    private readonly VocabularyProgressService _vocabService;
    private readonly VocabularyProgressRepository _progressRepo;
    private readonly ProgressCacheService _cache;
    private readonly IServiceProvider _serviceProvider;
    private readonly ILlmPlanGenerationService _llmPlanService;
    private readonly ILogger<ProgressService> _logger;
    private readonly UserProfileRepository _userProfileRepo;
    private readonly ISyncService? _syncService;

    public ProgressService(
        LearningResourceRepository resourceRepo,
        SkillProfileRepository skillRepo,
        UserActivityRepository activityRepo,
        VocabularyProgressService vocabService,
        VocabularyProgressRepository progressRepo,
        ProgressCacheService cache,
        IServiceProvider serviceProvider,
        ILlmPlanGenerationService llmPlanService,
        ILogger<ProgressService> logger,
        UserProfileRepository userProfileRepo,
        ISyncService? syncService = null)
    {
        _resourceRepo = resourceRepo;
        _skillRepo = skillRepo;
        _activityRepo = activityRepo;
        _vocabService = vocabService;
        _progressRepo = progressRepo;
        _cache = cache;
        _serviceProvider = serviceProvider;
        _llmPlanService = llmPlanService;
        _logger = logger;
        _userProfileRepo = userProfileRepo;
        _syncService = syncService;
    }

    /// <summary>
    /// The active learner's target language (<see cref="TargetLanguageScope"/>), which keys the
    /// cached numbers: they count that language only.
    /// </summary>
    private async Task<string?> ActiveTargetLanguageAsync(CancellationToken ct)
    {
        var owner = (_serviceProvider.GetService(typeof(SentenceStudio.Abstractions.IPreferencesService))
            as SentenceStudio.Abstractions.IPreferencesService)?.Get("active_profile_id", string.Empty);
        if (string.IsNullOrWhiteSpace(owner))
            return null;
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await TargetLanguageScope.ForOwnerAsync(db, owner, ct);
    }

    /// <summary>
    /// Resolves the canonical "today" key for plan storage and cache lookups.
    /// All plan code in ProgressService MUST use this — never call
    /// <c>DateTime.UtcNow.Date</c> or <c>DateTime.Today</c> directly for plan
    /// dates. Resolves <see cref="IPlanDateContext"/> per-call so DST shifts
    /// and travel-induced timezone changes apply without re-registering.
    /// </summary>
    /// <returns>UTC midnight that opens the user's local calendar day.</returns>
    private DateTime ResolveTodayKey()
    {
        var dateContext = _serviceProvider.GetService(typeof(IPlanDateContext)) as IPlanDateContext;
        if (dateContext != null)
        {
            return dateContext.UserLocalDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        }

        // Fallback for partially-constructed DI graphs (older tests). We log so this is
        // observable, and we still produce a UTC-kinded date so cache key math is consistent.
        _logger.LogDebug("IPlanDateContext not available — falling back to DateTime.UtcNow.Date");
        return DateTime.SpecifyKind(DateTime.UtcNow.Date, DateTimeKind.Utc);
    }

    public async Task<List<ResourceProgress>> GetRecentResourceProgressAsync(DateTime fromUtc, int max = 3, CancellationToken ct = default)
    {
        // PHASE 2 OPTIMIZATION: Check cache first
        var language = await ActiveTargetLanguageAsync(ct);
        var cached = _cache.GetResourceProgress(language);
        if (cached != null)
            return cached;

        // PHASE 1 OPTIMIZATION: Use lightweight query and SQL aggregation instead of N+1 queries.
        // Only the resources of the target language (TargetLanguageScope).
        var resources = await _resourceRepo.GetResourcesInTargetLanguageAsync(cancellationToken: ct);
        var recent = resources
            .Take(20) // Already ordered by UpdatedAt in GetAllResourcesLightweightAsync
            .ToList();

        // Get progress aggregations for all recent resources in ONE query
        var resourceIds = recent.Select(r => r.Id).ToList();
        var aggregations = await _progressRepo.GetMultipleResourceProgressAggregationsAsync(resourceIds);

        var list = new List<ResourceProgress>();
        foreach (var r in recent)
        {
            // Get aggregated data from dictionary (O(1) lookup)
            if (aggregations.TryGetValue(r.Id, out var agg))
            {
                var minutes = Math.Clamp(agg.TotalAttempts / 3, 0, 180);
                var last = r.UpdatedAt == default ? r.CreatedAt : r.UpdatedAt;
                list.Add(new ResourceProgress(
                    r.Id,
                    r.Title ?? $"Resource #{r.Id}",
                    agg.AverageMasteryScore,
                    last.ToUniversalTime(),
                    agg.TotalAttempts,
                    agg.CorrectRate,
                    minutes));
            }
            else
            {
                // Resource has no progress data yet
                var last = r.UpdatedAt == default ? r.CreatedAt : r.UpdatedAt;
                list.Add(new ResourceProgress(
                    r.Id,
                    r.Title ?? $"Resource #{r.Id}",
                    0,
                    last.ToUniversalTime(),
                    0,
                    0,
                    0));
            }
        }

        var result = list
            .OrderByDescending(x => x.LastActivityUtc)
            .Take(max)
            .ToList();

        // PHASE 2 OPTIMIZATION: Cache the result
        _cache.SetResourceProgress(result, language);
        return result;
    }

    public async Task<List<SkillProgress>> GetRecentSkillProgressAsync(DateTime fromUtc, int max = 3, CancellationToken ct = default)
    {
        // PHASE 1 OPTIMIZATION: Use SQL aggregation instead of loading all vocab and progress
        var skills = await _skillRepo.ListInTargetLanguageAsync(cancellationToken: ct);

        // Get overall proficiency in ONE query instead of loading all vocab words
        var overallAgg = await _progressRepo.GetOverallProgressAggregationAsync();
        double prof = overallAgg?.AverageMasteryScore ?? 0;

        var list = new List<SkillProgress>();
        foreach (var s in skills)
        {
            var last = s.UpdatedAt == default ? s.CreatedAt : s.UpdatedAt;
            var delta = 0.0; // Could compute from last 7d vs prior period when detailed events are available
            list.Add(new SkillProgress(s.Id, s.Title ?? $"Skill #{s.Id}", prof, delta, last.ToUniversalTime()));
        }

        return list
            .OrderByDescending(x => x.LastActivityUtc)
            .Take(max)
            .ToList();
    }

    public async Task<SkillProgress?> GetSkillProgressAsync(string skillId, CancellationToken ct = default)
    {
        // PHASE 2 OPTIMIZATION: Check cache first
        var cached = _cache.GetSkillProgress(skillId);
        if (cached != null)
            return cached;

        // PHASE 1 OPTIMIZATION: Use SQL aggregation instead of loading all vocab and progress
        var skills = await _skillRepo.ListAsync();
        var s = skills.FirstOrDefault(x => x.Id == skillId);
        if (s == null) return null;

        // Get overall proficiency in ONE query
        var overallAgg = await _progressRepo.GetOverallProgressAggregationAsync();
        double prof = overallAgg?.AverageMasteryScore ?? 0;

        var last = s.UpdatedAt == default ? s.CreatedAt : s.UpdatedAt;
        var result = new SkillProgress(s.Id, s.Title ?? $"Skill #{s.Id}", prof, 0.0, last.ToUniversalTime());

        // PHASE 2 OPTIMIZATION: Cache the result
        _cache.SetSkillProgress(skillId, result);
        return result;
    }

    public async Task<VocabProgressSummary> GetVocabSummaryAsync(DateTime fromUtc, CancellationToken ct = default)
    {
        // PHASE 2 OPTIMIZATION: Check cache first
        var language = await ActiveTargetLanguageAsync(ct);
        var cached = _cache.GetVocabSummary(language);
        if (cached != null)
            return cached;

        _logger.LogDebug("Loading VocabSummary from database");
        // PHASE 1 OPTIMIZATION: Use SQL aggregation instead of loading all progress records
        var (newCount, learning, familiar, review, known) = await _progressRepo.GetVocabSummaryCountsAsync();
        var success7d = await _progressRepo.GetSuccessRate7dAsync();

        _logger.LogDebug("VocabSummary: New={NewCount}, Learning={Learning}, Familiar={Familiar}, Review={Review}, Known={Known}, Success7d={Success7d}", newCount, learning, familiar, review, known, success7d);
        var result = new VocabProgressSummary(newCount, learning, familiar, review, known, success7d);

        // PHASE 2 OPTIMIZATION: Cache the result
        _cache.SetVocabSummary(result, language);
        return result;
    }

    public async Task<IReadOnlyList<PracticeHeatPoint>> GetPracticeHeatAsync(DateTime fromUtc, DateTime toUtc, CancellationToken ct = default)
    {
        // PHASE 2 OPTIMIZATION: Check cache first
        var cached = _cache.GetPracticeHeat();
        if (cached != null)
            return cached;

        // Use UserActivity as the single source of truth for all practice activities
        var userActivities = await _activityRepo.GetByDateRangeAsync(fromUtc, toUtc);

        // Group by day
        var dailyActivities = userActivities
            .GroupBy(a => a.CreatedAt.Date)
            .ToDictionary(g => g.Key, g => g.Count());

        // Generate all days in the range
        var days = Enumerable.Range(0, (int)(toUtc.Date - fromUtc.Date).TotalDays + 1)
            .Select(i => fromUtc.Date.AddDays(i))
            .ToList();

        var results = new List<PracticeHeatPoint>();
        foreach (var day in days)
        {
            // Get activity count for this day
            int count = dailyActivities.GetValueOrDefault(day.Date, 0);
            results.Add(new PracticeHeatPoint(day, count));
        }

        // PHASE 2 OPTIMIZATION: Cache the result
        _cache.SetPracticeHeat(results);
        return results;
    }

    public async Task<TodaysPlan> GenerateTodaysPlanAsync(CancellationToken ct = default)
    {
        var today = ResolveTodayKey();

        var existingPlan = await GetCachedPlanAsync(today, ct);
        if (existingPlan != null)
            return existingPlan;

        // Single-flight per user — without this gate, two concurrent cache-misses
        // (e.g. Blazor circuit reconnect + a parallel mobile sync) both call the LLM and both
        // write DailyPlanCompletion rows with different content-hashed PlanItemIds. The first
        // pass's rows then leak stale NarrativeJson into the dashboard via
        // ReconstructPlanFromDatabase. See the Brot incident. Keyed on userId only
        // (not user×date) to keep the gate dictionary bounded by user count rather than
        // unbounded growth over time. Inside the gate we always check the cache for today.
        var profile = await _userProfileRepo.GetAsync();
        var lockKey = profile?.Id ?? "unknown";
        var gate = _planGenGates.GetOrAdd(lockKey, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            // Double-check after acquiring the gate: another caller may have just produced it.
            existingPlan = await GetCachedPlanAsync(today, ct);
            if (existingPlan != null)
                return existingPlan;

            _logger.LogDebug("Generating new plan with LLM...");

            return await GenerateTodaysPlanCoreAsync(today, ct);
        }
        finally
        {
            gate.Release();
        }
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, SemaphoreSlim> _planGenGates = new();

    private async Task<TodaysPlan> GenerateTodaysPlanCoreAsync(DateTime today, CancellationToken ct)
    {
        try
        {
            // Use LLM to generate the plan
            var llmResponse = await _llmPlanService.GeneratePlanAsync(ct);

            if (llmResponse == null || !llmResponse.Activities.Any())
            {
                _logger.LogDebug("LLM returned no activities, falling back to basic plan");
                return await GenerateFallbackPlanAsync(today, ct);
            }

            // Get vocab due count for enrichment
            var vocabDueCount = await GetVocabDueCountAsync(today, ct);

            // Build lookup dictionaries for resource and skill names
            var resources = await _resourceRepo.GetAllResourcesLightweightAsync();
            var skills = await _skillRepo.ListAsync();

            var duplicateResourceCount = resources
                .GroupBy(r => r.Id)
                .Count(g => g.Count() > 1);
            if (duplicateResourceCount > 0)
            {
                _logger.LogWarning("Found {Count} duplicate resources while generating today's plan. Using the first title for each resource ID.", duplicateResourceCount);
            }

            var duplicateSkillCount = skills
                .GroupBy(s => s.Id)
                .Count(g => g.Count() > 1);
            if (duplicateSkillCount > 0)
            {
                _logger.LogWarning("Found {Count} duplicate skills while generating today's plan. Using the first title for each skill ID.", duplicateSkillCount);
            }

            var resourceTitles = resources
                .GroupBy(r => r.Id)
                .ToDictionary(
                    g => g.Key,
                    g => g.Select(r => r.Title).FirstOrDefault(title => !string.IsNullOrWhiteSpace(title)) ?? "Untitled");

            var skillNames = skills
                .GroupBy(s => s.Id)
                .ToDictionary(
                    g => g.Key,
                    g => g.Select(s => s.Title).FirstOrDefault(title => !string.IsNullOrWhiteSpace(title)) ?? "Untitled");

            // Convert LLM response to TodaysPlan; its item IDs carry the plan's language.
            var plan = PlanConverter.ConvertToTodaysPlan(
                llmResponse,
                today,
                resourceTitles,
                skillNames,
                vocabDueCount,
                llmResponse.Narrative,
                PlanLanguage.Normalize((await _userProfileRepo.GetAsync())?.TargetLanguage)
            );

            // NumberDrill telemetry (Phase 2)
            var numberDrillItem = plan.Items.FirstOrDefault(i => i.ActivityType == PlanActivityType.NumberDrill);
            if (numberDrillItem != null)
            {
                var profile = await _userProfileRepo.GetAsync();
                _logger.LogInformation(
                    "NumberDrill plan item converted: user={UserId} dueOnly={DueOnly}",
                    profile?.Id ?? "unknown", numberDrillItem.RouteParameters?.ContainsKey("DueOnly") == true);
            }

            // Add streak info
            var streak = await GetStreakInfoAsync(ct);

            // Build display strings
            var uniqueResourceTitles = plan.Items
                .Where(i => !string.IsNullOrEmpty(i.ResourceTitle))
                .Select(i => i.ResourceTitle!)
                .Distinct()
                .ToList();
            var skillTitle = plan.Items
                .FirstOrDefault(i => !string.IsNullOrEmpty(i.SkillName))?.SkillName;

            var enrichedPlan = new TodaysPlan(
                GeneratedForDate: today,
                Items: plan.Items,
                EstimatedTotalMinutes: plan.Items.Sum(i => i.EstimatedMinutes),
                CompletedCount: 0,
                TotalCount: plan.Items.Count,
                CompletionPercentage: 0.0,
                Streak: streak,
                ResourceTitles: uniqueResourceTitles.Any() ? string.Join(", ", uniqueResourceTitles) : null,
                SkillTitle: skillTitle,
                Rationale: plan.Rationale,
                Narrative: plan.Narrative,
                FocusVocabularyIds: plan.FocusVocabularyIds
            );

            // Enrich with any existing completion data from database (resume support)
            enrichedPlan = await EnrichPlanWithCompletionDataAsync(enrichedPlan, ct);

            // CRITICAL: Pre-create DailyPlanCompletion records for all plan items
            // This ensures progress can be saved even if cache is lost
            await InitializePlanCompletionRecordsAsync(enrichedPlan, ct);

            await CachePlanAsync(enrichedPlan, ct);
            return enrichedPlan;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "LLM plan generation failed");
            _logger.LogDebug("Falling back to basic plan");
            return await GenerateFallbackPlanAsync(today, ct);
        }
    }

    private async Task<TodaysPlan> GenerateFallbackPlanAsync(DateTime today, CancellationToken ct)
    {
        _logger.LogDebug("Generating fallback plan (vocab review only)");

        var planItems = new List<DailyPlanItem>();
        // The card counts the words due by the end of the local day, so it names them: a launch
        // with no focus words filters by the current instant and would refuse the later-today ones.
        var dueWords = await _progressRepo.GetDueVocabularyAsync(DueCutoffFor(today));
        var vocabDueCount = dueWords.Count;
        var focusIds = dueWords
            .OrderBy(p => p.NextReviewDate)
            .Select(p => p.VocabularyWordId)
            .Distinct(StringComparer.Ordinal)
            .Take(VocabQuizSourcePolicy.BatchSize)
            .ToList();

        if (vocabDueCount >= 5)
        {
            // The Vocabulary Review card carries no resource, like the deterministic plan
            // builder's: every client launches it with none and DueOnly
            // (PlanConverter.BuildRouteParameters), and the plan-item check compares the card's
            // resource with the launch, so a card with one could never start or complete. (The
            // resource chosen here before also came from every learner's mappings, unscoped.)
            planItems.Add(new DailyPlanItem(
                Id: PlanConverter.GeneratePlanItemId(today, PlanActivityType.VocabularyReview, null, null,
                    PlanLanguage.Normalize((await _userProfileRepo.GetAsync())?.TargetLanguage)),
                TitleKey: "plan_item_vocab_review_title",
                DescriptionKey: "plan_item_vocab_review_desc",
                ActivityType: PlanActivityType.VocabularyReview,
                EstimatedMinutes: Math.Min(vocabDueCount / 4, 15),
                Priority: 1,
                IsCompleted: false,
                CompletedAt: null,
                Route: "/vocabulary-quiz",
                RouteParameters: new() { ["Mode"] = "SRS", ["DueOnly"] = true },
                ResourceId: null,
                ResourceTitle: null,
                SkillId: null,
                SkillName: null,
                VocabDueCount: vocabDueCount,
                DifficultyLevel: null,
                FocusVocabularyIds: focusIds
            ));
        }

        var streak = await GetStreakInfoAsync(ct);

        var plan = new TodaysPlan(
            GeneratedForDate: today,
            Items: planItems,
            EstimatedTotalMinutes: planItems.Sum(i => i.EstimatedMinutes),
            CompletedCount: 0,
            TotalCount: planItems.Count,
            CompletionPercentage: 0.0,
            Streak: streak,
            ResourceTitles: null,
            SkillTitle: null,
            // Rationale must be null (not a sentinel string) so the update branch
            // in InitializePlanCompletionRecordsAsync can preserve a previously-
            // saved LLM rationale via the `?? planRow.RationaleFacts` coalesce.
            // A non-null fallback string would silently overwrite real rationale.
            Rationale: null,
            FocusVocabularyIds: planItems.Count > 0 ? focusIds : null
        );

        plan = await EnrichPlanWithCompletionDataAsync(plan, ct);
        await InitializePlanCompletionRecordsAsync(plan, ct);
        await CachePlanAsync(plan, ct);
        return plan;
    }

    public async Task<TodaysPlan?> GetCachedPlanAsync(DateTime? date = null, CancellationToken ct = default)
    {
        var resolvedDate = date ?? ResolveTodayKey();
        _logger.LogDebug("GetCachedPlanAsync for {Date:yyyy-MM-dd} (Kind={Kind})", resolvedDate, resolvedDate.Kind);

        var cachedPlan = _cache.GetTodaysPlan(resolvedDate);
        if (cachedPlan == null)
        {
            _logger.LogDebug("No plan in memory cache - checking database...");

            // Try to reconstruct from database (resilient to schema mismatches on mobile)
            try
            {
                var reconstructedPlan = await ReconstructPlanFromDatabase(resolvedDate, ct);
                if (reconstructedPlan != null)
                {
                    _logger.LogDebug("Reconstructed plan from database with {Count} items", reconstructedPlan.Items.Count);
                    reconstructedPlan = await ValidatePlanActivitiesAsync(reconstructedPlan, ct);
                    reconstructedPlan = await ApplyFocusVocabularyFreshnessAsync(reconstructedPlan, ct);
                    _cache.SetTodaysPlan(resolvedDate, reconstructedPlan);
                    return reconstructedPlan;
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to reconstruct plan from database — schema may be outdated");
            }

            _logger.LogDebug("No plan in database either - need to generate new one");
            return null;
        }

        _logger.LogDebug("Cache contains plan for {CachedDate:yyyy-MM-dd} (Kind={Kind})", cachedPlan.GeneratedForDate, cachedPlan.GeneratedForDate.Kind);

        // Validate cached plan is for the requested date
        if (cachedPlan.GeneratedForDate.Date != resolvedDate.Date)
        {
            _logger.LogDebug("Cache date mismatch: requested={RequestedDate:yyyy-MM-dd}, cached={CachedDate:yyyy-MM-dd}", resolvedDate.Date, cachedPlan.GeneratedForDate.Date);
            _cache.InvalidateTodaysPlan(resolvedDate);

            // Try database before giving up (resilient to schema mismatches)
            try
            {
                var reconstructedPlan = await ReconstructPlanFromDatabase(resolvedDate, ct);
                if (reconstructedPlan != null)
                {
                    _logger.LogDebug("Found plan in database for correct date");
                    reconstructedPlan = await ValidatePlanActivitiesAsync(reconstructedPlan, ct);
                    reconstructedPlan = await ApplyFocusVocabularyFreshnessAsync(reconstructedPlan, ct);
                    _cache.SetTodaysPlan(resolvedDate, reconstructedPlan);
                    return reconstructedPlan;
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to reconstruct plan from database — schema may be outdated");
            }

            return null;
        }

        _logger.LogDebug("Cache date matches - enriching with latest completion data");

        var userProfile = await _userProfileRepo.GetAsync();
        if (userProfile is null)
        {
            _logger.LogWarning("Cannot hydrate the cached plan without an active user profile.");
            return null;
        }

        using (var scope = _serviceProvider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            // Only the current language's plan: a cached plan of another language does not match
            // and is reloaded.
            var language = PlanLanguage.Normalize(userProfile.TargetLanguage);
            var activeIds = await db.DailyPlanCompletions.AsNoTracking()
                .Where(row => row.UserProfileId == userProfile.Id
                    && row.Date == resolvedDate.Date
                    && row.Language == language
                    && !row.IsArchived
                    && !row.PlanItemId.StartsWith("adhoc-"))
                .Select(row => row.PlanItemId)
                .ToListAsync(ct);

            if (!cachedPlan.Items.Select(item => item.Id)
                    .ToHashSet(StringComparer.Ordinal).SetEquals(activeIds))
            {
                _cache.InvalidateTodaysPlan(resolvedDate);
                _logger.LogInformation("Cached plan membership changed; reloading active items.");
                cachedPlan = await ReconstructPlanFromDatabase(resolvedDate, ct);
                if (cachedPlan is null)
                    return null;
            }
        }

        // Enrich with latest completion data from database
        var enrichedPlan = await EnrichPlanWithCompletionDataAsync(cachedPlan, ct);

        // Validate activities against current resource state (e.g., Reading without transcript)
        enrichedPlan = await ValidatePlanActivitiesAsync(enrichedPlan, ct);

        // Plan freshness: drop focus words that are no longer due (studied mid-day)
        enrichedPlan = await ApplyFocusVocabularyFreshnessAsync(enrichedPlan, ct);

        // Update cache with enriched data
        _cache.UpdateTodaysPlan(resolvedDate, enrichedPlan);

        return enrichedPlan;
    }

    public void InvalidateCachedPlan(DateTime? date = null) =>
        _cache.InvalidateTodaysPlan(date ?? ResolveTodayKey());

    public async Task ClearCachedPlanAsync(DateTime? date = null, CancellationToken ct = default)
    {
        var resolvedDate = date ?? ResolveTodayKey();
        _logger.LogDebug("ClearCachedPlanAsync for {Date:yyyy-MM-dd}", resolvedDate);

        var userProfile = await _userProfileRepo.GetAsync();
        if (userProfile == null)
        {
            _logger.LogWarning("No user profile found - cannot clear plan");
            return;
        }

        // Clear from memory cache
        _cache.InvalidateTodaysPlan(resolvedDate);
        _logger.LogDebug("Cleared memory cache");

        // Move the active plan out of current view without deleting history.
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        // Only the current language's plan; another language's plan for the day stays.
        var language = PlanLanguage.Normalize(userProfile.TargetLanguage);
        var plan = await db.DailyPlans.ForDay(userProfile.Id, resolvedDate.Date, language)
            .FirstOrDefaultAsync(ct);
        var activeCompletions = await db.DailyPlanCompletions
            .Where(c => c.Date == resolvedDate.Date
                && c.UserProfileId == userProfile.Id
                && c.Language == language
                && !c.IsArchived)
            .ToListAsync(ct);

        if (plan is not null)
            db.DailyPlans.Remove(plan);
        foreach (var completion in activeCompletions)
        {
            completion.IsArchived = true;
            completion.UpdatedAt = DateTime.UtcNow;
        }

        if (plan is not null || activeCompletions.Count > 0)
        {
            await db.SaveChangesAsync(ct);
            if (_syncService != null) await _syncService.TriggerSyncAsync();
            _logger.LogInformation("Cleared the active plan and archived {Count} completion rows.",
                activeCompletions.Count);
        }

        _logger.LogDebug("Cache and active plan cleared for regeneration.");
    }

    public async Task MarkPlanItemCompleteAsync(string planItemId, int minutesSpent, CancellationToken ct = default)
    {
        _logger.LogDebug("MarkPlanItemCompleteAsync - planItemId={PlanItemId}, minutesSpent={MinutesSpent}", planItemId, minutesSpent);

        // Get user profile
        var userProfile = await _userProfileRepo.GetAsync();
        if (userProfile == null)
        {
            _logger.LogWarning("No user profile found - cannot mark plan item complete");
            return;
        }

        // Resolve today via IPlanDateContext so the key matches plan generation across timezones.
        var today = ResolveTodayKey();
        _logger.LogDebug("Plan-today key: {Today:yyyy-MM-dd}", today);

        var plan = await GetCachedPlanAsync(today, ct);

        if (plan == null)
        {
            _logger.LogDebug("No cached plan found for today");
            return;
        }

        _logger.LogDebug("Found cached plan for {Date:yyyy-MM-dd}", plan.GeneratedForDate);

        var item = plan.Items.FirstOrDefault(i => i.Id == planItemId);
        if (item == null)
        {
            _logger.LogDebug("Plan item '{PlanItemId}' not found in cached plan", planItemId);
            _logger.LogDebug("Available plan item IDs: {Ids}", string.Join(", ", plan.Items.Select(i => i.Id)));
            return;
        }

        _logger.LogDebug("Found plan item: {TitleKey}", item.TitleKey);

        // Accumulate time from previous sessions
        var totalMinutesForItem = item.MinutesSpent + minutesSpent;

        // Only mark complete when accumulated time meets the estimated duration
        var isNowComplete = totalMinutesForItem >= item.EstimatedMinutes;
        _logger.LogDebug("Time: previous={Previous} + this={This} = {Total} / {Estimated} min → complete={Complete}",
            item.MinutesSpent, minutesSpent, totalMinutesForItem, item.EstimatedMinutes, isNowComplete);

        // Mark in database
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        // Check if record already exists
        var existing = await db.DailyPlanCompletions
            .FirstOrDefaultAsync(c => c.Date == today && c.PlanItemId == planItemId
                && c.UserProfileId == userProfile.Id && !c.IsArchived, ct);

        if (existing != null)
        {
            _logger.LogDebug("Updating existing completion record in database");
            existing.MinutesSpent = totalMinutesForItem;
            existing.UpdatedAt = DateTime.UtcNow;
            if (isNowComplete && !existing.IsCompleted)
            {
                existing.IsCompleted = true;
                existing.CompletedAt = DateTime.UtcNow;
            }
        }
        else
        {
            if (await db.DailyPlanCompletions.AsNoTracking().AnyAsync(c =>
                    c.Date == today && c.PlanItemId == planItemId
                    && c.UserProfileId == userProfile.Id && c.IsArchived, ct))
            {
                _cache.InvalidateTodaysPlan(today);
                _logger.LogWarning("Refused progress for a displaced plan item.");
                return;
            }

            _logger.LogDebug("Creating new completion record in database");
            var completion = new DailyPlanCompletion
            {
                Id = Guid.NewGuid().ToString(),
                UserProfileId = userProfile.Id,
                Language = PlanLanguage.Normalize(userProfile.TargetLanguage),
                Date = today,
                PlanItemId = planItemId,
                ActivityType = item.ActivityType.ToString(),
                ResourceId = item.ResourceId,
                SkillId = item.SkillId,
                IsCompleted = isNowComplete,
                CompletedAt = isNowComplete ? DateTime.UtcNow : null,
                MinutesSpent = totalMinutesForItem,
                EstimatedMinutes = item.EstimatedMinutes,
                Priority = item.Priority,
                TitleKey = item.TitleKey,
                DescriptionKey = item.DescriptionKey,
                Rationale = "",
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };
            await db.DailyPlanCompletions.AddAsync(completion, ct);
        }

        await db.SaveChangesAsync(ct);
        if (_syncService != null) await _syncService.TriggerSyncAsync();
        _logger.LogDebug("Database updated and sync triggered");

        // Update cache
        var updatedItem = item with
        {
            IsCompleted = isNowComplete,
            CompletedAt = isNowComplete ? (item.CompletedAt ?? DateTime.UtcNow) : null,
            MinutesSpent = totalMinutesForItem
        };

        var itemIndex = plan.Items.IndexOf(item);
        if (itemIndex >= 0)
        {
            plan.Items[itemIndex] = updatedItem;
        }

        // Recalculate plan completion percentage based on time
        var totalMinutesSpent = plan.Items.Sum(i => i.MinutesSpent);
        var totalEstimatedMinutes = plan.Items.Sum(i => i.EstimatedMinutes);
        var completionPercentage = totalEstimatedMinutes > 0
            ? Math.Min(100, (totalMinutesSpent / (double)totalEstimatedMinutes) * 100)
            : 0;

        var updatedPlan = plan with
        {
            CompletedCount = plan.Items.Count(i => i.IsCompleted),
            CompletionPercentage = completionPercentage
        };

        _cache.UpdateTodaysPlan(today, updatedPlan);
        _logger.LogDebug("Cache updated - {Percentage:F0}% complete ({Spent}/{Estimated} min)", completionPercentage, totalMinutesSpent, totalEstimatedMinutes);
    }

    public async Task<ValidatedPlanItemProgress?> ValidatePlanItemAsync(
        string userId,
        string planItemId,
        PlanActivityType expectedActivityType,
        string? resourceId,
        string? skillId,
        IReadOnlyCollection<string>? vocabularyWordIds,
        CancellationToken ct = default)
    {
        var normalizedUserId = NormalizeRequiredId(userId);
        var normalizedPlanItemId = NormalizeRequiredId(planItemId);
        if (normalizedUserId is null || normalizedPlanItemId is null)
        {
            _logger.LogWarning("ValidatePlanItemAsync refused an empty user or plan item identifier.");
            return null;
        }

        var normalizedResourceId = NormalizeOptionalId(resourceId);
        var normalizedSkillId = NormalizeOptionalId(skillId);
        var normalizedWordIds = (vocabularyWordIds ?? [])
            .Select(NormalizeRequiredId)
            .ToList();
        if (normalizedWordIds.Any(id => id is null))
        {
            _logger.LogWarning("ValidatePlanItemAsync refused an invalid vocabulary identifier.");
            return null;
        }

        var distinctWordIds = normalizedWordIds
            .OfType<string>()
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (expectedActivityType == PlanActivityType.VocabularyReview && distinctWordIds.Count == 0)
        {
            _logger.LogWarning("ValidatePlanItemAsync refused a vocabulary review without vocabulary context.");
            return null;
        }

        var today = ResolveTodayKey();
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var planFacts = await db.PlanOfItem(normalizedUserId, today, normalizedPlanItemId)
            .AsNoTracking()
            .Select(plan => plan.FocusVocabularyFacts)
            .SingleOrDefaultAsync(ct);
        if (planFacts is null
            && !await db.PlanOfItem(normalizedUserId, today, normalizedPlanItemId).AsNoTracking().AnyAsync(ct))
        {
            _logger.LogWarning("ValidatePlanItemAsync refused an item because no current plan exists.");
            return null;
        }

        var completion = await db.DailyPlanCompletions
            .AsNoTracking()
            .SingleOrDefaultAsync(row =>
                row.UserProfileId == normalizedUserId
                && row.Date == today
                && row.PlanItemId == normalizedPlanItemId
                && !row.IsArchived
                && !row.PlanItemId.StartsWith("adhoc-"), ct);
        if (completion is null
            || !string.Equals(completion.ActivityType, expectedActivityType.ToString(), StringComparison.Ordinal)
            || !string.Equals(NormalizeOptionalId(completion.ResourceId), normalizedResourceId, StringComparison.Ordinal)
            || !string.Equals(NormalizeOptionalId(completion.SkillId), normalizedSkillId, StringComparison.Ordinal))
        {
            _logger.LogWarning("ValidatePlanItemAsync refused a stale or mismatched current-plan item.");
            return null;
        }

        if (distinctWordIds.Count > 0)
        {
            var reachableCount = await CountReachableWordsAsync(
                db, normalizedUserId, normalizedResourceId, distinctWordIds, ct);
            if (reachableCount != distinctWordIds.Count)
            {
                _logger.LogWarning("ValidatePlanItemAsync refused vocabulary outside the explicit user's launch graph.");
                return null;
            }

            var focusVocabularyIds = DeserializeFocusVocabularyFacts(planFacts);
            if (focusVocabularyIds.Count > 0
                && distinctWordIds.Any(id => !focusVocabularyIds.Contains(id, StringComparer.Ordinal)))
            {
                _logger.LogWarning("ValidatePlanItemAsync refused vocabulary outside the current plan focus.");
                return null;
            }
        }

        return new ValidatedPlanItemProgress(
            completion.PlanItemId,
            completion.MinutesSpent,
            completion.EstimatedMinutes);
    }

    public async Task<bool> UpdatePlanItemProgressAsync(
        string userId,
        string planItemId,
        int minutesSpent,
        CancellationToken ct = default)
    {
        var normalizedUserId = NormalizeRequiredId(userId);
        var normalizedPlanItemId = NormalizeRequiredId(planItemId);
        if (normalizedUserId is null || normalizedPlanItemId is null)
        {
            _logger.LogWarning("Explicit-user plan progress update refused an empty identifier.");
            return false;
        }

        var today = ResolveTodayKey();
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var existing = await db.DailyPlanCompletions
            .SingleOrDefaultAsync(row =>
                row.Date == today
                && row.PlanItemId == normalizedPlanItemId
                && row.UserProfileId == normalizedUserId
                && !row.IsArchived, ct);
        if (existing is null)
        {
            _logger.LogWarning("Explicit-user plan progress update refused a missing current-plan item.");
            return false;
        }

        existing.MinutesSpent = minutesSpent;
        existing.UpdatedAt = DateTime.UtcNow;
        if (!existing.IsCompleted && minutesSpent >= existing.EstimatedMinutes)
        {
            existing.IsCompleted = true;
            existing.CompletedAt = DateTime.UtcNow;
        }

        await db.SaveChangesAsync(ct);
        if (_syncService != null)
            await _syncService.TriggerSyncAsync();
        return true;
    }

    public async Task UpdatePlanItemProgressAsync(string planItemId, int minutesSpent, CancellationToken ct = default)
    {
        _logger.LogDebug("UpdatePlanItemProgressAsync - planItemId={PlanItemId}, minutesSpent={MinutesSpent}", planItemId, minutesSpent);

        // Get user profile
        var userProfile = await _userProfileRepo.GetAsync();
        if (userProfile == null)
        {
            _logger.LogWarning("No user profile found - cannot update plan item progress");
            return;
        }

        // Resolve today via IPlanDateContext so the key matches plan generation across timezones.
        var today = ResolveTodayKey();
        _logger.LogDebug("Plan-today key: {Today:yyyy-MM-dd}", today);

        // Update database FIRST - this should always work if plan was initialized
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var existing = await db.DailyPlanCompletions
            .FirstOrDefaultAsync(c => c.Date == today && c.PlanItemId == planItemId
                && c.UserProfileId == userProfile.Id && !c.IsArchived, ct);

        if (existing != null)
        {
            existing.MinutesSpent = minutesSpent;
            existing.UpdatedAt = DateTime.UtcNow;

            // Check for completion: mark complete when time spent meets or exceeds the estimate
            if (!existing.IsCompleted && minutesSpent >= existing.EstimatedMinutes)
            {
                existing.IsCompleted = true;
                existing.CompletedAt = DateTime.UtcNow;
                _logger.LogInformation("Plan item '{PlanItemId}' completed! {MinutesSpent}/{EstimatedMinutes} min",
                    planItemId, minutesSpent, existing.EstimatedMinutes);
            }

            await db.SaveChangesAsync(ct);
            if (_syncService != null) await _syncService.TriggerSyncAsync();
            _logger.LogDebug("Updated database record to {MinutesSpent} minutes (completed={IsCompleted}) and synced",
                minutesSpent, existing.IsCompleted);
        }
        else
        {
            if (await db.DailyPlanCompletions.AsNoTracking().AnyAsync(c =>
                    c.Date == today && c.PlanItemId == planItemId
                    && c.UserProfileId == userProfile.Id && c.IsArchived, ct))
            {
                _cache.InvalidateTodaysPlan(today);
                _logger.LogWarning("Refused progress for a displaced plan item.");
                return;
            }

            _logger.LogDebug("No DailyPlanCompletion record found for planItemId='{PlanItemId}' on {Today:yyyy-MM-dd} — creating one", planItemId, today);

            // Create a new record from cached plan data to prevent data loss
            var cachedPlan = _cache.GetTodaysPlan(today);
            var planItem = cachedPlan?.Items.FirstOrDefault(i => i.Id == planItemId);
            if (planItem != null)
            {
                var isNowComplete = minutesSpent >= planItem.EstimatedMinutes;
                var completion = new DailyPlanCompletion
                {
                    Id = Guid.NewGuid().ToString(),
                    UserProfileId = userProfile.Id,
                    Language = PlanLanguage.Normalize(userProfile.TargetLanguage),
                    Date = today,
                    PlanItemId = planItemId,
                    ActivityType = planItem.ActivityType.ToString(),
                    ResourceId = planItem.ResourceId,
                    SkillId = planItem.SkillId,
                    IsCompleted = isNowComplete,
                    CompletedAt = isNowComplete ? DateTime.UtcNow : null,
                    MinutesSpent = minutesSpent,
                    EstimatedMinutes = planItem.EstimatedMinutes,
                    Priority = planItem.Priority,
                    TitleKey = planItem.TitleKey,
                    DescriptionKey = planItem.DescriptionKey,
                    Rationale = "",
                    CreatedAt = DateTime.UtcNow,
                    UpdatedAt = DateTime.UtcNow
                };

                try
                {
                    await db.DailyPlanCompletions.AddAsync(completion, ct);
                    await db.SaveChangesAsync(ct);
                    if (_syncService != null) await _syncService.TriggerSyncAsync();
                    _logger.LogInformation("Created missing DailyPlanCompletion for '{PlanItemId}' ({MinutesSpent} min, completed={IsCompleted})",
                        planItemId, minutesSpent, isNowComplete);
                }
                catch (DbUpdateException ex) when (ex.InnerException?.Message.Contains("UNIQUE", StringComparison.OrdinalIgnoreCase) == true)
                {
                    _logger.LogDebug("Duplicate record detected for '{PlanItemId}' — likely concurrent save, safe to ignore", planItemId);
                }
            }
            else
            {
                _logger.LogWarning("Cannot create completion record — plan item '{PlanItemId}' not found in cache", planItemId);
            }
        }

        // Also update cache if it exists (optional, for UI responsiveness)
        var plan = _cache.GetTodaysPlan(today);
        if (plan != null)
        {
            _logger.LogDebug("Cache exists - updating cache too");

            var item = plan.Items.FirstOrDefault(i => i.Id == planItemId);
            if (item != null)
            {
                // Check completion in cache too
                var isNowComplete = item.IsCompleted || minutesSpent >= item.EstimatedMinutes;
                var updatedItem = item with
                {
                    MinutesSpent = minutesSpent,
                    IsCompleted = isNowComplete,
                    CompletedAt = isNowComplete ? (item.CompletedAt ?? DateTime.UtcNow) : null
                };
                var itemIndex = plan.Items.IndexOf(item);
                if (itemIndex >= 0)
                {
                    plan.Items[itemIndex] = updatedItem;
                }

                // Recalculate completion percentage and completed count
                var totalMinutesSpent = plan.Items.Sum(i => i.MinutesSpent);
                var totalEstimatedMinutes = plan.Items.Sum(i => i.EstimatedMinutes);
                var completionPercentage = totalEstimatedMinutes > 0
                    ? Math.Min(100, (totalMinutesSpent / (double)totalEstimatedMinutes) * 100)
                    : 0;

                var updatedPlan = plan with
                {
                    CompletionPercentage = completionPercentage,
                    CompletedCount = plan.Items.Count(i => i.IsCompleted)
                };
                _cache.UpdateTodaysPlan(today, updatedPlan);
                _logger.LogDebug("Cache updated - {Completed}/{Total} complete, {Percentage:F0}%",
                    updatedPlan.CompletedCount, updatedPlan.TotalCount, completionPercentage);
            }
        }
        else
        {
            _logger.LogDebug("ℹNo cached plan - database updated successfully, cache skipped");
        }
    }

    private Task<int> GetVocabDueCountAsync(DateTime todayKey, CancellationToken ct) =>
        _progressRepo.GetDueVocabCountAsync(DueCutoffFor(todayKey));

    // todayKey is the plan's calendar-day key (local date labeled UTC). NextReviewDate is a
    // UTC instant, so a word is due by the last instant of that local day, as the plan counts it.
    private DateTime DueCutoffFor(DateTime todayKey)
    {
        var dateContext = _serviceProvider.GetService(typeof(IPlanDateContext)) as IPlanDateContext;
        return dateContext is null
            ? DateTime.SpecifyKind(todayKey.Date.AddDays(1).AddTicks(-1), DateTimeKind.Utc)
            : dateContext.DueCutoffUtc(DateOnly.FromDateTime(todayKey));
    }

    public Task<string> StartAdHocSessionAsync(
        PlanActivityType activityType,
        string? resourceId,
        string? skillId,
        int estimatedMinutes = 10,
        CancellationToken ct = default) =>
        StartAdHocSessionAsync(
            activityType,
            resourceId,
            skillId,
            vocabularyWordIds: null,
            estimatedMinutes: estimatedMinutes,
            ct: ct);

    public async Task<string> StartAdHocSessionAsync(
        PlanActivityType activityType,
        string? resourceId,
        string? skillId,
        IReadOnlyCollection<string>? vocabularyWordIds,
        int estimatedMinutes = 10,
        CancellationToken ct = default)
    {
        var userProfile = await _userProfileRepo.GetAsync();
        if (userProfile == null)
        {
            _logger.LogWarning("No user profile found - cannot start ad-hoc session");
            return string.Empty;
        }

        return await StartAdHocSessionAsync(
            userProfile.Id,
            activityType,
            resourceId,
            skillId,
            vocabularyWordIds,
            estimatedMinutes,
            ct);
    }

    public async Task<string> StartAdHocSessionAsync(
        string userId,
        PlanActivityType activityType,
        string? resourceId,
        string? skillId,
        IReadOnlyCollection<string>? vocabularyWordIds,
        int estimatedMinutes = 10,
        CancellationToken ct = default)
    {
        var normalizedUserId = NormalizeRequiredId(userId);
        if (normalizedUserId is null)
        {
            _logger.LogWarning("Explicit-user ad-hoc session refused because no user was supplied.");
            return string.Empty;
        }

        var planItemId = $"adhoc-{Guid.NewGuid()}";
        var today = ResolveTodayKey();
        var normalizedResourceId = string.IsNullOrWhiteSpace(resourceId) ? null : resourceId.Trim();
        var normalizedSkillId = string.IsNullOrWhiteSpace(skillId) ? null : skillId.Trim();

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        if (!await db.UserProfiles.AnyAsync(profile => profile.Id == normalizedUserId, ct))
        {
            _logger.LogWarning("Explicit-user ad-hoc session refused because the user does not exist.");
            return string.Empty;
        }

        if (!await IsOwnedAdHocContextAsync(
                db,
                normalizedUserId,
                normalizedResourceId,
                normalizedSkillId,
                vocabularyWordIds,
                ct))
        {
            _logger.LogWarning("StartAdHocSessionAsync refused missing, unowned, or mixed-owner activity context.");
            return string.Empty;
        }

        var completion = new DailyPlanCompletion
        {
            Id = Guid.NewGuid().ToString(),
            UserProfileId = normalizedUserId,
            Date = today,
            PlanItemId = planItemId,
            ActivityType = activityType.ToString(),
            ResourceId = normalizedResourceId,
            SkillId = normalizedSkillId,
            IsCompleted = false,
            CompletedAt = null,
            MinutesSpent = 0,
            EstimatedMinutes = estimatedMinutes,
            Priority = 999, // sort after plan items
            TitleKey = $"Activity_{activityType}",
            DescriptionKey = string.Empty,
            Rationale = string.Empty,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        await db.DailyPlanCompletions.AddAsync(completion, ct);
        await db.SaveChangesAsync(ct);
        if (_syncService != null) await _syncService.TriggerSyncAsync();

        _logger.LogInformation("Started ad-hoc session '{PlanItemId}' for {ActivityType} (resource={ResourceId}, skill={SkillId})",
            planItemId, activityType, normalizedResourceId ?? "none", normalizedSkillId ?? "none");

        return planItemId;
    }

    public async Task<bool> DiscardAdHocSessionAsync(
        string userId,
        string planItemId,
        CancellationToken ct = default)
    {
        var normalizedUserId = NormalizeRequiredId(userId);
        var normalizedPlanItemId = NormalizeRequiredId(planItemId);
        if (normalizedUserId is null
            || normalizedPlanItemId is null
            || !normalizedPlanItemId.StartsWith("adhoc-", StringComparison.Ordinal))
        {
            _logger.LogWarning("DiscardAdHocSessionAsync refused an invalid session identity.");
            return false;
        }

        var today = ResolveTodayKey();
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var completion = await db.DailyPlanCompletions
            .SingleOrDefaultAsync(row =>
                row.UserProfileId == normalizedUserId
                && row.Date == today
                && row.PlanItemId == normalizedPlanItemId
                && !row.IsArchived
                && row.MinutesSpent == 0
                && !row.IsCompleted, ct);
        if (completion is null)
            return false;

        db.DailyPlanCompletions.Remove(completion);
        await db.SaveChangesAsync(ct);
        if (_syncService != null)
            await _syncService.TriggerSyncAsync();
        return true;
    }

    private static string? NormalizeRequiredId(string? value)
    {
        var normalized = value?.Trim();
        return string.IsNullOrWhiteSpace(normalized) ? null : normalized;
    }

    private static string? NormalizeOptionalId(string? value) => NormalizeRequiredId(value);

    private static async Task<bool> IsOwnedAdHocContextAsync(
        ApplicationDbContext db,
        string userId,
        string? resourceId,
        string? skillId,
        IReadOnlyCollection<string>? vocabularyWordIds,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(userId))
            return false;

        if (resourceId is not null
            && !await db.LearningResources.AnyAsync(
                resource => resource.Id == resourceId && resource.UserProfileId == userId,
                ct))
        {
            return false;
        }

        if (skillId is not null
            && !await db.SkillProfiles.AnyAsync(
                skill => skill.Id == skillId && skill.UserProfileId == userId,
                ct))
        {
            return false;
        }

        if (vocabularyWordIds is null || vocabularyWordIds.Count == 0)
            return true;

        if (vocabularyWordIds.Any(string.IsNullOrWhiteSpace))
            return false;

        var distinctWordIds = vocabularyWordIds
            .Select(id => id.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToList();

        return await CountReachableWordsAsync(db, userId, resourceId, distinctWordIds, ct)
            == distinctWordIds.Count;
    }

    /// <summary>
    /// How many of <paramref name="wordIds"/> an activity of <paramref name="userId"/> may use:
    /// their own words (the one ownership rule), every one of them when the
    /// activity names no resource (a word with no resource is still theirs), or those the named
    /// resource of theirs links.
    /// </summary>
    private static Task<int> CountReachableWordsAsync(ApplicationDbContext db, string userId,
        string? resourceId, IReadOnlyCollection<string> wordIds, CancellationToken ct) =>
        resourceId is null
            ? db.VocabularyWords.OwnedBy(userId).CountAsync(word => wordIds.Contains(word.Id), ct)
            : db.VocabularyWords.OwnedBy(userId)
                .Where(word => wordIds.Contains(word.Id)
                    && db.ResourceVocabularyMappings.Any(mapping =>
                        mapping.VocabularyWordId == word.Id && mapping.ResourceId == resourceId
                        && db.LearningResources.Any(resource =>
                            resource.Id == resourceId && resource.UserProfileId == userId)))
                .CountAsync(ct);

    private async Task<TodaysPlan> EnrichPlanWithCompletionDataAsync(TodaysPlan plan, CancellationToken ct)
    {
        _logger.LogDebug("Enriching plan with completion data for {Date:yyyy-MM-dd}", plan.GeneratedForDate);

        // Get user profile
        var userProfile = await _userProfileRepo.GetAsync();
        if (userProfile == null)
        {
            _logger.LogWarning("No user profile found - cannot enrich plan");
            return plan;
        }

        // Load completion data from database
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var language = PlanLanguage.Normalize(userProfile.TargetLanguage);
        var completions = await db.DailyPlanCompletions
            .Where(c => c.Date == plan.GeneratedForDate.Date
                && c.UserProfileId == userProfile.Id
                && c.Language == language
                && !c.IsArchived)
            .ToListAsync(ct);

        _logger.LogDebug("Found {Count} completion records", completions.Count);

        // Create dictionary for O(1) lookup
        var duplicateCompletionCount = completions
            .GroupBy(c => c.PlanItemId)
            .Count(g => g.Count() > 1);
        if (duplicateCompletionCount > 0)
        {
            _logger.LogWarning(
                "Found {Count} duplicate DailyPlanCompletion records for {Date:yyyy-MM-dd}. Using the most recently updated record for each plan item.",
                duplicateCompletionCount,
                plan.GeneratedForDate);
        }

        var completionDict = completions
            .GroupBy(c => c.PlanItemId)
            .ToDictionary(
                g => g.Key,
                g => g.OrderByDescending(c => c.UpdatedAt)
                    .ThenByDescending(c => c.CompletedAt ?? DateTime.MinValue)
                    .ThenByDescending(c => c.CreatedAt)
                    .First());

        // Update each plan item with completion data
        var enrichedItems = plan.Items.Select(item =>
        {
            if (completionDict.TryGetValue(item.Id, out var completion))
            {
                // Self-healing: if time spent meets/exceeds estimate, treat as complete
                // even if IsCompleted flag wasn't set (e.g., due to save race condition)
                var effectiveCompleted = completion.IsCompleted
                    || (completion.EstimatedMinutes > 0 && completion.MinutesSpent >= completion.EstimatedMinutes);
                _logger.LogDebug("  {TitleKey}: {MinutesSpent} min, dbCompleted={DbCompleted}, effectiveCompleted={EffectiveCompleted}",
                    item.TitleKey, completion.MinutesSpent, completion.IsCompleted, effectiveCompleted);
                return item with
                {
                    IsCompleted = effectiveCompleted,
                    CompletedAt = completion.CompletedAt ?? (effectiveCompleted ? DateTime.UtcNow : null),
                    MinutesSpent = completion.MinutesSpent
                };
            }
            return item;
        }).ToList();

        // Recalculate plan statistics
        var totalMinutesSpent = enrichedItems.Sum(i => i.MinutesSpent);
        var totalEstimatedMinutes = enrichedItems.Sum(i => i.EstimatedMinutes);
        var completionPercentage = totalEstimatedMinutes > 0
            ? Math.Min(100, (totalMinutesSpent / (double)totalEstimatedMinutes) * 100)
            : 0;

        var enrichedPlan = plan with
        {
            Items = enrichedItems,
            CompletedCount = enrichedItems.Count(i => i.IsCompleted),
            CompletionPercentage = completionPercentage
        };

        _logger.LogDebug("Plan enriched: {Percentage:F0}% complete ({Spent}/{Estimated} min)", completionPercentage, totalMinutesSpent, totalEstimatedMinutes);

        return enrichedPlan;
    }

    /// <summary>
    /// Plan freshness check: removes focus vocabulary words from the plan that are no
    /// longer due (NextReviewDate > now AND TotalAttempts > 0). Brand-new words (0 attempts)
    /// are kept because they haven't been studied yet. This prevents the stale-pin bug where
    /// studying a word mid-day doesn't remove it from the rest of the day's plan.
    ///
    /// Decision: this runs at serve-time (GetCachedPlanAsync) rather than in the quiz UI
    /// because it ensures ALL consumers of the plan (dashboard preview, activity list, API)
    /// see a consistent set of focus words. The VocabQuiz DueOnly filter is a secondary
    /// guard at the quiz level; this is the primary data-layer enforcement.
    /// </summary>
    private async Task<TodaysPlan> ApplyFocusVocabularyFreshnessAsync(TodaysPlan plan, CancellationToken ct)
    {
        var allFocusIds = plan.FocusVocabularyIds;
        if (allFocusIds == null || allFocusIds.Count == 0)
            return plan;

        // Load progress for all focus words scoped to the active user.
        // GetByWordIdsForUserAsync enforces the UserId filter server-side
        // and returns an empty list when no active user is available,
        // which safely preserves all focus words (no erroneous drops).
        // Freshness is a best-effort serve-time refinement — never let a
        // transient DB error 500 the Blazor circuit; fail open (serve as-is).
        List<SentenceStudio.Shared.Models.VocabularyProgress> progressList;
        try
        {
            progressList = await _progressRepo.GetByWordIdsForUserAsync(allFocusIds.ToList());
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Plan freshness: progress lookup failed — serving plan unfiltered");
            return plan;
        }
        var progressByWordId = progressList
            .GroupBy(p => p.VocabularyWordId)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

        // NextReviewDate is a UTC instant on every store (VocabularyProgressService
        // writes DateTime.UtcNow; VocabularyProgress.IsDueForReview reads UtcNow).
        // A word the plan holds because it is due by the end of the local day stays in it.
        var now = (_serviceProvider.GetService(typeof(IPlanDateContext)) as IPlanDateContext)?.DueCutoffUtc()
            ?? DateTime.UtcNow;
        var freshIds = new List<string>(allFocusIds.Count);
        var mode = await _progressRepo.GetLearningModeAsync();

        foreach (var wordId in allFocusIds)
        {
            if (!progressByWordId.TryGetValue(wordId, out var progress))
            {
                // No progress record = brand new word, keep it
                freshIds.Add(wordId);
                continue;
            }

            // A Known word is never scheduled (a word marked Known has no attempts and no
            // review date, so the checks below would keep it).
            if (VocabularyKnownRule.IsKnown(progress, mode))
                continue;

            if (progress.TotalAttempts == 0)
            {
                // Zero attempts = never studied, keep it
                freshIds.Add(wordId);
                continue;
            }

            // Word has been attempted: only keep if still due, or if the learner chose this set
            // through Sam ("study food words today"), where practising one keeps it in the set.
            if (plan.FocusChosenByLearner
                || progress.NextReviewDate == null || progress.NextReviewDate.Value <= now)
            {
                freshIds.Add(wordId);
            }
            else
            {
                _logger.LogDebug(
                    "Plan freshness: dropping word '{WordId}' — NextReviewDate {NextReview:yyyy-MM-dd} > now, {Attempts} attempts",
                    wordId, progress.NextReviewDate.Value, progress.TotalAttempts);
            }
        }

        if (freshIds.Count == allFocusIds.Count)
            return plan; // No change

        _logger.LogInformation(
            "Plan freshness: filtered {Removed} no-longer-due words from plan ({Remaining} remaining)",
            allFocusIds.Count - freshIds.Count, freshIds.Count);

        // Rebuild the plan with filtered focus vocabulary
        var updatedItems = plan.Items.Select(item =>
        {
            if (item.FocusVocabularyIds == null || item.FocusVocabularyIds.Count == 0)
                return item;

            var filteredItemFocus = item.FocusVocabularyIds
                .Where(id => freshIds.Contains(id))
                .ToList();

            return item with { FocusVocabularyIds = filteredItemFocus };
        }).ToList();

        return plan with
        {
            Items = updatedItems,
            FocusVocabularyIds = freshIds
        };
    }

    /// <summary>
    /// Validates plan activities against current resource state.
    /// Removes activities whose prerequisites are no longer met (e.g., Reading without transcript).
    /// </summary>
    private async Task<TodaysPlan> ValidatePlanActivitiesAsync(TodaysPlan plan, CancellationToken ct)
    {
        var resourceIds = plan.Items
            .Where(i => !string.IsNullOrEmpty(i.ResourceId))
            .Select(i => i.ResourceId!)
            .Distinct()
            .ToList();

        if (!resourceIds.Any())
            return plan;

        var resources = await _resourceRepo.GetAllResourcesLightweightAsync();
        var resourceLookup = resources
            .GroupBy(r => r.Id)
            .ToDictionary(g => g.Key, g => g.First());

        var validItems = plan.Items.Where(item =>
        {
            if (string.IsNullOrEmpty(item.ResourceId))
                return true;

            if (!resourceLookup.TryGetValue(item.ResourceId, out var resource))
                return true; // keep items for unknown resources (might be server-side)

            return item.ActivityType switch
            {
                PlanActivityType.Reading => !string.IsNullOrWhiteSpace(resource.Transcript),
                PlanActivityType.VideoWatching => !string.IsNullOrEmpty(resource.MediaUrl),
                _ => true
            };
        }).ToList();

        if (validItems.Count == plan.Items.Count)
            return plan;

        _logger.LogInformation("Filtered {Removed} infeasible plan items (e.g., Reading without transcript)",
            plan.Items.Count - validItems.Count);

        return plan with
        {
            Items = validItems,
            TotalCount = validItems.Count,
            CompletionPercentage = validItems.Count > 0
                ? validItems.Count(i => i.IsCompleted) / (double)validItems.Count * 100
                : 0
        };
    }

    private Task<List<UserActivity>> GetRecentActivityHistoryAsync(int days, CancellationToken ct)
    {
        var fromDate = DateTime.UtcNow.AddDays(-days);
        return _activityRepo.GetByDateRangeAsync(fromDate, DateTime.UtcNow);
    }

    private async Task<LearningResource?> SelectOptimalResourceAsync(List<UserActivity> recentHistory, CancellationToken ct)
    {
        var resources = await _resourceRepo.GetResourcesInTargetLanguageAsync(cancellationToken: ct);
        if (!resources.Any()) return null;

        var recentResourceIds = recentHistory
            .Where(a => !string.IsNullOrEmpty(a.Input))
            .Select(a => a.Input!)
            .Distinct()
            .ToHashSet();

        var candidates = resources
            .Where(r => !recentResourceIds.Contains(r.Id))
            .ToList();

        if (!candidates.Any())
        {
            return resources.OrderBy(r => r.UpdatedAt).First();
        }

        return candidates.First();
    }

    private async Task<SkillProfile?> SelectOptimalSkillAsync(List<UserActivity> recentHistory, CancellationToken ct)
    {
        var skills = await _skillRepo.ListInTargetLanguageAsync(cancellationToken: ct);
        if (!skills.Any()) return null;

        return skills.First();
    }

    private PlanActivityType DetermineInputActivity(LearningResource resource, List<UserActivity> recentHistory)
    {
        var lastReading = recentHistory
            .Where(a => a.Activity == "Reading")
            .OrderByDescending(a => a.CreatedAt)
            .FirstOrDefault();

        if (lastReading == null || (DateTime.UtcNow - lastReading.CreatedAt).TotalDays >= 2)
            return PlanActivityType.Reading;

        return PlanActivityType.Listening;
    }

    private PlanActivityType DetermineOutputActivity(SkillProfile skill, List<UserActivity> recentHistory)
    {
        var recentOutput = recentHistory
            .Where(a => a.Activity is "Shadowing" or "Cloze" or "Translation")
            .OrderByDescending(a => a.CreatedAt)
            .FirstOrDefault();

        if (recentOutput == null)
            return PlanActivityType.Shadowing;

        return recentOutput.Activity switch
        {
            "Shadowing" => PlanActivityType.Cloze,
            "Cloze" => PlanActivityType.Translation,
            "Translation" => PlanActivityType.Shadowing,
            _ => PlanActivityType.Shadowing
        };
    }

    private async Task<StreakInfo> GetStreakInfoAsync(CancellationToken ct)
    {
        var activities = await _activityRepo.GetByDateRangeAsync(
            DateTime.UtcNow.AddDays(-90),
            DateTime.UtcNow);

        if (!activities.Any())
        {
            return new StreakInfo(0, 0, null);
        }

        var dateContext = _serviceProvider.GetService(typeof(IPlanDateContext)) as IPlanDateContext
            ?? new PlanDateContext(TimeZoneInfo.Utc);
        return ComputeStreak(activities.Select(a => a.CreatedAt), dateContext);
    }

    /// <summary>
    /// A streak counts the learner's LOCAL calendar days ending today (or yesterday).
    /// <see cref="UserActivity.CreatedAt"/> is a UTC instant, so each instant is converted to the
    /// learner's local day before grouping; grouping by the UTC date would split or merge days
    /// by the learner's offset (an evening in US Central or a morning in Korea).
    /// </summary>
    internal static StreakInfo ComputeStreak(
        IEnumerable<DateTime> activityInstantsUtc, IPlanDateContext dateContext)
    {
        var sortedDates = activityInstantsUtc
            .Select(instant => dateContext.ToUserLocal(instant).ToDateTime(TimeOnly.MinValue))
            .Distinct()
            .OrderByDescending(d => d)
            .ToList();
        if (sortedDates.Count == 0)
            return new StreakInfo(0, 0, null);

        var currentStreak = 0;
        var longestStreak = 0;
        var lastDate = dateContext.UserLocalDate.ToDateTime(TimeOnly.MinValue);

        foreach (var date in sortedDates)
        {
            if ((lastDate - date).TotalDays <= 1)
            {
                currentStreak++;
                longestStreak = Math.Max(longestStreak, currentStreak);
                lastDate = date;
            }
            else
            {
                break;
            }
        }

        return new StreakInfo(
            CurrentStreak: currentStreak,
            LongestStreak: longestStreak,
            LastPracticeDate: sortedDates.FirstOrDefault()
        );
    }

    private Task CachePlanAsync(TodaysPlan plan, CancellationToken ct)
    {
        // Use the plan's own generated-for date so the cache key always matches the data,
        // even if the calling context's "today" has drifted.
        _cache.SetTodaysPlan(plan.GeneratedForDate.Date, plan);
        return Task.CompletedTask;
    }

    private static string? SerializeFocusVocabularyFacts(IReadOnlyList<string>? focusVocabularyIds)
        => PlanFactsSerializer.SerializeFocusVocabularyFacts(focusVocabularyIds);

    private static string? SerializeNarrativeFacts(PlanNarrative? narrative)
    {
        if (narrative is null)
        {
            return null;
        }

        var facts = new NarrativeFactsDto
        {
            Story = narrative.Story,
            FocusAreas = narrative.FocusAreas?.ToList(),
            Resources = narrative.Resources?
                .Select(r => new NarrativeResourceFactsDto
                {
                    Id = r.Id,
                    Title = r.Title,
                    MediaType = r.MediaType,
                    SelectionReason = r.SelectionReason
                })
                .ToList(),
            VocabInsight = narrative.VocabInsight is null
                ? null
                : new NarrativeVocabInsightFactsDto
                {
                    TotalDue = narrative.VocabInsight.TotalDue,
                    ReviewCount = narrative.VocabInsight.ReviewCount,
                    NewCount = narrative.VocabInsight.NewCount,
                    AverageMastery = narrative.VocabInsight.AverageMastery,
                    StrugglingCategories = narrative.VocabInsight.StrugglingCategories?
                        .Select(t => new NarrativeTagInsightFactsDto
                        {
                            Tag = t.Tag,
                            WordCount = t.WordCount,
                            AverageAccuracy = t.AverageAccuracy,
                            TotalAttempts = t.TotalAttempts
                        })
                        .ToList(),
                    SampleStrugglingWords = narrative.VocabInsight.SampleStrugglingWords?.ToList(),
                    PreviewWords = narrative.VocabInsight.PreviewWords?
                        .Select(w => new NarrativePreviewWordFactsDto
                        {
                            WordId = w.WordId,
                            TargetTerm = w.TargetTerm,
                            NativeTerm = w.NativeTerm
                        })
                        .ToList(),
                    PatternInsight = narrative.VocabInsight.PatternInsight
                }
        };

        return PlanFactsSerializer.SerializeNarrativeFacts(facts);
    }

    private static string? SerializeRationaleFacts(string? rationale)
        => PlanFactsSerializer.SerializeRationaleFacts(rationale);

    private static List<string> DeserializeFocusVocabularyFacts(string? json)
        => PlanFactsSerializer.DeserializeFocusVocabularyFacts(json);

    private static List<string> NormalizeFocusVocabularyIds(IEnumerable<string>? focusVocabularyIds)
        => PlanFactsSerializer.NormalizeFocusVocabularyIds(focusVocabularyIds);

    private static bool ShouldUsePlanFocusVocabularyIds(PlanActivityType activityType)
    {
        return activityType is PlanActivityType.VocabularyReview
            or PlanActivityType.VocabularyGame
            or PlanActivityType.Cloze
            or PlanActivityType.Writing
            or PlanActivityType.Translation
            or PlanActivityType.Reading;
    }

    // Facts DTOs hoisted to PlanFactsSerializer (shared with PlanService).
    // DO NOT re-introduce private DTOs here — any drift breaks the CoreSync
    // round-trip silently. See PlanFactsSerializer.cs class docstring.

    /// <summary>
    /// Pre-create DailyPlanCompletion records for all plan items.
    /// This ensures progress can be saved even if cache is lost during the day.
    /// </summary>
    private async Task InitializePlanCompletionRecordsAsync(TodaysPlan plan, CancellationToken ct)
    {
        _logger.LogDebug("Initializing DailyPlanCompletion records for {Count} plan items", plan.Items.Count);

        // Get user profile
        var userProfile = await _userProfileRepo.GetAsync();
        if (userProfile == null)
        {
            _logger.LogWarning("No user profile found - cannot initialize plan completion records");
            return;
        }

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var nowUtc = DateTime.UtcNow;
        var planFocusVocabularyIds = NormalizeFocusVocabularyIds(
            plan.FocusVocabularyIds ?? plan.Items.SelectMany(i => i.FocusVocabularyIds ?? Array.Empty<string>()));
        var focusVocabularyFactsJson = SerializeFocusVocabularyFacts(planFocusVocabularyIds);
        var narrativeFactsJson = SerializeNarrativeFacts(plan.Narrative);
        var rationaleFactsJson = SerializeRationaleFacts(plan.Rationale);
        var language = PlanLanguage.Normalize(userProfile.TargetLanguage);
        var planRow = await db.DailyPlans.ForDay(userProfile.Id, plan.GeneratedForDate.Date, language)
            .FirstOrDefaultAsync(ct);
        if (planRow is null)
        {
            db.DailyPlans.Add(new DailyPlan
            {
                Id = Guid.NewGuid().ToString("N"),
                UserProfileId = userProfile.Id,
                Language = language,
                Date = plan.GeneratedForDate.Date,
                GeneratedAtUtc = nowUtc,
                Strategy = "deterministic",
                FocusVocabularyFacts = focusVocabularyFactsJson,
                NarrativeFacts = narrativeFactsJson,
                RationaleFacts = rationaleFactsJson,
                CreatedAt = nowUtc,
                UpdatedAt = nowUtc
            });
        }
        else
        {
            // Don't clobber previously-good facts with NULL — the fallback plan
            // path (exception recovery) constructs a TodaysPlan with null Narrative
            // and null Rationale; we must not destroy a previously-built plan row
            // in that case. Coalesce on null only. (Fallback FocusVocabularyIds
            // are also null/empty → SerializeFocusVocabularyFacts returns null,
            // so the same coalesce protects FocusVocabularyFacts.)
            // Regression-guarded by NarrativeFacts_FallbackPlanDoesNotClobberPreviousFacts_SqliteRoundTrip.
            // A set the learner chose through Sam keeps its marker when the same words are saved
            // again, so serve-time trimming keeps treating it as theirs.
            if (focusVocabularyFactsJson is not null
                && PlanFactsSerializer.IsCoachFocus(planRow.FocusVocabularyFacts)
                && DeserializeFocusVocabularyFacts(planRow.FocusVocabularyFacts).SequenceEqual(planFocusVocabularyIds))
            {
                focusVocabularyFactsJson = planRow.FocusVocabularyFacts;
            }
            planRow.FocusVocabularyFacts = focusVocabularyFactsJson ?? planRow.FocusVocabularyFacts;
            planRow.NarrativeFacts = narrativeFactsJson ?? planRow.NarrativeFacts;
            planRow.RationaleFacts = rationaleFactsJson ?? planRow.RationaleFacts;
            planRow.UpdatedAt = nowUtc;
            if (planRow.GeneratedAtUtc == default)
            {
                planRow.GeneratedAtUtc = nowUtc;
            }
            if (string.IsNullOrWhiteSpace(planRow.Strategy))
            {
                planRow.Strategy = "deterministic";
            }
        }

        foreach (var item in plan.Items)
        {
            // Check if record already exists
            var existing = await db.DailyPlanCompletions
                .FirstOrDefaultAsync(c => c.Date == plan.GeneratedForDate.Date
                    && c.PlanItemId == item.Id && c.UserProfileId == userProfile.Id
                    && !c.IsArchived, ct);

            // Serialize narrative to JSON once per loop
            string? narrativeJson = null;
            if (plan.Narrative != null)
            {
                narrativeJson = System.Text.Json.JsonSerializer.Serialize(plan.Narrative, SharedJsonContext.Default.PlanNarrative);
            }

            if (existing == null)
            {
                var completion = new DailyPlanCompletion
                {
                    Id = Guid.NewGuid().ToString(),
                    UserProfileId = userProfile.Id,
                    Language = language,
                    Date = plan.GeneratedForDate.Date,
                    PlanItemId = item.Id,
                    ActivityType = item.ActivityType.ToString(),
                    ResourceId = item.ResourceId,
                    SkillId = item.SkillId,
                    IsCompleted = false,
                    MinutesSpent = 0,
                    EstimatedMinutes = item.EstimatedMinutes,
                    Priority = item.Priority,
                    TitleKey = item.TitleKey,
                    DescriptionKey = item.DescriptionKey,
                    Rationale = plan.Rationale ?? string.Empty,
                    NarrativeJson = narrativeJson,
                    CreatedAt = DateTime.UtcNow,
                    UpdatedAt = DateTime.UtcNow
                };
                await db.DailyPlanCompletions.AddAsync(completion, ct);
                _logger.LogDebug("  Created record for {TitleKey}", item.TitleKey);
            }
            else
            {
                // REFRESH (don't skip): the plan re-generation must update the descriptive
                // fields (narrative/rationale/labels/priority) so the dashboard preview never
                // diverges from the activities. PRESERVE user-progress fields
                // (MinutesSpent/IsCompleted/CompletedAt) so we don't destroy work.
                // See the Brot incident — INSERT-only behaviour kept a stale narrative
                // from an earlier pass alive after the canonical pass replaced it.
                existing.ActivityType = item.ActivityType.ToString();
                existing.ResourceId = item.ResourceId;
                existing.SkillId = item.SkillId;
                existing.EstimatedMinutes = item.EstimatedMinutes;
                existing.Priority = item.Priority;
                existing.TitleKey = item.TitleKey;
                existing.DescriptionKey = item.DescriptionKey;
                existing.Rationale = plan.Rationale ?? existing.Rationale;
                existing.NarrativeJson = narrativeJson ?? existing.NarrativeJson;
                existing.UpdatedAt = DateTime.UtcNow;
                _logger.LogDebug("  Refreshed record for {TitleKey} ({MinutesSpent} min preserved)", item.TitleKey, existing.MinutesSpent);
            }
        }

        // Displaced plan items, including untouched ones, remain in activity
        // history. Ad-hoc sessions are independent and stay untouched.
        var currentPlanItemIds = plan.Items.Select(i => i.Id).ToHashSet(StringComparer.Ordinal);
        // Only this language's plan: another language's plan for the day is not displaced.
        var staleRows = await db.DailyPlanCompletions
            .Where(c => c.Date == plan.GeneratedForDate.Date
                && c.UserProfileId == userProfile.Id
                && c.Language == language
                && !c.IsArchived
                && !c.PlanItemId.StartsWith("adhoc-")
                && !currentPlanItemIds.Contains(c.PlanItemId))
            .ToListAsync(ct);
        if (staleRows.Count > 0)
        {
            foreach (var row in staleRows)
            {
                row.IsArchived = true;
                row.UpdatedAt = nowUtc;
            }
            _logger.LogInformation("Archived {Count} displaced plan completion rows.",
                staleRows.Count);
        }

        await db.SaveChangesAsync(ct);
        if (_syncService != null) await _syncService.TriggerSyncAsync();
        _logger.LogDebug("Initialized {Count} DailyPlanCompletion records and synced", plan.Items.Count);
    }

    /// <summary>
    /// Reconstruct a TodaysPlan from DailyPlanCompletion records in the database.
    /// This allows the plan to survive app restarts.
    /// </summary>
    private async Task<TodaysPlan?> ReconstructPlanFromDatabase(DateTime date, CancellationToken ct)
    {
        _logger.LogDebug("Attempting to reconstruct plan from database for {Date:yyyy-MM-dd}", date);

        // Get user profile
        var userProfile = await _userProfileRepo.GetAsync();
        if (userProfile == null)
        {
            _logger.LogWarning("No user profile found - cannot reconstruct plan");
            return null;
        }

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var language = PlanLanguage.Normalize(userProfile.TargetLanguage);
        var completions = await db.DailyPlanCompletions
            .Where(c => c.Date == date.Date
                && c.UserProfileId == userProfile.Id
                && c.Language == language
                && !c.IsArchived
                && !c.PlanItemId.StartsWith("adhoc-"))
            .OrderBy(c => c.Priority)
            .ToListAsync(ct);

        if (!completions.Any())
        {
            _logger.LogDebug("No DailyPlanCompletion records found for {Date:yyyy-MM-dd}", date);
            return null;
        }

        _logger.LogDebug("Found {Count} completion records, reconstructing plan...", completions.Count);

        var planFocusVocabularyFacts = await db.DailyPlans.AsNoTracking()
            .ForDay(userProfile.Id, date.Date, language)
            .Select(p => p.FocusVocabularyFacts)
            .FirstOrDefaultAsync(ct);
        var planFocusVocabularyIds = DeserializeFocusVocabularyFacts(planFocusVocabularyFacts);

        // Pick the FRESHEST surviving completion as the narrative/rationale source.
        // InitializePlanCompletionRecordsAsync now refreshes existing rows + deletes orphaned
        // PlanItemIds from prior plan-gen passes, so all surviving rows should already carry
        // the same narrative. This UpdatedAt-DESC ordering is belt-and-suspenders: if a row
        // survives orphan cleanup (e.g. it has user-progress on it), its narrative will be
        // the most recently refreshed, never the stale one from a previous pass.
        // See the Brot incident.
        var freshest = completions
            .OrderByDescending(c => c.UpdatedAt)
            .ThenByDescending(c => c.CreatedAt)
            .FirstOrDefault();

        // Extract rationale from freshest record (stored redundantly in all records for same date)
        var rationale = freshest?.Rationale ?? string.Empty;

        // Deserialize narrative from freshest record (stored redundantly)
        PlanNarrative? narrative = null;
        var freshestNarrativeJson = freshest?.NarrativeJson;
        if (!string.IsNullOrEmpty(freshestNarrativeJson))
        {
            try
            {
                narrative = System.Text.Json.JsonSerializer.Deserialize(freshestNarrativeJson, SharedJsonContext.Default.PlanNarrative);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to deserialize narrative JSON - plan will have no narrative");
            }
        }

        // Fallback: when the DailyPlan row is missing or has empty FocusVocabularyFacts
        // (e.g. legacy rows written before the AddFocusVocabularyFacts migration, or
        // mobile clients that haven't yet synced the DailyPlan row from the server),
        // hydrate FocusVocabularyIds from the narrative's PreviewWords. The narrative
        // is what powers the dashboard insight & "Preview plan vocabulary" flashcard,
        // so it's the right source to keep activities aligned with the preview.
        if (planFocusVocabularyIds.Count == 0 && narrative?.VocabInsight?.PreviewWords is { Count: > 0 } previewWords)
        {
            planFocusVocabularyIds = NormalizeFocusVocabularyIds(previewWords.Select(w => w.WordId));
            if (planFocusVocabularyIds.Count > 0)
            {
                _logger.LogDebug("Hydrated FocusVocabularyIds from narrative PreviewWords ({Count} ids) — DailyPlan.FocusVocabularyFacts was empty", planFocusVocabularyIds.Count);
            }
        }

        // Convert DailyPlanCompletion records back to PlanItems
        var planItems = new List<DailyPlanItem>();

        foreach (var completion in completions)
        {
            // Derive route and parameters from ActivityType and IDs using PlanConverter
            var activityType = Enum.Parse<PlanActivityType>(completion.ActivityType);
            var focusVocabularyIds = ShouldUsePlanFocusVocabularyIds(activityType)
                ? planFocusVocabularyIds
                : new List<string>();
            var route = PlanConverter.GetRouteForActivity(activityType);
            var routeParams = PlanConverter.BuildRouteParameters(activityType, completion.ResourceId, completion.SkillId, focusVocabularyIds);

            // Self-healing: if time spent meets/exceeds estimate, treat as complete
            var effectiveCompleted = completion.IsCompleted
                || (completion.EstimatedMinutes > 0 && completion.MinutesSpent >= completion.EstimatedMinutes);

            var planItem = new DailyPlanItem(
                Id: completion.PlanItemId,
                TitleKey: completion.TitleKey,
                DescriptionKey: completion.DescriptionKey,
                ActivityType: activityType,
                EstimatedMinutes: completion.EstimatedMinutes,
                Priority: completion.Priority,
                IsCompleted: effectiveCompleted,
                CompletedAt: completion.CompletedAt ?? (effectiveCompleted ? DateTime.UtcNow : null),
                Route: route,
                RouteParameters: routeParams,
                ResourceId: completion.ResourceId,
                ResourceTitle: null, // Will be enriched later if needed
                SkillId: completion.SkillId,
                SkillName: null, // Will be enriched later if needed
                VocabDueCount: null,
                DifficultyLevel: null,
                MinutesSpent: completion.MinutesSpent,
                FocusVocabularyIds: focusVocabularyIds
            );

            planItems.Add(planItem);
            _logger.LogDebug("  Reconstructed: {TitleKey} ({Spent}/{Estimated} min) -> {Route}", completion.TitleKey, completion.MinutesSpent, completion.EstimatedMinutes, route);
        }

        // Calculate overall plan statistics
        var totalMinutesSpent = planItems.Sum(i => i.MinutesSpent);
        var totalEstimatedMinutes = planItems.Sum(i => i.EstimatedMinutes);
        var completionPercentage = totalEstimatedMinutes > 0
            ? Math.Min(100, (totalMinutesSpent / (double)totalEstimatedMinutes) * 100)
            : 0;

        // Get streak info
        var streak = await GetStreakInfoAsync(ct);

        var reconstructedPlan = new TodaysPlan(
            GeneratedForDate: date,
            Items: planItems,
            EstimatedTotalMinutes: totalEstimatedMinutes,
            CompletedCount: planItems.Count(i => i.IsCompleted),
            TotalCount: planItems.Count,
            CompletionPercentage: completionPercentage,
            Streak: streak,
            ResourceTitles: null, // Will be enriched later if needed
            SkillTitle: null,
            Rationale: rationale,
            Narrative: narrative,
            FocusVocabularyIds: planItems
                .SelectMany(i => i.FocusVocabularyIds ?? Array.Empty<string>())
                .Distinct(StringComparer.Ordinal)
                .ToList(),
            FocusChosenByLearner: PlanFactsSerializer.IsCoachFocus(planFocusVocabularyFacts)
        );

        _logger.LogDebug("Reconstructed plan: {Percentage:F0}% complete ({Spent}/{Estimated} min)", completionPercentage, totalMinutesSpent, totalEstimatedMinutes);
        return reconstructedPlan;
    }

    public async Task<List<ActivityLogWeek>> GetActivityLogAsync(DateTime fromUtc, DateTime toUtc, ActivityCategory? filter = null, CancellationToken ct = default)
    {
        _logger.LogDebug("GetActivityLogAsync - from={From:yyyy-MM-dd}, to={To:yyyy-MM-dd}, filter={Filter}", fromUtc, toUtc, filter);

        // Get user profile
        var userProfile = await _userProfileRepo.GetAsync();
        if (userProfile == null)
        {
            _logger.LogWarning("No user profile found - cannot get activity log");
            return new List<ActivityLogWeek>();
        }

        // Activity history includes both active and archived completions.
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var completions = await db.DailyPlanCompletions
            .Where(c => c.UserProfileId == userProfile.Id && c.Date >= fromUtc.Date && c.Date <= toUtc.Date)
            .OrderBy(c => c.Date)
            .ThenBy(c => c.CreatedAt)
            .ToListAsync(ct);

        if (!completions.Any())
        {
            _logger.LogDebug("ℹNo completions found in date range");
            return new List<ActivityLogWeek>();
        }

        // Lookup resource and skill titles for enrichment (handle duplicates gracefully)
        var resources = await _resourceRepo.GetAllResourcesLightweightAsync();
        var resourceLookup = resources
            .GroupBy(r => r.Id)
            .ToDictionary(g => g.Key, g => g.First().Title ?? string.Empty);

        var skills = await _skillRepo.ListAsync();
        var skillLookup = skills
            .GroupBy(s => s.Id)
            .ToDictionary(g => g.Key, g => g.First().Title ?? string.Empty);

        // Group by date
        var dayGroups = completions
            .GroupBy(c => c.Date.Date)
            .OrderBy(g => g.Key)
            .ToList();

        var activityLogDays = new List<ActivityLogDay>();

        foreach (var dayGroup in dayGroups)
        {
            var date = dayGroup.Key;
            var dayCompletions = dayGroup.OrderBy(c => c.CreatedAt).ToList();

            // Sub-group by plan generation (cluster items within 60 seconds)
            var plans = new List<ActivityLogPlan>();
            if (dayCompletions.Any())
            {
                var currentPlan = new List<DailyPlanCompletion> { dayCompletions[0] };

                for (int i = 1; i < dayCompletions.Count; i++)
                {
                    if ((dayCompletions[i].CreatedAt - dayCompletions[i - 1].CreatedAt).TotalSeconds <= 60)
                    {
                        currentPlan.Add(dayCompletions[i]);
                    }
                    else
                    {
                        plans.Add(BuildActivityLogPlan(currentPlan, resourceLookup, skillLookup, filter));
                        currentPlan = new List<DailyPlanCompletion> { dayCompletions[i] };
                    }
                }
                plans.Add(BuildActivityLogPlan(currentPlan, resourceLookup, skillLookup, filter));
            }

            // Remove plans with no entries (all filtered out)
            plans = plans.Where(p => p.Items.Any()).ToList();

            if (!plans.Any())
                continue; // Skip days with no matching activities after filtering

            var totalMinutes = plans.Sum(p => p.TotalMinutesSpent);
            var hasInput = plans.Any(p => p.Items.Any(i => i.Category == ActivityCategory.Input));
            var hasOutput = plans.Any(p => p.Items.Any(i => i.Category == ActivityCategory.Output));
            var allPlansCompleted = plans.All(p => p.IsFullyCompleted);

            activityLogDays.Add(new ActivityLogDay(
                Date: date,
                Plans: plans,
                TotalMinutes: totalMinutes,
                HasInput: hasInput,
                HasOutput: hasOutput,
                AllPlansCompleted: allPlansCompleted
            ));
        }

        // Build weeks (Monday-anchored)
        var weeks = BuildWeeks(fromUtc.Date, toUtc.Date, activityLogDays);

        _logger.LogDebug("Built {WeekCount} weeks with {DayCount} active days", weeks.Count, activityLogDays.Count);

        return weeks;
    }

    private ActivityLogPlan BuildActivityLogPlan(
        List<DailyPlanCompletion> completions,
        Dictionary<string, string> resourceLookup,
        Dictionary<string, string> skillLookup,
        ActivityCategory? filter)
    {
        var entries = new List<ActivityLogEntry>();

        foreach (var completion in completions)
        {
            // Parse ActivityType
            if (!Enum.TryParse<PlanActivityType>(completion.ActivityType, out var actType))
            {
                _logger.LogWarning("Failed to parse ActivityType '{ActivityType}' for completion {Id}", completion.ActivityType, completion.Id);
                continue;
            }

            var category = ActivityCategoryMapper.Categorize(actType);

            // Apply filter
            if (filter.HasValue && category != filter.Value)
                continue;

            var resourceTitle = !string.IsNullOrEmpty(completion.ResourceId) && resourceLookup.TryGetValue(completion.ResourceId, out var title)
                ? title
                : null;

            var skillName = !string.IsNullOrEmpty(completion.SkillId) && skillLookup.TryGetValue(completion.SkillId, out var skill)
                ? skill
                : null;

            entries.Add(new ActivityLogEntry(
                PlanItemId: completion.PlanItemId,
                ActivityType: actType,
                Category: category,
                MinutesSpent: completion.MinutesSpent,
                EstimatedMinutes: completion.EstimatedMinutes,
                IsCompleted: completion.IsCompleted,
                CompletedAt: completion.CompletedAt,
                ResourceTitle: resourceTitle,
                SkillName: skillName,
                TitleKey: completion.TitleKey,
                DescriptionKey: completion.DescriptionKey
            ));
        }

        var generatedAt = completions.FirstOrDefault()?.CreatedAt ?? DateTime.UtcNow;
        var rationale = completions.FirstOrDefault()?.Rationale;
        var narrativeJson = completions.FirstOrDefault()?.NarrativeJson;

        return new ActivityLogPlan(
            GeneratedAt: generatedAt,
            Items: entries,
            CompletedCount: entries.Count(e => e.IsCompleted),
            TotalCount: entries.Count,
            IsFullyCompleted: entries.Any() && entries.All(e => e.IsCompleted),
            TotalMinutesSpent: entries.Sum(e => e.MinutesSpent),
            TotalEstimatedMinutes: entries.Sum(e => e.EstimatedMinutes),
            Rationale: rationale,
            NarrativeJson: narrativeJson
        );
    }

    private List<ActivityLogWeek> BuildWeeks(DateTime fromDate, DateTime toDate, List<ActivityLogDay> activityLogDays)
    {
        // Create a dictionary for fast lookup
        var dayLookup = activityLogDays.ToDictionary(d => d.Date.Date, d => d);

        // Find Monday-anchored weeks
        var weeks = new List<ActivityLogWeek>();
        var current = fromDate.Date;

        // Align to Monday
        while (current.DayOfWeek != DayOfWeek.Monday && current <= toDate)
            current = current.AddDays(-1);

        while (current <= toDate)
        {
            var weekStart = current;
            var weekEnd = weekStart.AddDays(6);

            var days = new ActivityLogDay[7];
            for (int i = 0; i < 7; i++)
            {
                var date = weekStart.AddDays(i);
                if (dayLookup.TryGetValue(date, out var day))
                {
                    days[i] = day;
                }
                else
                {
                    // Empty day
                    days[i] = new ActivityLogDay(
                        Date: date,
                        Plans: new List<ActivityLogPlan>(),
                        TotalMinutes: 0,
                        HasInput: false,
                        HasOutput: false,
                        AllPlansCompleted: false
                    );
                }
            }

            var totalMinutes = days.Sum(d => d.TotalMinutes);
            var inputMinutes = days.Sum(d => d.Plans.Sum(p => p.Items.Where(i => i.Category == ActivityCategory.Input).Sum(i => i.MinutesSpent)));
            var outputMinutes = days.Sum(d => d.Plans.Sum(p => p.Items.Where(i => i.Category == ActivityCategory.Output).Sum(i => i.MinutesSpent)));
            var activityCount = days.Sum(d => d.Plans.Sum(p => p.Items.Count));
            var plansCompleted = days.Sum(d => d.Plans.Count(p => p.IsFullyCompleted));
            var plansTotal = days.Sum(d => d.Plans.Count);

            weeks.Add(new ActivityLogWeek(
                WeekStart: weekStart,
                WeekEnd: weekEnd,
                Days: days,
                TotalMinutes: totalMinutes,
                InputMinutes: inputMinutes,
                OutputMinutes: outputMinutes,
                ActivityCount: activityCount,
                PlansCompleted: plansCompleted,
                PlansTotal: plansTotal
            ));

            current = weekEnd.AddDays(1);
        }

        // Return most recent week first
        weeks.Reverse();

        return weeks;
    }
}
