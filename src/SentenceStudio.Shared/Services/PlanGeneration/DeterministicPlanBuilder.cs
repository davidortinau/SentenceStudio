using SentenceStudio.Services.DailyReview;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Data;
using SentenceStudio.Data.Stores;
using SentenceStudio.Services.Plans;
using SentenceStudio.Shared.Models.DailyPlanGeneration;
using SentenceStudio.Services.Progress;

namespace SentenceStudio.Services.PlanGeneration;

/// <summary>
/// Builds daily study plans using deterministic algorithms and pedagogical rules.
/// Handles resource selection, vocabulary review decisions, and activity sequencing
/// without LLM assistance for speed, reliability, and pedagogical soundness.
/// </summary>
public class DeterministicPlanBuilder
{
    private const int MinimumDueVocabularyWords = 5;
    private const int MaxDueVocabularyWords = 20;
    private const int BootstrapVocabularyTarget = 15;
    private const int ResourceFreshnessLookbackDays = 30;

    // Per-block minute caps. Low energy shortens the block; it never swaps in
    // an easier activity, so the deterministic difficulty floor is unchanged.
    private const int StandardBlockMinutes = 10;
    private const int LowEnergyBlockMinutes = 8;

    private readonly IUserProfileStore _userProfileRepo;
    private readonly ILearningResourceStore _resourceRepo;
    private readonly ISkillProfileStore _skillRepo;
    private readonly IVocabularyProgressStore _vocabProgressRepo;
    private readonly IPlanBuildQueries _queries;
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<DeterministicPlanBuilder> _logger;

    /// <summary>
    /// The stores come through the constructor so scope validation sees their lifetimes (a
    /// singleton builder over a scoped store fails at build). <see cref="IPlanBuildQueries"/> comes
    /// from the host: the device stores on a client, the EF queries on the server.
    /// </summary>
    public DeterministicPlanBuilder(
        IUserProfileStore userProfileRepo,
        ILearningResourceStore resourceRepo,
        ISkillProfileStore skillRepo,
        IVocabularyProgressStore vocabProgressRepo,
        IServiceProvider serviceProvider,
        ILogger<DeterministicPlanBuilder> logger)
        : this(userProfileRepo, resourceRepo, skillRepo, vocabProgressRepo,
            serviceProvider.GetRequiredService<IPlanBuildQueries>(),
            serviceProvider, logger)
    {
    }

    /// <summary>
    /// With the queries given, as the native heads construct it.
    /// </summary>
    public DeterministicPlanBuilder(
        IUserProfileStore userProfileRepo,
        ILearningResourceStore resourceRepo,
        ISkillProfileStore skillRepo,
        IVocabularyProgressStore vocabProgressRepo,
        IPlanBuildQueries queries,
        IServiceProvider serviceProvider,
        ILogger<DeterministicPlanBuilder> logger)
    {
        _userProfileRepo = userProfileRepo;
        _resourceRepo = resourceRepo;
        _skillRepo = skillRepo;
        _vocabProgressRepo = vocabProgressRepo;
        _queries = queries;
        _serviceProvider = serviceProvider;
        _logger = logger;
    }

    /// <summary>
    /// Builds a complete study plan deterministically using pedagogical rules.
    /// </summary>
    /// <param name="userProfileId">
    /// Explicit user scope. When supplied (always on the multi-user HTTP API),
    /// the builder resolves <see cref="UserProfile"/> by id and threads the
    /// scope through every downstream query so users never see each other's
    /// resources, skills, vocab progress, or completion history. When
    /// <c>null</c>/empty (single-user MAUI mobile) the builder falls back to
    /// the legacy <c>UserProfileRepository.GetAsync()</c> path that reads
    /// the active profile id from <c>IPreferencesService</c>.
    /// </param>
    public async Task<PlanSkeleton?> BuildPlanAsync(string? userProfileId = null, CancellationToken ct = default)
        => await BuildPlanAsync(new PlanBuildRequest { UserProfileId = userProfileId }, ct).ConfigureAwait(false);

    /// <summary>
    /// Builds a study plan for a typed <see cref="PlanBuildRequest"/>, honoring
    /// optional <see cref="PlanConstraints"/> and the request's write policy.
    /// </summary>
    /// <remarks>
    /// Returns <c>null</c> for "no feasible plan" — the same signal the legacy
    /// overload already uses for "no resources / no profile". The builder never
    /// returns a partially-built or constraint-violating skeleton.
    /// </remarks>
    public async Task<PlanSkeleton?> BuildPlanAsync(PlanBuildRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var userProfileId = request.UserProfileId;
        var constraints = request.Constraints;

        if (constraints is not null && !constraints.TryValidate(out var constraintErrors))
        {
            _logger.LogWarning(
                "Plan constraints rejected: {ConstraintErrors}",
                string.Join(" ", constraintErrors));
            return null;
        }

        // Deliberately identifier-free: the Learning Coach drives this path and
        // coach telemetry must never emit a user or profile id. Keep the
        // non-sensitive shape fields that make the log useful.
        _logger.LogInformation(
            "Starting deterministic plan generation (scoped={Scoped}, constrained={Constrained}, allowWrites={AllowWrites})",
            !string.IsNullOrEmpty(userProfileId),
            constraints is not null,
            request.AllowWrites);

        // The unscoped form reads the active profile from preferences, which only the EF
        // repository does (single-user MAUI); scoped callers never reach it.
        UserProfile? userProfile = !string.IsNullOrEmpty(userProfileId)
            ? await _userProfileRepo.GetByIdAsync(userProfileId!, ct)
            : await _userProfileRepo.GetActiveProfileAsync(ct);
        if (userProfile == null)
        {
            _logger.LogWarning("No user profile found for the requested scope.");
            return null;
        }

        // GetByIdAsync skips the side effects that GetAsync() runs on the
        // legacy path (smart-resource seeding). Mirror that here so the
        // API-host plan generation has the same Daily Review / New Words /
        // Phrases smart resources available as a freshly-onboarded mobile
        // user. EnsureSmartResourcesAsync is per-profile idempotent and
        // already swallows failures with a warning.
        //
        // This is the ONLY database write on the generation path, so a
        // pure-preview request (AllowWrites=false) skips it and the whole
        // build becomes read-only.
        if (!string.IsNullOrEmpty(userProfileId) && request.AllowWrites)
        {
            // EF seeds them here; on the device data layer the server owns smart resources.
            await _userProfileRepo.EnsureSmartResourcesAsync(userProfile, ct);
        }

        // Use the resolved profile id as the SOLE authority for user scoping
        // downstream. This keeps both code paths (explicit userProfileId on
        // the API, IPreferences fallback on mobile) on the same internal
        // contract: every db/repo call below is filtered to this user.
        var scopedUserId = userProfile.Id;
        // The learner studies their target language only: every resource, word, skill and closer
        // below is in it (TargetLanguageScope). The due and unseen queues read it themselves.
        var language = TargetLanguageScope.Normalize(userProfile.TargetLanguage);

        // AvailableMinutes clamps the planner budget. When absent, the session length is the
        // studied language's own, or the profile's for all languages
        // (docs/settings-by-language.md).
        var sessionMinutes = constraints?.AvailableMinutes
            ?? (await _userProfileRepo.GetLanguageSettingsAsync(scopedUserId, ct))?.Studied?.SessionMinutes
            ?? userProfile.PreferredSessionMinutes;
        // Resolve the per-request/per-call IPlanDateContext through the service
        // provider so this Singleton builder doesn't capture a stale date
        // context across DST shifts or device-local timezone changes. The user
        // local date is the SOLE authority for "today" — see
        // PlanDateContextBannedSymbolsTests for the build-time guard.
        //
        // Kind=Utc preserves the prior behavior of the legacy code path that
        // used the system clock's UTC date directly. The tiebreaker hash
        // (today.GetHashCode) and the EF SQLite TEXT storage format stay
        // byte-identical to what's already on disk. Don't switch to
        // Unspecified without a data + tiebreaker audit.
        var dateContext = _serviceProvider.GetRequiredService<IPlanDateContext>();
        var userLocalDate = dateContext.UserLocalDate;
        var today = userLocalDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);

        // Step 1: Determine vocabulary review needs (SRS algorithm)
        // Words still in Daily Review, and today's pick, are worked on there and not in the quiz.
        var dailyReview = await DetermineDailyReviewAsync(scopedUserId, language, today, dateContext, constraints, ct);
        var vocabReview = await DetermineVocabularyReviewAsync(dateContext.DueCutoffUtc(), scopedUserId,
            dailyReview?.NotForTheQuiz ?? new HashSet<string>(), ct);

        // Step 1b: A trusted, pre-resolved vocabulary focus replaces the focus
        // set the SRS pass derived, so every vocabulary-driven activity carries
        // exactly the words the learner asked for. The review block itself is
        // untouched — its size and existence stay governed by the due-review
        // minimums, so focusing never removes required review work.
        if (request.FocusVocabularyWordIds is { Count: > 0 } focusIds && vocabReview is not null)
        {
            // Only the learner's own, existing words: kept words from earlier today can have been
            // deleted or moved since.
            var selected = await OwnedWordIdsAsync(focusIds, scopedUserId, language, ct, limit: int.MaxValue);
            _logger.LogInformation(
                "Applying trusted vocabulary focus: {SelectedCount} word(s) replace the derived focus set of {DerivedCount}.",
                selected.Count, vocabReview.FocusVocabularyIds.Count);
            // None left: the derived set stands rather than an empty focus.
            if (selected.Count > 0)
                vocabReview.FocusVocabularyIds = selected;
        }
        else if (request.FocusVocabularyWordIds is { Count: > 0 } focusOnly && vocabReview is null
            && await OwnedWordIdsAsync(focusOnly, scopedUserId, language, ct) is { Count: > 0 } selected)
        {
            // Nothing is due, but the learner chose these words (or today's plan already had
            // them): review them rather than dropping the focus silently. Only the learner's own
            // words: a focus set never invents vocabulary work.
            vocabReview = new VocabularyReviewBlock
            {
                WordCount = selected.Count,
                TotalDue = 0,
                EstimatedMinutes = Math.Max(1, (int)Math.Ceiling(selected.Count / 3.5)),
                FocusVocabularyIds = selected
            };
            _logger.LogInformation(
                "Vocabulary focus supplied with nothing due: a review block of {SelectedCount} focus word(s) was built.",
                selected.Count);
        }

        if (vocabReview != null)
        {
            _logger.LogInformation(
                "Vocab review needed: {WordCount} words, contextual={IsContextual} (~{Minutes}min)",
                vocabReview.WordCount, vocabReview.IsContextual, vocabReview.EstimatedMinutes);
        }

        // Step 2: Select primary resource (avoid recent, prefer vocab-rich)
        var primaryResource = await SelectPrimaryResourceAsync(
            today, vocabReview?.ResourceId, scopedUserId, language, ct, request.PinnedResourceId);

        if (primaryResource == null)
        {
            _logger.LogWarning("No suitable resource found");
            // Fallback: vocab review only if available
            if (vocabReview == null && dailyReview is not null)
                return DailyReviewAlone(dailyReview);
            if (vocabReview != null)
            {
                var fallbackActivities = new List<PlannedActivity>
                {
                    new PlannedActivity
                    {
                        ActivityType = "VocabularyReview",
                        ResourceId = null,  // VocabularyReview is vocabulary-driven, NOT resource-scoped
                        SkillId = null,     // and carries no skill, as in the full plan below
                        EstimatedMinutes = Math.Min(vocabReview.EstimatedMinutes, sessionMinutes),
                        Priority = 1,
                        Rationale = GetVocabularyReviewRationale(vocabReview),
                        FocusVocabularyIds = vocabReview.FocusVocabularyIds
                    }
                };
                if (dailyReview is not null)
                {
                    fallbackActivities[0].Priority = 2;
                    fallbackActivities.Insert(0, dailyReview.Step(priority: 1));
                }

                // Build narrative for vocab-only plan
                var fallbackNarrative = BuildNarrative(null, vocabReview, fallbackActivities);

                return new PlanSkeleton
                {
                    Activities = fallbackActivities,
                    PrimaryResource = null,
                    VocabularyReview = vocabReview,
                    TotalMinutes = fallbackActivities.Sum(a => a.EstimatedMinutes),
                    Narrative = fallbackNarrative,
                    FocusVocabularyIds = vocabReview.FocusVocabularyIds
                };
            }
            return null;
        }

        // Shape and status only. The title and id are learner-owned content and
        // the Learning Coach drives this path, so neither may reach telemetry.
        // DaysSinceLastUse is derived from timestamps, not from learner text, so
        // it stays as a bounded numeric field (null = never used).
        _logger.LogInformation(
            "Selected primary resource (selected={ResourceSelected}, daysSinceLastUse={DaysSinceLastUse}, hasAudio={HasAudio}, hasTranscript={HasTranscript})",
            true,
            primaryResource.DaysSinceLastUse,
            primaryResource.HasAudio,
            primaryResource.HasTranscript);

        // Step 3: Determine skill level (use primary skill or default)
        var skill = await DetermineSkillAsync(primaryResource, scopedUserId, language, ct);

        // Step 4: Build activity sequence (cognitive load progression)
        var activities = await BuildActivitySequenceAsync(
            primaryResource,
            skill,
            vocabReview,
            sessionMinutes,
            today,
            scopedUserId,
            language,
            constraints,
            dailyReview,
            ct);

        var totalMinutes = activities.Where(a => !PlanStepTypes.IsExtra(a.Priority)).Sum(a => a.EstimatedMinutes);

        if (activities.Count == 0 && constraints is not null)
        {
            // Constrained builds get an explicit no-feasible-plan signal (null,
            // the existing "no plan" return) instead of an empty skeleton.
            // Unconstrained builds keep today's behavior exactly.
            _logger.LogWarning(
                "No feasible plan: every candidate activity was excluded by the supplied constraints or budget.");
            return null;
        }

        _logger.LogInformation("Generated plan: {ActivityCount} activities, {TotalMinutes}min total",
            activities.Count, totalMinutes);

        // Build narrative for the plan
        var narrative = BuildNarrative(primaryResource, vocabReview,
            activities.Where(a => !PlanStepTypes.IsExtra(a.Priority)).ToList());

        return new PlanSkeleton
        {
            Activities = activities,
            PrimaryResource = primaryResource,
            PrimarySkill = skill,
            VocabularyReview = vocabReview,
            TotalMinutes = totalMinutes,
            ResourceSelectionReason = primaryResource.SelectionReason,
            Narrative = narrative,
            FocusVocabularyIds = vocabReview?.FocusVocabularyIds ?? new List<string>()
        };
    }

    /// <summary>
    /// Determines if vocabulary review is needed and calculates scope.
    /// Uses SRS algorithm - purely deterministic.
    /// </summary>
    private async Task<VocabularyReviewBlock?> DetermineVocabularyReviewAsync(
        DateTime dueCutoffUtc,
        string userProfileId,
        IReadOnlySet<string> excludedWordIds,
        CancellationToken ct)
    {
        var dueWords = await _vocabProgressRepo.GetDueVocabularyAsync(dueCutoffUtc, userProfileId);
        if (excludedWordIds.Count > 0)
            dueWords = dueWords.Where(word => !excludedWordIds.Contains(word.VocabularyWordId)).ToList();
        var useBootstrap = false;
        var unseenWords = new List<VocabularyProgress>();

        if (dueWords.Count < MinimumDueVocabularyWords)
        {
            var unseenLimit = Math.Max(0, BootstrapVocabularyTarget - dueWords.Count);
            unseenWords = await _vocabProgressRepo.GetUnseenMappedVocabularyAsync(userProfileId, unseenLimit, ct);
            if (excludedWordIds.Count > 0)
                unseenWords = unseenWords.Where(word => !excludedWordIds.Contains(word.VocabularyWordId)).ToList();

            if (unseenWords.Count == 0)
            {
                _logger.LogDebug("Skipping vocab review - only {Count} words due (need {Minimum}+), and no unseen mapped words available",
                    dueWords.Count, MinimumDueVocabularyWords);
                return null;
            }

            useBootstrap = true;
            _logger.LogInformation("Bootstrapping vocab review: {DueCount} due + {UnseenCount} unseen mapped words",
                dueWords.Count, unseenWords.Count);
        }

        // Cap at manageable amount (research shows 15-20 words optimal per session).
        // Bootstrap sessions are capped lower so first-time learners see enough
        // vocabulary to start learning without being overwhelmed.
        var reviewCount = useBootstrap
            ? Math.Min(BootstrapVocabularyTarget, dueWords.Count + unseenWords.Count)
            : Math.Min(MaxDueVocabularyWords, dueWords.Count);

        var selectedDueWords = dueWords
            .OrderBy(w => w.NextReviewDate)
            .ThenBy(w => w.VocabularyWordId, StringComparer.Ordinal)
            .Take(Math.Min(dueWords.Count, reviewCount))
            .ToList();

        var remainingBootstrapSlots = Math.Max(0, reviewCount - selectedDueWords.Count);
        var selectedUnseenWords = unseenWords
            .OrderBy(w => w.VocabularyWordId, StringComparer.Ordinal)
            .Take(remainingBootstrapSlots)
            .ToList();

        var selectedWords = selectedDueWords
            .Concat(selectedUnseenWords)
            .ToList();

        // Group by resource to find best vocabulary-resource match
        var wordsByResource = selectedWords
            .SelectMany(w => w.LearningContexts
                .Where(lc => !string.IsNullOrEmpty(lc.LearningResourceId))
                .Select(lc => new { Word = w, ResourceId = lc.LearningResourceId! }))
            .GroupBy(x => x.ResourceId)
            .OrderByDescending(g => g.Count())
            .FirstOrDefault();

        string? resourceId = null;

        if (wordsByResource != null && wordsByResource.Count() >= MinimumDueVocabularyWords)
        {
            // Found a resource with significant vocab due - use it for contextual learning!
            resourceId = wordsByResource.Key;

            _logger.LogInformation("Contextual vocab review: {Count}/{Total} words from one resource",
                wordsByResource.Count(), selectedWords.Count);
        }
        else
        {
            // No strong resource match - review from general pool
            _logger.LogInformation("General vocab review: {ReviewCount}/{Total} words",
                reviewCount, selectedWords.Count);
        }

        // Estimate time: ~3-4 words per minute with MC→text entry progression.
        // Bootstrap plans must reserve a meaningful activity slot even for a tiny first batch.
        var estimatedMinutes = (int)Math.Ceiling(reviewCount / 3.5);
        if (useBootstrap)
            estimatedMinutes = Math.Max(5, estimatedMinutes);

        var focusVocabularyIds = selectedWords
            .Select(w => w.VocabularyWordId)
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        return new VocabularyReviewBlock
        {
            WordCount = selectedWords.Count,
            TotalDue = useBootstrap ? selectedWords.Count : dueWords.Count,
            ResourceId = resourceId,
            EstimatedMinutes = estimatedMinutes,
            IsContextual = !string.IsNullOrEmpty(resourceId),
            DueWords = selectedWords,
            FocusVocabularyIds = focusVocabularyIds,
            UnseenWordCount = selectedUnseenWords.Count,
            IsBootstrap = useBootstrap
        };
    }

    /// <summary>
    /// Selects primary resource using pedagogical rules:
    /// 1. NEVER use resource from yesterday
    /// 2. Strong preference for resources not used in 5 days
    /// 3. Prefer resources with vocabulary due (contextual learning)
    /// 4. Round-robin through all resources before repeating
    /// </summary>
    private async Task<SelectedResource?> SelectPrimaryResourceAsync(
        DateTime today,
        string? vocabResourceId,
        string userProfileId,
        string? language,
        CancellationToken ct,
        string? pinnedResourceId = null)
    {
        // Get all activity for accurate last-used display, then keep the
        // 30-day window only for freshness/rotation scoring.
        var resourceActivity = await _queries.GetResourceUsesAsync(userProfileId, ct);
        var recentActivity = resourceActivity
            .Where(c => c.Date >= today.AddDays(-ResourceFreshnessLookbackDays))
            .ToList();

        var yesterday = today.AddDays(-1);

        // Build resource usage map
        var resourceLastUsed = resourceActivity
            .GroupBy(a => a.ResourceId)
            .ToDictionary(
                g => g.Key,
                g => g.Max(a => a.Date.Date)
            );
        var resourceRecentUsageDays = recentActivity
            .Where(a => a.Date >= today.AddDays(-7))
            .GroupBy(a => a.ResourceId)
            .ToDictionary(
                g => g.Key,
                g => g.Select(a => a.Date.Date).Distinct().Count());

        // Get the available resources in the target language with vocabulary counts (user-scoped)
        var resources = await _resourceRepo.GetResourcesInTargetLanguageAsync(userProfileId, cancellationToken: ct);

        // Only the learner's own words in the target language count (the one ownership rule).
        var vocabularyCounts = await _queries.GetResourceVocabularyCountsAsync(userProfileId, language, ct);

        // Filter and score resources
        var candidates = resources
            .Where(r => !string.IsNullOrEmpty(r.Id) && !string.IsNullOrEmpty(r.Title))
            .Where(r => r.MediaType != "Other") // Skip test/invalid resources
            .Where(r => !r.IsSmartResource) // Exclude smart resources (intent-driven, not auto-selected)
            .Select(r =>
            {
                var lastUsed = resourceLastUsed.TryGetValue(r.Id, out var date) ? date : (DateTime?)null;
                return new ResourceCandidate
                {
                    Resource = r,
                    LastUsed = lastUsed,
                    DaysSinceLastUse = lastUsed.HasValue ? Math.Max(0, (today - lastUsed.Value.Date).Days) : null,
                    VocabCount = vocabularyCounts.TryGetValue(r.Id, out var count) ? count : 0,
                    IsVocabResource = r.Id == vocabResourceId,
                    Score = 0.0
                };
            })
            .ToList();

        if (!candidates.Any())
        {
            _logger.LogWarning("No valid resources available");
            return null;
        }

        // Apply scoring rules (pedagogically sound)
        foreach (var candidate in candidates)
        {
            double score = 0;

            // RULE 1: NEVER use yesterday's resource (hard constraint). The score must be stored:
            // a bare continue left it at zero, so yesterday's resource could still win.
            if (candidate.LastUsed == yesterday)
            {
                candidate.Score = -1000;
                continue;
            }

            // RULE 2: Strong bonus for resources not used in 5+ days.
            // Truly never-used resources get the same freshness bonus without
            // pretending they were used 999 days ago.
            if (!candidate.DaysSinceLastUse.HasValue)
                score += 100;
            else if (candidate.DaysSinceLastUse.Value >= 5)
                score += 100;
            else if (candidate.DaysSinceLastUse.Value >= 2)
                score += 50;
            else
                score += candidate.DaysSinceLastUse.Value * 10; // Linear scale for 0-1 days

            // RULE 3: Bonus for contextual learning (matches vocab due)
            if (candidate.IsVocabResource)
                score += 75;

            // RULE 4: Prefer resources with more vocabulary
            score += Math.Log(candidate.VocabCount + 1) * 5;

            // RULE 5: Prefer resources with audio (enables more activity types)
            if (candidate.Resource.MediaType == "Video" || candidate.Resource.MediaType == "Podcast")
                score += 20;

            // RULE 6: Penalize frequent reuse across the last week so we rotate
            // through resources more aggressively (even when several are eligible).
            var recentUsageDays = resourceRecentUsageDays.TryGetValue(candidate.Resource.Id, out var usageDays)
                ? usageDays
                : 0;
            score -= recentUsageDays * 18;
            if (recentUsageDays >= 3)
                score -= 25;

            candidate.Score = score;
        }

        // A pinned resource is today's own (the plan being changed already uses it), so it stays,
        // whatever the rotation rules would pick for a fresh plan.
        var pinned = pinnedResourceId is null ? null
            : candidates.FirstOrDefault(c => string.Equals(c.Resource.Id, pinnedResourceId, StringComparison.Ordinal));

        // Select best candidate. Yesterday's resource is passed over while another exists; a learner
        // with nothing else still gets it rather than no resource at all.
        var ranked = candidates
            .OrderByDescending(c => c.Score)
            .ThenBy(c => DeterministicHash.Combine(c.Resource.Id, today)) // Deterministic tiebreaker (process-stable)
            .ToList();
        var selected = pinned
            ?? ranked.FirstOrDefault(c => c.Score > -500)
            ?? ranked.FirstOrDefault();

        if (selected == null)
        {
            _logger.LogWarning("All resources disqualified (likely used yesterday)");
            return null;
        }

        var reason = pinned is not null ? "Kept from today's plan"
            : !selected.DaysSinceLastUse.HasValue
            ? "New resource for today's plan"
            : selected.DaysSinceLastUse.Value > ResourceFreshnessLookbackDays
                ? "Resource not used recently"
                : selected.DaysSinceLastUse.Value >= 1
                    ? $"Last used {selected.DaysSinceLastUse.Value} days ago"
                    : selected.IsVocabResource
                        ? $"Matches vocabulary due for review ({selected.VocabCount} words)"
                        : "Best available option";

        return new SelectedResource
        {
            Id = selected.Resource.Id,
            Title = selected.Resource.Title,
            MediaType = selected.Resource.MediaType,
            Language = selected.Resource.Language,
            VocabularyCount = selected.VocabCount,
            DaysSinceLastUse = selected.DaysSinceLastUse,
            SelectionReason = reason,
            HasAudio = selected.Resource.MediaType == "Video" || selected.Resource.MediaType == "Podcast",
            HasTranscript = !string.IsNullOrWhiteSpace(selected.Resource.Transcript),
            YouTubeUrl = selected.Resource.MediaType == "Video" && !string.IsNullOrEmpty(selected.Resource.MediaUrl)
                ? selected.Resource.MediaUrl
                : null
        };
    }

    /// <summary>
    /// Determines appropriate skill level for the session.
    /// Uses recent activity patterns or resource metadata.
    /// </summary>
    private async Task<SkillInfo?> DetermineSkillAsync(
        SelectedResource resource,
        string userProfileId,
        string? language,
        CancellationToken ct)
    {
        // Try to find skill from recent activity with this resource
        var recentSkill = await _queries.GetLatestSkillIdAsync(userProfileId, resource.Id, ct);

        if (!string.IsNullOrEmpty(recentSkill))
        {
            var skill = await _skillRepo.GetAsync(recentSkill, userProfileId);
            if (skill != null && TargetLanguageScope.IsSkillIn(skill, language))
            {
                return new SkillInfo
                {
                    Id = skill.Id,
                    Title = skill.Title,
                    Description = skill.Description
                };
            }
        }

        // Fallback: Use most recently practiced skill overall (still user-scoped)
        var fallbackSkill = await _queries.GetLatestSkillIdAsync(userProfileId, resourceId: null, ct);

        if (!string.IsNullOrEmpty(fallbackSkill))
        {
            var skill = await _skillRepo.GetAsync(fallbackSkill, userProfileId);
            if (skill != null && TargetLanguageScope.IsSkillIn(skill, language))
            {
                return new SkillInfo
                {
                    Id = skill.Id,
                    Title = skill.Title,
                    Description = skill.Description
                };
            }
        }

        // Last resort: Get any available skill in the target language (user-scoped)
        var skills = await _skillRepo.ListInTargetLanguageAsync(userProfileId, ct);
        var anySkill = skills.FirstOrDefault();

        if (anySkill != null)
        {
            return new SkillInfo
            {
                Id = anySkill.Id,
                Title = anySkill.Title,
                Description = anySkill.Description
            };
        }

        _logger.LogWarning("No skills available");
        return null;
    }

    /// <summary>
    /// Builds activity sequence using cognitive load theory and SLA principles:
    /// 1. Vocab review first (consolidation)
    /// 2. Input before output (Krashen's Input Hypothesis)
    /// 3. Progressive cognitive load (easy → hard)
    /// 4. Variety in activity types
    /// </summary>
    private async Task<List<PlannedActivity>> BuildActivitySequenceAsync(
        SelectedResource resource,
        SkillInfo skill,
        VocabularyReviewBlock? vocabReview,
        int sessionMinutes,
        DateTime today,
        string userProfileId,
        string? language,
        PlanConstraints? constraints,
        DailyReviewBlock? dailyReview,
        CancellationToken ct)
    {
        var activities = new List<PlannedActivity>();
        var remainingMinutes = sessionMinutes;
        var priority = 1;
        var focusVocabularyIds = vocabReview?.FocusVocabularyIds ?? new List<string>();

        // Low energy shortens each block. It does NOT substitute an easier
        // activity, drop the production block, or relax the due-review
        // minimum — the deterministic difficulty floor is untouched.
        var lowEnergy = constraints?.EnergyLevel == PlanEnergyLevel.Low;
        var blockMinutes = lowEnergy ? LowEnergyBlockMinutes : StandardBlockMinutes;

        // Get recent activity types to ensure variety.
        // Exclude today's completions so that completing an activity doesn't change what gets selected on regeneration
        var recentActivityTypes = await _queries.GetActivityTypesAsync(
            userProfileId, today.AddDays(-3), today, ct);

        var yesterdayActivityList = await _queries.GetActivityTypesOnAsync(userProfileId, today.AddDays(-1), ct);
        var yesterdayActivities = yesterdayActivityList.ToHashSet();

        // With Daily Review the input step keeps its minutes even past the session length, and is
        // chosen first so the quiz is given what is left.
        var plannedInput = dailyReview is null ? null
            : SelectInputActivity(resource, yesterdayActivities, recentActivityTypes, today, constraints);
        var extraPriority = PlanStepTypes.FirstExtraPriority;
        PlannedActivity? extraQuiz = null;

        // STEP 0: Daily Review: the words missed in the last plan, before anything else.
        if (dailyReview is not null)
        {
            activities.Add(dailyReview.Step(priority++));
            remainingMinutes -= dailyReview.Minutes;
        }

        // STEP 1: Vocab review (if needed)
        var quizMinutes = vocabReview is null ? 0 : dailyReview is null
            ? Math.Min(vocabReview.EstimatedMinutes, remainingMinutes)
            : QuizMinutesBesideDailyReview(vocabReview.EstimatedMinutes,
                remainingMinutes - (string.IsNullOrEmpty(plannedInput) ? 0 : LeastInputMinutes), dailyReview.QuizWasLeftOut);
        if (vocabReview is not null && dailyReview is not null && quizMinutes == 0)
            extraQuiz = new PlannedActivity
            {
                ActivityType = "VocabularyReview", EstimatedMinutes = vocabReview.EstimatedMinutes,
                Rationale = GetVocabularyReviewRationale(vocabReview), FocusVocabularyIds = focusVocabularyIds,
            };
        if (vocabReview != null && quizMinutes > 0)
        {
            var vocabMinutes = quizMinutes;
            activities.Add(new PlannedActivity
            {
                ActivityType = "VocabularyReview",
                ResourceId = null,  // VocabularyReview is vocabulary-driven, NOT resource-scoped
                // No skill either. The quiz never reads a skill; it only checks that the card's
                // skill still exists and is the learner's, and refuses the card when it is not.
                // The skill used to be copied from the practice history of the review's resource
                // without that check, so a skill archived or deleted since came back on every
                // day's card, the quiz refused it every day, and regenerating returned the same
                // card (issue 529; the refusal was read from the phone's log).
                SkillId = null,
                EstimatedMinutes = vocabMinutes,
                Priority = priority++,
                Rationale = GetVocabularyReviewRationale(vocabReview),
                FocusVocabularyIds = focusVocabularyIds
            });
            remainingMinutes -= vocabMinutes;
        }

        // STEP 2: Input activity (lower cognitive load, comprehensible input)
        if (remainingMinutes >= LeastInputMinutes || dailyReview is not null)
        {
            var inputActivity = dailyReview is not null ? plannedInput
                : SelectInputActivity(resource, yesterdayActivities, recentActivityTypes, today, constraints);

            // Only add input activity if resource supports at least one (has transcript, audio, or video)
            // that also survives the learner's modality constraints.
            if (!string.IsNullOrEmpty(inputActivity))
            {
                var inputMinutes = Math.Max(Math.Min(blockMinutes, remainingMinutes), dailyReview is null ? 0 : LeastInputMinutes);

                activities.Add(new PlannedActivity
                {
                    ActivityType = inputActivity,
                    ResourceId = resource.Id,
                    SkillId = skill?.Id,
                    EstimatedMinutes = inputMinutes,
                    Priority = priority++,
                    Rationale = GetActivityRationale(inputActivity, "input"),
                    FocusVocabularyIds = GetFocusVocabularyIdsForActivity(inputActivity, focusVocabularyIds)
                });
                remainingMinutes -= inputMinutes;
            }
            else
            {
                _logger.LogWarning("Primary resource has no compatible input activities (no transcript/audio/video, or all excluded by constraints).");
            }
        }

        // STEP 3: Output activity (higher cognitive load, production practice)
        if (remainingMinutes >= 8)
        {
            var outputActivity = SelectOutputActivity(resource, yesterdayActivities, recentActivityTypes, today, constraints,
                besides: dailyReview is null ? null : plannedInput);

            if (!string.IsNullOrEmpty(outputActivity))
            {
                var outputMinutes = Math.Min(blockMinutes, remainingMinutes);

                activities.Add(new PlannedActivity
                {
                    ActivityType = outputActivity,
                    ResourceId = outputActivity == "Cloze" ? null : resource.Id,  // Cloze is vocabulary-driven when from plan
                    SkillId = skill?.Id,
                    EstimatedMinutes = outputMinutes,
                    Priority = priority++,
                    Rationale = GetActivityRationale(outputActivity, "output"),
                    FocusVocabularyIds = GetFocusVocabularyIdsForActivity(outputActivity, focusVocabularyIds)
                });
                remainingMinutes -= outputMinutes;
            }
            else
            {
                _logger.LogWarning("No compatible output activities remain for the primary resource under the supplied constraints.");
            }
        }

        else if (dailyReview is not null
            && SelectOutputActivity(resource, yesterdayActivities, recentActivityTypes, today, constraints,
                besides: dailyReview is null ? null : plannedInput) is { Length: > 0 } missedOutput)
        {
            // What a longer study time would add stays in the plan, past its length, so the
            // learner sees what they are missing and can still do it.
            activities.Add(new PlannedActivity
            {
                ActivityType = missedOutput,
                ResourceId = missedOutput == "Cloze" ? null : resource.Id,
                SkillId = skill?.Id,
                EstimatedMinutes = blockMinutes,
                Priority = extraPriority++,
                Rationale = GetActivityRationale(missedOutput, "output"),
                FocusVocabularyIds = GetFocusVocabularyIdsForActivity(missedOutput, focusVocabularyIds)
            });
        }
        if (extraQuiz is not null)
        {
            extraQuiz.Priority = extraPriority++;
            activities.Add(extraQuiz);
        }

        // STEP 4: Light closer (if time remains). Skipped entirely on low
        // energy — shortening the session by dropping the optional light
        // activity, never by softening the graded work above.
        if (remainingMinutes >= 5 && !lowEnergy)
        {
            var closerActivity = await SelectCloserActivityAsync(skill, userProfileId, language, today, ct);

            if (closerActivity != null && PlanActivityModality.IsAllowed(closerActivity, constraints))
            {
                activities.Add(new PlannedActivity
                {
                    ActivityType = closerActivity,
                    ResourceId = null,  // Layer 1: Both NumberDrill and VocabularyGame are vocabulary-driven
                    SkillId = closerActivity == "VocabularyGame" ? skill?.Id : null,
                    EstimatedMinutes = Math.Min(8, remainingMinutes),
                    Priority = priority++,
                    Rationale = closerActivity == "NumberDrill"
                        ? "Number drill to build automaticity with Korean number systems"
                        : "Light game activity to reinforce vocabulary in a low-pressure way",
                    FocusVocabularyIds = GetFocusVocabularyIdsForActivity(closerActivity, focusVocabularyIds)
                });
            }
        }

        // STEP 5: A session longer than the four steps can fill ("I have 45
        // minutes today", and a 45-minute default). Sessions up to that length come out exactly as
        // before. Above it every block but the review grows to a longer block, then one more
        // production activity of a different kind joins (a second Writing would repeat the same
        // plan item).
        if (sessionMinutes > StandardSessionCeilingMinutes && activities.TrueForAll(a => !PlanStepTypes.IsExtra(a.Priority)))
            FillLongSession(activities, sessionMinutes, resource, skill, focusVocabularyIds,
                yesterdayActivities, recentActivityTypes, today, constraints, lowEnergy, ref priority);

        return activities;
    }

    /// <summary>The input step's floor beside Daily Review, and the least any graded block gets.</summary>
    private const int LeastInputMinutes = 8;

    /// <summary>
    /// The quiz gets what Daily Review and the input step leave. Under three minutes it is left out
    /// that day, but never on two plan days running: then it is planned and the plan runs over,
    /// or due words would never be scored.
    /// </summary>
    private static int QuizMinutesBesideDailyReview(int wanted, int left, bool quizWasLeftOut) =>
        left >= StudyBoardRules.LeastQuizMinutes ? Math.Min(wanted, left) : quizWasLeftOut ? wanted : 0;

    /// <summary>Today's Daily Review step: null with nothing coming back and nothing missed, or when typing is off.</summary>
    private async Task<DailyReviewBlock?> DetermineDailyReviewAsync(string userProfileId, string? language, DateTime today,
        IPlanDateContext dateContext, PlanConstraints? constraints, CancellationToken ct)
    {
        if (_serviceProvider.GetService<IDailyReviewStore>() is not { } store
            || !PlanActivityModality.IsAllowed("DailyReview", constraints)
            || await store.ReadDayAsync(userProfileId, dateContext, ct) is not { IsPlanned: true } day)
            return null;
        var lastPlan = await _queries.GetLastPlanActivityTypesAsync(userProfileId, PlanLanguageRules.Normalize(language), today, ct);
        return new DailyReviewBlock(day.PlannedMinutes, day.NotForTheQuiz,
            QuizWasLeftOut: lastPlan.Count > 0 && !lastPlan.Contains("VocabularyReview"));
    }

    private static PlanSkeleton DailyReviewAlone(DailyReviewBlock dailyReview) => new()
    {
        Activities = [dailyReview.Step(priority: 1)],
        TotalMinutes = dailyReview.Minutes,
    };

    private sealed record DailyReviewBlock(int Minutes, IReadOnlySet<string> NotForTheQuiz, bool QuizWasLeftOut)
    {
        public PlannedActivity Step(int priority) => new()
        {
            ActivityType = "DailyReview",
            EstimatedMinutes = Minutes,
            Priority = priority,
            Rationale = "Words missed in the last plan, worked on until they hold",
        };
    }

    /// <summary>The named words the learner owns in the target language, in the order given, at most a review's worth.</summary>
    private async Task<List<string>> OwnedWordIdsAsync(
        IReadOnlyList<string> wordIds, string userProfileId, string? language, CancellationToken ct,
        int limit = MaxDueVocabularyWords)
    {
        var ids = wordIds.Distinct(StringComparer.Ordinal).ToList();
        // A word kept from another language's plan is not studied in this one.
        var owned = await _queries.GetOwnedWordIdsAsync(userProfileId, language, ids, ct);
        var ownedSet = owned.ToHashSet(StringComparer.Ordinal);
        return ids.Where(ownedSet.Contains).Take(limit).ToList();
    }

    /// <summary>The most minutes the four standard steps can fill: review 6, input 10, output 10, closer 8.</summary>
    internal const int StandardSessionCeilingMinutes = 34;

    /// <summary>The longest one block grows to in a long session.</summary>
    private const int LongBlockMinutes = 15;
    private const int LowEnergyLongBlockMinutes = 12;

    private void FillLongSession(
        List<PlannedActivity> activities,
        int sessionMinutes,
        SelectedResource resource,
        SkillInfo skill,
        IReadOnlyList<string> focusVocabularyIds,
        HashSet<string> yesterdayActivities,
        List<string> recentActivityTypes,
        DateTime today,
        PlanConstraints? constraints,
        bool lowEnergy,
        ref int priority)
    {
        var cap = lowEnergy ? LowEnergyLongBlockMinutes : LongBlockMinutes;
        var remaining = sessionMinutes - activities.Sum(a => a.EstimatedMinutes);

        // Grow the blocks first: more time with the same material before adding more. The review
        // keeps its length, which is set by how many words are due.
        foreach (var block in activities.Where(a => a.ActivityType is not ("VocabularyReview" or "DailyReview")))
        {
            if (remaining <= 0)
                break;
            var grow = Math.Min(remaining, cap - block.EstimatedMinutes);
            if (grow <= 0)
                continue;
            block.EstimatedMinutes += grow;
            remaining -= grow;
        }

        // Then one more production activity of a kind the plan does not have yet.
        if (remaining >= 8)
        {
            var used = activities.Select(a => a.ActivityType).ToHashSet(StringComparer.Ordinal);
            var candidates = new List<string> { "Translation", "Cloze", "Writing" };
            if (resource.HasAudio)
                candidates.Add("Shadowing");
            candidates = ApplyModalityConstraints(candidates, constraints)
                .Where(a => !used.Contains(a))
                .ToList();
            var fresh = candidates.Where(a => !yesterdayActivities.Contains(a)).ToList();
            if (fresh.Count > 0)
                candidates = fresh;
            if (candidates.Count > 0)
            {
                var extra = SelectByPreference(candidates, recentActivityTypes, today, constraints);
                var minutes = Math.Min(cap, remaining);
                activities.Add(new PlannedActivity
                {
                    ActivityType = extra,
                    ResourceId = extra == "Cloze" ? null : resource.Id,
                    SkillId = skill?.Id,
                    EstimatedMinutes = minutes,
                    Priority = priority++,
                    Rationale = GetActivityRationale(extra, "output"),
                    FocusVocabularyIds = GetFocusVocabularyIdsForActivity(extra, focusVocabularyIds)
                });
                remaining -= minutes;
            }
        }

        if (remaining > 0)
            _logger.LogInformation(
                "Long session left {RemainingMinutes} minute(s) unplanned: no further activity fits the resource and constraints.",
                remaining);
    }

    private static string GetVocabularyReviewRationale(VocabularyReviewBlock vocabReview)
    {
        if (!vocabReview.IsBootstrap)
            return $"Review {vocabReview.WordCount} of {vocabReview.TotalDue} words due today";

        var dueCount = vocabReview.WordCount - vocabReview.UnseenWordCount;
        if (dueCount <= 0)
            return $"Learn {vocabReview.UnseenWordCount} new vocabulary words";

        return $"Review {dueCount} due words and learn {vocabReview.UnseenWordCount} new vocabulary words";
    }

    private static List<string> GetFocusVocabularyIdsForActivity(string activityType, IReadOnlyList<string> focusVocabularyIds)
    {
        return activityType is "VocabularyReview" or "VocabularyGame" or "Cloze" or "Writing" or "Translation" or "Reading"
            ? focusVocabularyIds.ToList()
            : new List<string>();
    }

    /// <summary>
    /// Selects the closer activity for STEP 4. Returns "NumberDrill" when numbers are due,
    /// "VocabularyGame" when a skill is available, or null if no closer is appropriate.
    /// </summary>
    private async Task<string?> SelectCloserActivityAsync(
        SkillInfo? skill,
        string userProfileId,
        string? language,
        DateTime today,
        CancellationToken ct)
    {
        // Check if NumberDrill is due (any NumberMasteryProgress row with DueDate <= tomorrow).
        // Number Drill drills Korean numbers, so only a Korean plan offers it.
        var tomorrow = today.AddDays(1);
        var numbersDue = TargetLanguageScope.Matches(language, "Korean")
            && await _queries.AnyNumbersDueAsync(userProfileId, tomorrow, ct);
        
        if (numbersDue)
        {
            _logger.LogInformation("Numbers are due — selecting NumberDrill for STEP 4 closer.");
            return "NumberDrill";
        }
        
        // Fallback: VocabularyGame if skill exists
        if (skill != null)
        {
            _logger.LogInformation("No numbers due — selecting VocabularyGame for STEP 4 closer.");
            return "VocabularyGame";
        }
        
        _logger.LogInformation("No skill and no numbers due — skipping STEP 4 closer.");
        return null;
    }

    private PlanNarrative BuildNarrative(
        SelectedResource? primaryResource,
        VocabularyReviewBlock? vocabReview,
        List<PlannedActivity> activities)
    {
        var resources = new List<PlanResourceSummary>();
        VocabInsight? vocabInsight = null;
        var focusAreas = new List<string>();
        var storyParts = new List<string>();
        var totalActivities = activities.Count;
        var totalMinutes = activities.Sum(a => a.EstimatedMinutes);
        var resourceLinkedActivities = activities.Where(a => !string.IsNullOrWhiteSpace(a.ResourceId)).ToList();
        var resourceLinkedCount = resourceLinkedActivities.Count;
        var resourceLinkedMinutes = resourceLinkedActivities.Sum(a => a.EstimatedMinutes);

        // 1. Resource summary
        if (primaryResource != null && resourceLinkedCount > 0)
        {
            var resourceCoverageReason = resourceLinkedCount == totalActivities
                ? $"{primaryResource.SelectionReason}. Used across the full plan."
                : $"{primaryResource.SelectionReason}. Used for {resourceLinkedCount} of {totalActivities} activities ({resourceLinkedMinutes} of {totalMinutes} minutes).";

            resources.Add(new PlanResourceSummary(
                primaryResource.Id,
                primaryResource.Title,
                primaryResource.MediaType,
                resourceCoverageReason));
        }

        if (primaryResource != null)
        {
            if (resourceLinkedCount == 0)
            {
                storyParts.Add("Today's plan is focused on vocabulary and skill drills; no specific learning resource is required");
            }
            else if (resourceLinkedCount == totalActivities)
            {
                storyParts.Add($"Today's plan is built around \"{primaryResource.Title}\" across all {totalActivities} activities");
            }
            else
            {
                storyParts.Add($"Today's plan mixes vocabulary-focused work with contextual practice from \"{primaryResource.Title}\" ({resourceLinkedCount} of {totalActivities} activities)");
            }
        }

        // 2. Vocab insight analysis
        if (vocabReview != null && vocabReview.DueWords.Any())
        {
            var dueWords = vocabReview.DueWords;
            var focusSet = dueWords;
            var newWords = focusSet.Where(w => w.TotalAttempts == 0).ToList();
            var reviewWords = focusSet.Where(w => w.TotalAttempts > 0).ToList();
            var avgMastery = reviewWords.Any() ? reviewWords.Average(w => w.MasteryScore) : 0f;

            // Analyze categories from Tags — separate untested from genuinely struggling
            var allTagInsights = dueWords
                .Where(w => w.VocabularyWord?.Tags != null)
                .SelectMany(w => w.VocabularyWord.Tags
                    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(tag => new { Tag = tag, Progress = w }))
                .GroupBy(x => x.Tag)
                .Where(g => g.Count() >= 2) // Only show categories with 2+ words
                .Select(g => new TagInsight(
                    g.Key,
                    g.Count(),
                    g.Average(x => x.Progress.Accuracy),
                    g.Sum(x => x.Progress.TotalAttempts)))
                .ToList();

            // Struggling = attempted but low accuracy; Untested = never attempted
            var strugglingTags = allTagInsights
                .Where(t => t.TotalAttempts > 0 && t.AverageAccuracy < 0.6f)
                .OrderBy(t => t.AverageAccuracy)
                .Take(3)
                .ToList();

            var untestedTags = allTagInsights
                .Where(t => t.TotalAttempts == 0)
                .OrderByDescending(t => t.WordCount)
                .Take(3)
                .ToList();

            // Combine for VocabInsight: struggling first, then untested
            var tagGroups = strugglingTags.Concat(untestedTags).Take(3).ToList();

            // Pick sample focus words FROM the highlighted categories, not globally
            var highlightedTagNames = new HashSet<string>(
                tagGroups.Select(t => t.Tag),
                StringComparer.OrdinalIgnoreCase);

            List<string> focusWords;
            if (strugglingTags.Any())
            {
                // Words from struggling categories that the user has actually attempted
                focusWords = dueWords
                    .Where(w => w.TotalAttempts > 0 && w.Accuracy < 0.6f
                        && w.VocabularyWord?.Tags != null
                        && w.VocabularyWord.Tags
                            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                            .Any(tag => highlightedTagNames.Contains(tag)))
                    .OrderBy(w => w.Accuracy)
                    .Take(5)
                    .Select(w => w.VocabularyWord?.TargetLanguageTerm ?? "?")
                    .ToList();
            }
            else if (untestedTags.Any())
            {
                // Words from the top untested category — they're new, not struggling
                var topUntestedTag = untestedTags.First().Tag;
                focusWords = dueWords
                    .Where(w => w.TotalAttempts == 0
                        && w.VocabularyWord?.Tags != null
                        && w.VocabularyWord.Tags
                            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                            .Any(tag => string.Equals(tag, topUntestedTag, StringComparison.OrdinalIgnoreCase)))
                    .Take(5)
                    .Select(w => w.VocabularyWord?.TargetLanguageTerm ?? "?")
                    .ToList();
            }
            else
            {
                focusWords = new List<string>();
            }

            var previewWords = focusSet
                .Where(w => w.VocabularyWord is not null
                    && !string.IsNullOrWhiteSpace(w.VocabularyWord.TargetLanguageTerm)
                    && !string.IsNullOrWhiteSpace(w.VocabularyWord.NativeLanguageTerm))
                .GroupBy(w => w.VocabularyWordId)
                .Select(g => g.First())
                .Select(w => new PlanPreviewWord(
                    w.VocabularyWordId,
                    w.VocabularyWord!.TargetLanguageTerm.Trim(),
                    w.VocabularyWord.NativeLanguageTerm!.Trim()))
                .ToList();

            // Build pattern insight with correct framing: untested vs struggling
            string? patternInsight = null;
            if (strugglingTags.Any())
            {
                var worstTag = strugglingTags.First();
                patternInsight = $"You're finding {worstTag.Tag.ToLower()} vocabulary challenging — {worstTag.WordCount} words need more practice (avg {worstTag.AverageAccuracy:P0} accuracy)";
            }
            else if (untestedTags.Any())
            {
                var topNewTag = untestedTags.First();
                patternInsight = $"Today's plan includes {topNewTag.Tag.ToLower()} vocabulary that's new to you — {topNewTag.WordCount} words you haven't practiced yet";
            }

            vocabInsight = new VocabInsight(
                vocabReview.TotalDue,
                reviewWords.Count,
                newWords.Count,
                avgMastery,
                tagGroups,
                focusWords,
                patternInsight,
                previewWords);

            // Build the story for vocab
            if (newWords.Count > 0 && reviewWords.Count > 0)
            {
                storyParts.Add($"Your vocabulary work today is a mix: {reviewWords.Count} words you've seen before and {newWords.Count} new ones");
                focusAreas.Add($"Review {reviewWords.Count} familiar words + learn {newWords.Count} new");
            }
            else if (newWords.Count > 0)
            {
                storyParts.Add($"All {newWords.Count} vocabulary words today are brand new — take your time with them");
                focusAreas.Add($"Learn {newWords.Count} new vocabulary words");
            }
            else
            {
                storyParts.Add($"You're reviewing {reviewWords.Count} words you've studied before");
                if (avgMastery < 0.5f)
                {
                    storyParts.Add("Many of these are still in early stages — focus on recognition first");
                    focusAreas.Add("Strengthen recognition of vocabulary still being learned");
                }
                else
                {
                    storyParts.Add("Most of these are coming along well — push for recall and production");
                    focusAreas.Add("Practice active recall and production of familiar words");
                }
            }

            if (patternInsight != null)
                focusAreas.Add(patternInsight);
        }

        // 3. Activity focus
        var inputActivities = activities.Where(a => a.ActivityType is "Reading" or "Listening" or "VideoWatching").ToList();
        var outputActivities = activities.Where(a => a.ActivityType is "Translation" or "Cloze" or "Writing" or "Shadowing").ToList();
        
        if (inputActivities.Any() && outputActivities.Any())
        {
            var inputLabel = inputActivities.First().ActivityType.ToLower();
            var outputLabel = outputActivities.First().ActivityType.ToLower();
            storyParts.Add($"You'll start with {inputLabel} for comprehension, then move to {outputLabel} to practice producing the language");
        }

        var story = string.Join(". ", storyParts) + ".";

        return new PlanNarrative(resources, vocabInsight, story, focusAreas);
    }

    private string? SelectInputActivity(
        SelectedResource resource,
        HashSet<string> yesterdayActivities,
        List<string> recentActivities,
        DateTime today,
        PlanConstraints? constraints = null)
    {
        var inputActivities = new List<string>();

        // Add appropriate input activities based on resource capabilities
        // VideoWatching REQUIRES a YouTube URL
        if (resource.HasAudio && !string.IsNullOrEmpty(resource.YouTubeUrl))
        {
            inputActivities.Add("VideoWatching");
        }
        
        // Listening requires audio (video or podcast)
        if (resource.HasAudio)
        {
            inputActivities.Add("Listening");
        }

        // Reading REQUIRES a transcript - do NOT add if resource has no transcript!
        if (resource.HasTranscript)
        {
            inputActivities.Add("Reading");
        }

        // Drop anything the learner's modality constraints exclude.
        inputActivities = ApplyModalityConstraints(inputActivities, constraints);

        // If no input activities are compatible with this resource, return null
        if (!inputActivities.Any())
        {
            return null;
        }

        // Filter out yesterday's activities
        var fresh = inputActivities.Where(a => !yesterdayActivities.Contains(a)).ToList();
        if (fresh.Any())
            inputActivities = fresh;

        return SelectByPreference(inputActivities, recentActivities, today, constraints);
    }

    private string? SelectOutputActivity(
        SelectedResource resource,
        HashSet<string> yesterdayActivities,
        List<string> recentActivities,
        DateTime today,
        PlanConstraints? constraints = null,
        string? besides = null)
    {
        var outputActivities = new List<string> { "Translation", "Cloze", "Writing" };

        // Add shadowing if resource has audio (highly effective for pronunciation)
        if (resource.HasAudio)
            outputActivities.Add("Shadowing");

        // Drop anything the learner's modality constraints exclude.
        outputActivities = ApplyModalityConstraints(outputActivities, constraints);

        // Listening and Shadowing open one tile, which shows one number: a second step there would
        // be missing from the page until the first is done.
        if (PlanStepTypes.TryRead(besides, out var shown) && StudyBoardRules.TileRoute(shown) is { } route)
            outputActivities.RemoveAll(a => PlanStepTypes.TryRead(a, out var type) && StudyBoardRules.TileRoute(type) == route);

        if (!outputActivities.Any())
        {
            return null;
        }

        // Filter out yesterday's activities
        var fresh = outputActivities.Where(a => !yesterdayActivities.Contains(a)).ToList();
        if (fresh.Any())
            outputActivities = fresh;

        return SelectByPreference(outputActivities, recentActivities, today, constraints);
    }

    private static List<string> ApplyModalityConstraints(List<string> candidates, PlanConstraints? constraints)
        => constraints is null
            ? candidates
            : candidates.Where(a => PlanActivityModality.IsAllowed(a, constraints)).ToList();

    /// <summary>
    /// Deterministic candidate ordering. Skill emphasis is applied as the
    /// primary sort key so it reweights the candidate set without ever
    /// removing a candidate; the existing least-recently-used ordering and the
    /// stable per-day hash tiebreaker are preserved beneath it, so an
    /// unconstrained call returns exactly what it returned before.
    /// </summary>
    private static string SelectByPreference(
        List<string> candidates,
        List<string> recentActivities,
        DateTime today,
        PlanConstraints? constraints)
    {
        var emphasis = constraints?.SkillEmphasis;

        return candidates
            .OrderBy(a => emphasis is { } e && PlanActivityModality.MatchesEmphasis(a, e) ? 0 : 1)
            .ThenBy(a => recentActivities.Count(r => r == a))
            .ThenBy(a => DeterministicHash.Combine(a, today))
            .First();
    }

    private string GetActivityRationale(string activityType, string category)
    {
        return activityType switch
        {
            "Reading" => "Build reading comprehension and vocabulary recognition",
            "Listening" => "Practice listening comprehension with transcript support",
            "VideoWatching" => "Authentic content with visual context for deeper understanding",
            "Shadowing" => "Highly effective for pronunciation and speaking fluency",
            "Translation" => "Deep comprehension practice with active recall",
            "Cloze" => "Grammar and vocabulary recall in context",
            "Writing" => "Creative sentence construction for active vocabulary use",
            _ => $"Practice {category} skills"
        };
    }
}

/// <summary>
/// Represents a vocabulary review block with SRS-scheduled words
/// </summary>
public class VocabularyReviewBlock
{
    public int WordCount { get; set; }
    public int TotalDue { get; set; }
    public string? ResourceId { get; set; }
    public int EstimatedMinutes { get; set; }
    public bool IsContextual { get; set; }
    public bool IsBootstrap { get; set; }
    public int UnseenWordCount { get; set; }
    public List<VocabularyProgress> DueWords { get; set; } = new(); // The actual selected words for analysis, including bootstrap words.
    public List<string> FocusVocabularyIds { get; set; } = new();
}

/// <summary>
/// Represents a selected primary resource with selection metadata
/// </summary>
public class SelectedResource
{
    public string Id { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string MediaType { get; set; } = string.Empty;
    public string Language { get; set; } = string.Empty;
    public int VocabularyCount { get; set; }
    public int? DaysSinceLastUse { get; set; }
    public string SelectionReason { get; set; } = string.Empty;
    public bool HasAudio { get; set; }
    public bool HasTranscript { get; set; }
    public string? YouTubeUrl { get; set; }
}

/// <summary>
/// Represents skill information for the session
/// </summary>
public class SkillInfo
{
    public string Id { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
}

/// <summary>
/// Represents the complete deterministic plan structure
/// </summary>
public class PlanSkeleton
{
    public List<PlannedActivity> Activities { get; set; } = new();
    public SelectedResource? PrimaryResource { get; set; }
    public SkillInfo? PrimarySkill { get; set; }
    public VocabularyReviewBlock? VocabularyReview { get; set; }
    public List<string> FocusVocabularyIds { get; set; } = new();
    public int TotalMinutes { get; set; }
    public string ResourceSelectionReason { get; set; } = string.Empty;
    public PlanNarrative? Narrative { get; set; }
}

/// <summary>
/// Represents a single planned activity with metadata
/// </summary>
public class PlannedActivity
{
    public string ActivityType { get; set; } = string.Empty;
    public string? ResourceId { get; set; }
    public string? SkillId { get; set; }
    public int EstimatedMinutes { get; set; }
    public int Priority { get; set; }
    public string Rationale { get; set; } = string.Empty;
    public List<string> FocusVocabularyIds { get; set; } = new();
}

/// <summary>
/// Internal class for resource candidate scoring
/// </summary>
internal class ResourceCandidate
{
    public required LearningResource Resource { get; init; }
    public DateTime? LastUsed { get; set; }
    public int? DaysSinceLastUse { get; set; }
    public int VocabCount { get; set; }
    public bool IsVocabResource { get; set; }
    public double Score { get; set; }
}
