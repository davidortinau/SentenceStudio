using SentenceStudio.Services.Plans;
using System;
using System.Collections.Generic;
using System.Linq;
using SentenceStudio.Services.Progress;
using SentenceStudio.Shared.Models.DailyPlanGeneration;

namespace SentenceStudio.Services.PlanGeneration;

public static class PlanConverter
{
    public static TodaysPlan ConvertToTodaysPlan(
        DailyPlanResponse llmResponse,
        DateTime date,
        Dictionary<string, string> resourceTitles,
        Dictionary<string, string> skillNames,
        int vocabDueCount,
        PlanNarrative? narrative = null,
        string? language = null)
    {
        var planItems = new List<DailyPlanItem>();

        foreach (var activity in llmResponse.Activities.OrderBy(a => a.Priority))
        {
            if (!TryParseActivityType(activity.ActivityType, out var activityType))
                continue;
            var route = GetRouteForActivity(activityType);
            var routeParams = BuildRouteParameters(activity, activityType);

            var resourceTitle = !string.IsNullOrEmpty(activity.ResourceId) && resourceTitles.ContainsKey(activity.ResourceId)
                ? resourceTitles[activity.ResourceId]
                : null;

            var skillName = !string.IsNullOrEmpty(activity.SkillId) && skillNames.ContainsKey(activity.SkillId)
                ? skillNames[activity.SkillId]
                : null;

            planItems.Add(new DailyPlanItem(
                Id: GeneratePlanItemId(date, activityType, activity.ResourceId, activity.SkillId, language),
                TitleKey: GetTitleKeyForActivity(activityType),
                DescriptionKey: GetDescriptionKeyForActivity(activityType),
                ActivityType: activityType,
                EstimatedMinutes: activity.EstimatedMinutes,
                Priority: activity.Priority,
                IsCompleted: false,
                CompletedAt: null,
                Route: route,
                RouteParameters: routeParams,
                ResourceId: activity.ResourceId,
                ResourceTitle: resourceTitle,
                SkillId: activity.SkillId,
                SkillName: skillName,
                VocabDueCount: activityType == PlanActivityType.VocabularyReview
                    ? (activity.VocabWordCount ?? vocabDueCount) // Use actual selected count if available, fallback to total
                    : null,
                DifficultyLevel: null,
                FocusVocabularyIds: activity.FocusVocabularyIds
            ));
        }

        var focusVocabularyIds = NormalizeFocusVocabularyIds(llmResponse.FocusVocabularyIds);
        if (focusVocabularyIds.Count == 0)
        {
            focusVocabularyIds = NormalizeFocusVocabularyIds(planItems.SelectMany(i => i.FocusVocabularyIds ?? Array.Empty<string>()).ToList());
        }

        return new TodaysPlan(
            GeneratedForDate: date,
            Items: planItems,
            EstimatedTotalMinutes: planItems.Where(i => !PlanStepTypes.IsExtra(i.Priority)).Sum(i => i.EstimatedMinutes),
            CompletedCount: 0,
            TotalCount: planItems.Count(i => !PlanStepTypes.IsExtra(i.Priority)),
            CompletionPercentage: 0.0,
            Streak: new StreakInfo(0, 0, null),
            ResourceTitles: null,
            SkillTitle: null,
            Rationale: llmResponse.Rationale,
            Narrative: narrative,
            FocusVocabularyIds: focusVocabularyIds
        );
    }

    /// <summary>
    /// The plan the shared pages show, from the plan service's payload (the device build's
    /// <c>IPlanService</c>): keys and routes as a reconstructed plan has them, and the completion
    /// percentage by minutes, as <c>ProgressService</c> computes it.
    /// </summary>
    public static TodaysPlan FromDto(SentenceStudio.Contracts.Plans.TodaysPlanDto dto, bool focusChosenByLearner)
    {
        var items = dto.Items
            .Where(i => PlanStepTypes.IsKnown(i.ActivityType))
            .OrderBy(i => i.Priority)
            .Select(item =>
            {
                PlanStepTypes.TryRead(item.ActivityType, out var activityType);
                var focus = NormalizeFocusVocabularyIds(item.FocusVocabularyIds);
                return new DailyPlanItem(
                    Id: item.Id,
                    TitleKey: GetTitleKeyForActivity(activityType),
                    DescriptionKey: GetDescriptionKeyForActivity(activityType),
                    ActivityType: activityType,
                    EstimatedMinutes: item.EstimatedMinutes,
                    Priority: item.Priority,
                    IsCompleted: item.IsCompleted,
                    CompletedAt: item.CompletedAtUtc,
                    Route: GetRouteForActivity(activityType),
                    RouteParameters: BuildRouteParameters(activityType, item.ResourceId, item.SkillId, focus),
                    ResourceId: item.ResourceId,
                    ResourceTitle: item.ResourceTitle,
                    SkillId: item.SkillId,
                    SkillName: item.SkillName,
                    VocabDueCount: item.VocabDueCount,
                    DifficultyLevel: item.DifficultyLevel,
                    MinutesSpent: item.MinutesSpent,
                    FocusVocabularyIds: focus);
            })
            .ToList();

        var planned = items.Where(i => !PlanStepTypes.IsExtra(i.Priority)).ToList();
        var spent = planned.Sum(i => i.MinutesSpent);
        var estimated = planned.Sum(i => i.EstimatedMinutes);
        var narrative = ToNarrative(dto.Narrative);

        return new TodaysPlan(
            GeneratedForDate: SentenceStudio.Services.Plans.PlanDayRules.ToDateKey(dto.GeneratedForDate),
            Items: items,
            EstimatedTotalMinutes: estimated,
            CompletedCount: planned.Count(i => i.IsCompleted),
            TotalCount: planned.Count,
            CompletionPercentage: estimated > 0 ? Math.Min(100, spent / (double)estimated * 100) : 0,
            Streak: new StreakInfo(dto.Streak.CurrentStreak, dto.Streak.LongestStreak,
                dto.Streak.LastPracticeDate is { } last ? SentenceStudio.Services.Plans.PlanDayRules.ToDateKey(last) : null),
            Rationale: dto.Rationale,
            Narrative: narrative,
            FocusVocabularyIds: dto.FocusVocabularyIds.Count > 0
                ? NormalizeFocusVocabularyIds(dto.FocusVocabularyIds)
                : NormalizeFocusVocabularyIds(items.SelectMany(i => i.FocusVocabularyIds ?? Array.Empty<string>()).ToList()),
            FocusChosenByLearner: focusChosenByLearner);
    }

    /// <summary>A plan's narrative as the dashboard reads it, from its wire form.</summary>
    public static PlanNarrative? ToNarrative(SentenceStudio.Contracts.Plans.PlanNarrativeDto? dto) => dto is not { } n ? null : new PlanNarrative(
        Resources: n.Resources.Select(r => new PlanResourceSummary(r.Id, r.Title, r.MediaType, r.SelectionReason)).ToList(),
        VocabInsight: n.VocabInsight is not { } v ? null : new VocabInsight(
            v.TotalDue, v.ReviewCount, v.NewCount, v.AverageMastery,
            v.StrugglingCategories.Select(t => new TagInsight(t.Tag, t.WordCount, t.AverageAccuracy, t.TotalAttempts)).ToList(),
            v.SampleStrugglingWords.ToList(),
            v.PatternInsight,
            v.PreviewWords.Select(w => new PlanPreviewWord(w.WordId, w.TargetTerm, w.NativeTerm)).ToList()),
        Story: n.Story,
        FocusAreas: n.FocusAreas.ToList());

    // "Warmup" is a planner's name for Conversation, not an activity type of its own.
    private static bool TryParseActivityType(string activityType, out PlanActivityType parsed) =>
        PlanStepTypes.TryRead(activityType == "Warmup" ? nameof(PlanActivityType.Conversation) : activityType, out parsed);

    /// <summary>
    /// Gets the route for a given activity type.
    /// Public to allow plan reconstruction from database without storing routes.
    /// </summary>
    public static string GetRouteForActivity(PlanActivityType activityType)
    {
        return activityType switch
        {
            PlanActivityType.VocabularyReview => "/vocabulary-quiz",
            PlanActivityType.Reading => "/reading",
            // Listening routes to Shadowing — no dedicated listening page exists.
            // Both activities use audio-based comprehension with the same UI.
            PlanActivityType.Listening => "/shadowing",
            PlanActivityType.VideoWatching => "/video-watching",
            PlanActivityType.Shadowing => "/shadowing",
            PlanActivityType.Cloze => "/cloze",
            PlanActivityType.Translation => "/translation",
            PlanActivityType.Writing => "/writing",
            PlanActivityType.SceneDescription => "/scene",
            PlanActivityType.Conversation => "/conversation",
            PlanActivityType.VocabularyGame => "/vocabulary-matching",
            PlanActivityType.NumberDrill => "/numberdrill",
            PlanActivityType.DailyReview => "/daily-review",
            PlanActivityType.Conjugation => "/conjugation",
            _ => throw new ArgumentException($"Unknown activity type: {activityType}")
        };
    }

    /// <summary>
    /// Builds route parameters for a given activity type with resource/skill IDs.
    /// Public to allow plan reconstruction from database without storing parameters.
    /// </summary>
    public static Dictionary<string, object> BuildRouteParameters(
        PlanActivityType activityType,
        string? resourceId,
        string? skillId,
        IReadOnlyList<string>? focusVocabularyIds = null)
    {
        var parameters = new Dictionary<string, object>();

        var normalizedFocusIds = NormalizeFocusVocabularyIds(focusVocabularyIds);
        if (ShouldPassFocusVocabularyIds(activityType) && normalizedFocusIds.Count > 0)
        {
            parameters["FocusVocabularyIds"] = string.Join(",", normalizedFocusIds);
        }

        if (activityType == PlanActivityType.VocabularyReview)
        {
            parameters["Mode"] = "SRS";
            parameters["DueOnly"] = true;
            // VocabularyReview is vocabulary-driven, NOT resource-driven
            // ResourceId is intentionally NOT passed to allow quiz to load from full user vocab pool
        }
        else if (activityType == PlanActivityType.VocabularyGame)
        {
            parameters["DueOnly"] = true;
            // VocabularyGame is vocabulary-driven, NOT resource-driven (like VocabularyReview)
            // ResourceId is intentionally NOT passed to allow matching to load from full user vocab pool
            if (!string.IsNullOrEmpty(skillId))
                parameters["SkillId"] = skillId;
        }
        else if (activityType == PlanActivityType.Cloze)
        {
            parameters["DueOnly"] = true;
            // Cloze is vocabulary-driven when launched from plan, NOT resource-driven
            // ResourceId is intentionally NOT passed to allow loading from full user vocab pool
            if (!string.IsNullOrEmpty(skillId))
                parameters["SkillId"] = skillId;
        }
        else if (activityType is PlanActivityType.DailyReview or PlanActivityType.Conjugation)
        {
            // Both choose their own words.
        }
        else if (activityType == PlanActivityType.NumberDrill)
        {
            parameters["DueOnly"] = true;
            // Layer 2: NumberDrill is vocabulary-driven (numbers aren't tied to resources)
            // ResourceId is intentionally NOT passed
        }
        else
        {
            // Resource-based activities
            if (!string.IsNullOrEmpty(resourceId))
                parameters["ResourceId"] = resourceId;
            if (!string.IsNullOrEmpty(skillId))
                parameters["SkillId"] = skillId;
        }

        return parameters;
    }

    /// <summary>
    /// Private helper that wraps the public method for use with PlanActivity objects.
    /// </summary>
    private static Dictionary<string, object> BuildRouteParameters(PlanActivity activity, PlanActivityType activityType)
    {
        return BuildRouteParameters(activityType, activity.ResourceId, activity.SkillId, activity.FocusVocabularyIds);
    }

    private static bool ShouldPassFocusVocabularyIds(PlanActivityType activityType)
    {
        return activityType is PlanActivityType.VocabularyReview
            or PlanActivityType.VocabularyGame
            or PlanActivityType.Cloze
            or PlanActivityType.Writing
            or PlanActivityType.Translation
            or PlanActivityType.Reading;
    }

    private static List<string> NormalizeFocusVocabularyIds(IReadOnlyList<string>? focusVocabularyIds)
    {
        return focusVocabularyIds?
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToList() ?? new List<string>();
    }

    private static string GetTitleKeyForActivity(PlanActivityType activityType)
    {
        return activityType switch
        {
            PlanActivityType.VocabularyReview => "plan_item_vocab_review_title",
            PlanActivityType.Reading => "plan_item_reading_title",
            PlanActivityType.Listening => "plan_item_listening_title",
            PlanActivityType.VideoWatching => "plan_item_video_watching_title",
            PlanActivityType.Shadowing => "plan_item_shadowing_title",
            PlanActivityType.Cloze => "plan_item_cloze_title",
            PlanActivityType.Translation => "plan_item_translation_title",
            PlanActivityType.Writing => "plan_item_writing_title",
            PlanActivityType.SceneDescription => "plan_item_scene_description_title",
            PlanActivityType.Conversation => "plan_item_conversation_title",
            PlanActivityType.VocabularyGame => "plan_item_vocab_game_title",
            PlanActivityType.NumberDrill => "PlanItemNumberDrillTitle",
            PlanActivityType.DailyReview => "plan_item_daily_review_title",
            PlanActivityType.Conjugation => "plan_item_conjugation_title",
            _ => "plan_item_unknown_title"
        };
    }

    private static string GetDescriptionKeyForActivity(PlanActivityType activityType)
    {
        return activityType switch
        {
            PlanActivityType.VocabularyReview => "plan_item_vocab_review_desc",
            PlanActivityType.Reading => "plan_item_reading_desc",
            PlanActivityType.Listening => "plan_item_listening_desc",
            PlanActivityType.VideoWatching => "plan_item_video_watching_desc",
            PlanActivityType.Shadowing => "plan_item_shadowing_desc",
            PlanActivityType.Cloze => "plan_item_cloze_desc",
            PlanActivityType.Translation => "plan_item_translation_desc",
            PlanActivityType.Writing => "plan_item_writing_desc",
            PlanActivityType.SceneDescription => "plan_item_scene_description_desc",
            PlanActivityType.Conversation => "plan_item_conversation_desc",
            PlanActivityType.VocabularyGame => "plan_item_vocab_game_desc",
            PlanActivityType.NumberDrill => "PlanItemNumberDrillDesc",
            PlanActivityType.DailyReview => "plan_item_daily_review_desc",
            PlanActivityType.Conjugation => "plan_item_conjugation_desc",
            _ => "plan_item_unknown_desc"
        };
    }

    /// <summary>
    /// A plan item's stable ID. With a <paramref name="language"/> (one plan per language per
    /// day) the same activity in two languages' plans gets two IDs; without
    /// one the ID is as it always was.
    /// </summary>
    public static string GeneratePlanItemId(DateTime date, PlanActivityType activityType, string? resourceId, string? skillId,
        string? language = null)
    {
        var components = new List<string>
        {
            date.ToString("yyyy-MM-dd"),
            activityType.ToString()
        };

        if (!string.IsNullOrEmpty(resourceId))
            components.Add($"R{resourceId}");
        if (!string.IsNullOrEmpty(skillId))
            components.Add($"S{skillId}");
        if (!string.IsNullOrEmpty(language))
            components.Add($"L{language}");

        var combined = string.Join("_", components);

        // Use deterministic hash to create stable ID
        // This ensures same inputs always produce same ID
        using var sha = System.Security.Cryptography.SHA256.Create();
        var hash = sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(combined));
        var guid = new Guid(hash.Take(16).ToArray());

        return guid.ToString("N")[..16]; // Take first 16 chars for reasonable length
    }
}
