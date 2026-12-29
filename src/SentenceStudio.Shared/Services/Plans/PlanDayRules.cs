using Microsoft.Extensions.Logging;
using SentenceStudio.Contracts.Plans;
using SentenceStudio.Services.PlanGeneration;
using SentenceStudio.Services.Progress;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Services.Plans;

/// <summary>
/// The rules of today's plan that do not depend on where its rows are stored: how a generated
/// plan becomes item rows, how it merges with the rows the day already has, how progress moves,
/// the streak, and the DTO the clients read. <see cref="PlanService"/> (EF) and the native device
/// build's plan service both run these on the rows they load, so the rules are written once.
/// </summary>
public static class PlanDayRules
{
    /// <summary>Hard cap for <see cref="DailyPlanCompletion.MinutesSpent"/> (see <see cref="PlanService.MaxMinutesSpent"/>).</summary>
    public const int MaxMinutesSpent = 240;

    /// <summary>How far back the streak looks; caps the work for a long practice history.</summary>
    public const int StreakLookbackDays = 365;

    /// <summary>
    /// Canonical date key: user-local midnight expressed as a UTC instant.
    /// Matches the existing on-disk format used by both DailyPlan.Date and
    /// DailyPlanCompletion.Date so synced rows collide on the same value.
    /// </summary>
    public static DateTime ToDateKey(DateOnly localDate) =>
        localDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);

    public static string ResolveStrategy(string? requested)
    {
        if (string.IsNullOrWhiteSpace(requested))
        {
            return "deterministic";
        }
        return requested.Trim().ToLowerInvariant() switch
        {
            "llm" => "llm",
            "deterministic" => "deterministic",
            _ => "deterministic", // "auto" + anything else collapses to deterministic for v1
        };
    }

    /// <summary>
    /// Ad-hoc ("Choose My Own") sessions share the completion table but are not plan items: they
    /// are never cards, never in plan totals, never archived by a regeneration.
    /// </summary>
    public const string AdHocPlanItemPrefix = "adhoc-";

    /// <summary>
    /// Maps a skeleton's activities onto stable plan item ids, skipping activity
    /// types the enum doesn't recognize and ids already taken.
    /// </summary>
    public static List<ProjectedPlanItem> ProjectSkeleton(
        PlanSkeleton skeleton, DateTime dateForIds, string? language, int priorityOffset, ILogger logger)
    {
        var items = new List<ProjectedPlanItem>(skeleton.Activities.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var activity in skeleton.Activities)
        {
            if (!PlanStepTypes.TryRead(activity.ActivityType, out var activityType))
            {
                logger.LogWarning(
                    "Skipping unknown activity type '{ActivityType}' returned by generator.",
                    activity.ActivityType);
                continue;
            }

            var planItemId = PlanConverter.GeneratePlanItemId(
                dateForIds, activityType, activity.ResourceId, activity.SkillId, language);

            if (!seen.Add(planItemId))
            {
                // The stable id scheme can collide when a generator emits the
                // same activity/resource/skill twice; the unique index would
                // reject the second row, so drop it here instead.
                continue;
            }

            items.Add(new ProjectedPlanItem(
                planItemId,
                activity.ActivityType,
                activity.ResourceId,
                activity.SkillId,
                activity.EstimatedMinutes,
                PlanStepTypes.Behind(priorityOffset, activity.Priority)));
        }

        return items;
    }

    /// <summary>
    /// The resource today's plan is built on, for making the plan again without changing its content:
    /// a step's ID names its resource, so another one would drop the steps already done. Null for a
    /// plan with none.
    /// </summary>
    public static string? KeptResource(IEnumerable<DailyPlanCompletion> today) =>
        today.Where(row => !row.IsArchived && !string.IsNullOrWhiteSpace(row.ResourceId)
                && !row.PlanItemId.StartsWith(AdHocPlanItemPrefix, StringComparison.Ordinal))
            .OrderBy(row => row.Priority).Select(row => row.ResourceId).FirstOrDefault();

    public static DailyPlanCompletion NewCompletionRow(
        ProjectedPlanItem item, string userId, DateTime dateKey, string? language, DateTime nowUtc) => new()
    {
        Id = Guid.NewGuid().ToString("N"),
        UserProfileId = userId,
        Language = language,
        Date = dateKey,
        PlanItemId = item.PlanItemId,
        ActivityType = item.ActivityType,
        ResourceId = item.ResourceId,
        SkillId = item.SkillId,
        IsCompleted = false,
        CompletedAt = null,
        MinutesSpent = 0,
        EstimatedMinutes = item.EstimatedMinutes,
        Priority = item.Priority,
        TitleKey = string.Empty,
        DescriptionKey = string.Empty,
#pragma warning disable CS0618 // legacy obsolete columns retained until drop-legacy migration
        Rationale = string.Empty,
        NarrativeJson = null,
#pragma warning restore CS0618
        CreatedAt = nowUtc,
        UpdatedAt = nowUtc,
    };

    /// <summary>
    /// Merges a newly generated plan into the day's rows: the plan row is made or refreshed,
    /// active items the new plan no longer has are archived (never deleted), matching items keep
    /// their row and all logged progress, and new items start at zero. Changes the given rows in
    /// place; the caller stores <see cref="GeneratedPlanMerge.Plan"/> (new when
    /// <see cref="GeneratedPlanMerge.PlanIsNew"/>), every row of <paramref name="existing"/> and
    /// the <see cref="GeneratedPlanMerge.Added"/> rows.
    /// </summary>
    public static GeneratedPlanMerge MergeGenerated(
        DailyPlan? planRow,
        IReadOnlyList<DailyPlanCompletion> existing,
        IReadOnlyList<ProjectedPlanItem> projected,
        PlanSkeleton skeleton,
        string strategy,
        string userId,
        DateTime todayKey,
        string? language,
        DateTime nowUtc)
    {
        var existingByItemId = existing.ToDictionary(c => c.PlanItemId, StringComparer.Ordinal);
        var (rationaleFactsJson, narrativeFactsJson, focusVocabularyFactsJson) = SerializeFacts(skeleton);

        var planIsNew = planRow is null;
        if (planRow is null)
        {
            planRow = new DailyPlan
            {
                Id = Guid.NewGuid().ToString("N"),
                UserProfileId = userId,
                Language = language,
                Date = todayKey,
                GeneratedAtUtc = nowUtc,
                Strategy = strategy,
                RationaleFacts = rationaleFactsJson,
                NarrativeFacts = narrativeFactsJson,
                FocusVocabularyFacts = focusVocabularyFactsJson,
                CreatedAt = nowUtc,
                UpdatedAt = nowUtc,
            };
        }
        else
        {
            planRow.GeneratedAtUtc = nowUtc;
            planRow.Strategy = strategy;
            planRow.RationaleFacts = rationaleFactsJson;
            planRow.NarrativeFacts = narrativeFactsJson;
            planRow.FocusVocabularyFacts = focusVocabularyFactsJson;
            planRow.UpdatedAt = nowUtc;
        }

        var newIdSet = new HashSet<string>(projected.Select(item => item.PlanItemId), StringComparer.Ordinal);
        foreach (var stale in existing.Where(row =>
            !newIdSet.Contains(row.PlanItemId) && PlanStepTypes.IsKnown(row.ActivityType)))
        {
            stale.IsArchived = true;
            stale.UpdatedAt = nowUtc;
        }
        var added = new List<DailyPlanCompletion>();
        foreach (var item in projected)
        {
            if (existingByItemId.TryGetValue(item.PlanItemId, out var prior))
            {
                // Matching active items keep their row identity and all
                // previously logged progress.
                prior.ActivityType = item.ActivityType;
                prior.ResourceId = item.ResourceId;
                prior.SkillId = item.SkillId;
                prior.EstimatedMinutes = item.EstimatedMinutes;
                prior.Priority = item.Priority;
                prior.UpdatedAt = nowUtc;
            }
            else
            {
                added.Add(NewCompletionRow(item, userId, todayKey, language, nowUtc));
            }
        }

        return new GeneratedPlanMerge(planRow, planIsNew, added);
    }

    /// <summary>
    /// Set-style minutes with a floor of max(existing, incoming), so two clients never roll the
    /// value backwards.
    /// </summary>
    public static void ApplyProgress(DailyPlanCompletion row, int minutesSpent, DateTime nowUtc)
    {
        var clamped = Math.Clamp(minutesSpent, 0, MaxMinutesSpent);
        if (clamped > row.MinutesSpent)
        {
            row.MinutesSpent = clamped;
        }
        row.UpdatedAt = nowUtc;
    }

    /// <summary>Completes an item once, keeping its earliest completion time; minutes as <see cref="ApplyProgress"/>.</summary>
    public static void ApplyCompletion(DailyPlanCompletion row, int minutesSpent, DateTime nowUtc)
    {
        var clamped = Math.Clamp(minutesSpent, 0, MaxMinutesSpent);
        if (clamped > row.MinutesSpent)
        {
            row.MinutesSpent = clamped;
        }
        if (!row.IsCompleted)
        {
            row.IsCompleted = true;
            row.CompletedAt ??= nowUtc;
        }
        row.UpdatedAt = nowUtc;
    }

    /// <summary>
    /// The streak from the distinct date keys that have a completed row since
    /// <see cref="StreakLookbackDays"/>, archived rows included (they are practice history). A
    /// live streak includes today or yesterday.
    /// </summary>
    public static StreakDto ComputeStreak(IEnumerable<DateTime> completedDays, DateOnly todayLocal)
    {
        var localDays = completedDays
            .Select(d => DateOnly.FromDateTime(d))
            .OrderByDescending(d => d)
            .ToList();

        if (localDays.Count == 0)
        {
            return new StreakDto { CurrentStreak = 0, LongestStreak = 0, LastPracticeDate = null };
        }

        var lastPractice = localDays[0];

        // Current streak: must include today OR yesterday (grace day) to be
        // "live". If the most recent completed day is older than yesterday
        // then current = 0.
        int currentStreak = 0;
        var expected = todayLocal;
        foreach (var day in localDays)
        {
            if (day == expected)
            {
                currentStreak++;
                expected = expected.AddDays(-1);
            }
            else if (day == expected.AddDays(1) && currentStreak == 0 && day == todayLocal.AddDays(-1))
            {
                // Grace: first observed day is yesterday, treat as live streak start.
                currentStreak = 1;
                expected = day.AddDays(-1);
            }
            else
            {
                break;
            }
        }

        // Longest streak: linear scan over sorted ascending days.
        int longest = 0;
        int run = 0;
        DateOnly? prev = null;
        foreach (var day in localDays.OrderBy(d => d))
        {
            if (prev is null || day == prev.Value.AddDays(1))
            {
                run++;
            }
            else
            {
                run = 1;
            }
            if (run > longest)
            {
                longest = run;
            }
            prev = day;
        }
        if (currentStreak > longest)
        {
            longest = currentStreak;
        }

        return new StreakDto
        {
            CurrentStreak = currentStreak,
            LongestStreak = longest,
            LastPracticeDate = lastPractice,
        };
    }

    /// <summary>True when the plan's focus words were chosen through Sam (<see cref="PlanFactsSerializer.IsCoachFocus"/>).</summary>
    public static bool IsCoachFocus(string? focusVocabularyFacts) => PlanFactsSerializer.IsCoachFocus(focusVocabularyFacts);

    public static TodaysPlanDto BuildDto(
        DailyPlan plan, IEnumerable<DailyPlanCompletion> completions, StreakDto streak, IPlanCopyProvider copy)
    {
        var narrative = TryDeserializeNarrative(plan.NarrativeFacts, copy);
        var rationale = TryDeserializeRationale(plan.RationaleFacts, copy);
        var focusVocabularyIds = PlanFocusVocabularyIds(plan.FocusVocabularyFacts, narrative);

        // A step this build does not know stays out of the items and out of every total.
        var items = completions
            .Where(c => PlanStepTypes.IsKnown(c.ActivityType))
            .OrderBy(c => c.Priority)
            .ThenBy(c => c.PlanItemId, StringComparer.Ordinal)
            .Select(c => MapItem(c, focusVocabularyIds, copy))
            .ToList();

        var planned = items.Where(i => !PlanStepTypes.IsExtra(i.Priority)).ToList();
        var estimatedTotal = planned.Sum(i => i.EstimatedMinutes);
        var completedCount = planned.Count(i => i.IsCompleted);
        var totalCount = planned.Count;
        var percent = totalCount == 0 ? 0d : (completedCount * 100d) / totalCount;

        return new TodaysPlanDto
        {
            GeneratedForDate = DateOnly.FromDateTime(plan.Date),
            GeneratedAtUtc = DateTime.SpecifyKind(plan.GeneratedAtUtc, DateTimeKind.Utc),
            Strategy = string.IsNullOrWhiteSpace(plan.Strategy) ? "deterministic" : plan.Strategy,
            Items = items,
            FocusVocabularyIds = focusVocabularyIds,
            EstimatedTotalMinutes = estimatedTotal,
            CompletedCount = completedCount,
            TotalCount = totalCount,
            CompletionPercentage = percent,
            Streak = streak,
            Narrative = narrative,
            Rationale = rationale,
        };
    }

    /// <summary>
    /// A plan's focus words. Legacy rows (written before FocusVocabularyFacts, or by generators
    /// that did not fill it) fall back to the narrative's preview words, which the dashboard
    /// insight and the preview flashcards show, so activities stay aligned with them.
    /// </summary>
    public static List<string> PlanFocusVocabularyIds(string? focusVocabularyFacts, PlanNarrativeDto? narrative)
    {
        var focusVocabularyIds = PlanFactsSerializer.DeserializeFocusVocabularyFacts(focusVocabularyFacts);
        if (focusVocabularyIds.Count == 0 && narrative?.VocabInsight?.PreviewWords is { Count: > 0 } previewWords)
        {
            focusVocabularyIds = PlanFactsSerializer.NormalizeFocusVocabularyIds(previewWords.Select(w => w.WordId));
        }
        return focusVocabularyIds;
    }

    /// <summary><see cref="PlanFocusVocabularyIds(string?, PlanNarrativeDto?)"/> from the stored facts.</summary>
    public static List<string> PlanFocusVocabularyIds(
        string? focusVocabularyFacts, string? narrativeFacts, IPlanCopyProvider copy)
    {
        var focus = PlanFactsSerializer.DeserializeFocusVocabularyFacts(focusVocabularyFacts);
        return focus.Count > 0
            ? focus
            : PlanFocusVocabularyIds(focusVocabularyFacts, TryDeserializeNarrative(narrativeFacts, copy));
    }

    public static PlanItemDto MapItem(
        DailyPlanCompletion row, IReadOnlyList<string> planFocusVocabularyIds, IPlanCopyProvider copy)
    {
        var known = PlanStepTypes.TryRead(row.ActivityType, out var activityType);
        var itemFocusVocabularyIds = known && ShouldUsePlanFocusVocabularyIds(activityType)
            ? planFocusVocabularyIds.ToList()
            : new List<string>();

        // v1: copy provider runs without resource/skill metadata cached on
        // the row; richer titles land with the resx lane.
        var (title, description) = known
            ? copy.GetItemCopy(activityType, vocabDueCount: null, resourceTitle: null, skillName: null)
            : (row.ActivityType, string.Empty);

        return new PlanItemDto
        {
            Id = row.PlanItemId,
            ActivityType = row.ActivityType,
            Title = title,
            Description = description,
            Priority = row.Priority,
            EstimatedMinutes = row.EstimatedMinutes,
            MinutesSpent = Math.Clamp(row.MinutesSpent, 0, MaxMinutesSpent),
            IsCompleted = row.IsCompleted,
            CompletedAtUtc = row.CompletedAt is null ? null : DateTime.SpecifyKind(row.CompletedAt.Value, DateTimeKind.Utc),
            ResourceId = row.ResourceId,
            ResourceTitle = null,
            SkillId = row.SkillId,
            SkillName = null,
            FocusVocabularyIds = itemFocusVocabularyIds,
            VocabDueCount = null,
            DifficultyLevel = null,
        };
    }

    /// <summary>
    /// Persist a minimal language-neutral facts JSON. v1 stores resource +
    /// vocab summary fields from the generator; richer facts (struggling
    /// tags, sample words, etc.) land with the narrative-localization-resx
    /// lane.
    /// </summary>
    public static (string? Rationale, string? Narrative, string? FocusVocabulary) SerializeFacts(
        PlanSkeleton skeleton, string? focusSource = null)
    {
        var rationaleJson = PlanFactsSerializer.SerializeRationaleFacts(skeleton.ResourceSelectionReason);

        NarrativeFactsDto? narrativeDto = null;
        if (skeleton.Narrative is not null
            || skeleton.PrimaryResource is not null
            || skeleton.VocabularyReview is not null)
        {
            narrativeDto = new NarrativeFactsDto
            {
                Story = skeleton.Narrative?.Story,
                FocusAreas = skeleton.Narrative?.FocusAreas ?? new List<string>(),
                Resources = skeleton.Narrative?.Resources?.Select(r => new NarrativeResourceFactsDto
                {
                    Id = r.Id,
                    Title = r.Title,
                    MediaType = r.MediaType,
                    SelectionReason = r.SelectionReason,
                }).ToList() ?? new List<NarrativeResourceFactsDto>(),
                VocabInsight = skeleton.Narrative?.VocabInsight is { } vi
                    ? new NarrativeVocabInsightFactsDto
                    {
                        TotalDue = vi.TotalDue,
                        ReviewCount = vi.ReviewCount,
                        NewCount = vi.NewCount,
                        AverageMastery = vi.AverageMastery,
                        SampleStrugglingWords = vi.SampleStrugglingWords ?? new List<string>(),
                        PreviewWords = vi.PreviewWords?.Select(w => new NarrativePreviewWordFactsDto
                        {
                            WordId = w.WordId,
                            TargetTerm = w.TargetTerm,
                            NativeTerm = w.NativeTerm,
                        }).ToList() ?? new List<NarrativePreviewWordFactsDto>(),
                        StrugglingCategories = vi.StrugglingCategories?.Select(t => new NarrativeTagInsightFactsDto
                        {
                            Tag = t.Tag,
                            WordCount = t.WordCount,
                            AverageAccuracy = t.AverageAccuracy,
                            TotalAttempts = t.TotalAttempts,
                        }).ToList() ?? new List<NarrativeTagInsightFactsDto>(),
                        PatternInsight = vi.PatternInsight,
                    }
                    : null,
            };
        }
        var narrativeJson = PlanFactsSerializer.SerializeNarrativeFacts(narrativeDto);

        var focusVocabularyJson = PlanFactsSerializer.SerializeFocusVocabularyFacts(
            skeleton.FocusVocabularyIds, focusSource ?? PlanFactsSerializer.PlannerFocusSource);

        return (rationaleJson, narrativeJson, focusVocabularyJson);
    }

    private static bool ShouldUsePlanFocusVocabularyIds(PlanActivityType activityType)
    {
        return activityType is PlanActivityType.VocabularyReview
            or PlanActivityType.VocabularyGame
            or PlanActivityType.Cloze
            or PlanActivityType.Writing
            or PlanActivityType.Translation
            or PlanActivityType.Reading;
    }

    public static string? TryDeserializeRationale(string? json, IPlanCopyProvider copy)
    {
        var facts = PlanFactsSerializer.DeserializeRationaleFacts(json);
        if (facts is null || string.IsNullOrWhiteSpace(facts.ResourceSelectionReason))
        {
            return null;
        }
        return copy.GetRationale(facts.ResourceSelectionReason!);
    }

    public static PlanNarrativeDto? TryDeserializeNarrative(string? json, IPlanCopyProvider copy)
    {
        var facts = PlanFactsSerializer.DeserializeNarrativeFacts(json);
        if (facts is null)
        {
            return null;
        }
        return new PlanNarrativeDto
        {
            Story = string.IsNullOrWhiteSpace(facts.Story) ? string.Empty : facts.Story!,
            FocusAreas = facts.FocusAreas?.Select(copy.GetFocusArea).ToList() ?? new List<string>(),
            Resources = facts.Resources?.Select(r => new PlanResourceSummaryDto
            {
                Id = r.Id ?? string.Empty,
                Title = r.Title ?? string.Empty,
                MediaType = r.MediaType ?? string.Empty,
                SelectionReason = copy.GetSelectionReason(r.SelectionReason ?? string.Empty),
            }).ToList() ?? new List<PlanResourceSummaryDto>(),
            VocabInsight = facts.VocabInsight is null ? null : new VocabInsightDto
            {
                TotalDue = facts.VocabInsight.TotalDue,
                ReviewCount = facts.VocabInsight.ReviewCount,
                NewCount = facts.VocabInsight.NewCount,
                AverageMastery = facts.VocabInsight.AverageMastery,
                SampleStrugglingWords = facts.VocabInsight.SampleStrugglingWords ?? new List<string>(),
                PreviewWords = facts.VocabInsight.PreviewWords?
                    .Where(w => !string.IsNullOrWhiteSpace(w.TargetTerm) && !string.IsNullOrWhiteSpace(w.NativeTerm))
                    .Select(w => new PlanPreviewWordDto
                    {
                        WordId = w.WordId ?? string.Empty,
                        TargetTerm = w.TargetTerm ?? string.Empty,
                        NativeTerm = w.NativeTerm ?? string.Empty,
                    }).ToList() ?? new List<PlanPreviewWordDto>(),
                StrugglingCategories = facts.VocabInsight.StrugglingCategories?
                    .Select(t => new TagInsightDto
                    {
                        Tag = t.Tag ?? string.Empty,
                        WordCount = t.WordCount,
                        AverageAccuracy = t.AverageAccuracy,
                        TotalAttempts = t.TotalAttempts,
                    }).ToList() ?? new List<TagInsightDto>(),
                PatternInsight = facts.VocabInsight.PatternInsight,
            },
        };
    }
}

/// <summary>A plan item as a generated plan names it, before it is a row.</summary>
public readonly record struct ProjectedPlanItem(
    string PlanItemId,
    string ActivityType,
    string? ResourceId,
    string? SkillId,
    int EstimatedMinutes,
    int Priority);

/// <summary>What <see cref="PlanDayRules.MergeGenerated"/> made: the plan row and the new item rows.</summary>
public sealed record GeneratedPlanMerge(DailyPlan Plan, bool PlanIsNew, IReadOnlyList<DailyPlanCompletion> Added);
