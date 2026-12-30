using Microsoft.Extensions.Logging;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Services.Progress;

/// <summary>
/// The activity log from a learner's plan rows (active and archived) in a date range: days, the
/// plans within a day (items made within 60 seconds of each other), and Monday-anchored weeks,
/// newest first. Shared by the EF <see cref="ProgressService"/> and the device build's.
/// </summary>
public static class ActivityLogBuilder
{
    public static List<ActivityLogWeek> Build(
        IReadOnlyList<DailyPlanCompletion> completions,
        DateTime fromUtc,
        DateTime toUtc,
        ActivityCategory? filter,
        Dictionary<string, string> resourceLookup,
        Dictionary<string, string> skillLookup,
        ILogger logger)
    {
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
                        plans.Add(BuildActivityLogPlan(currentPlan, resourceLookup, skillLookup, filter, logger));
                        currentPlan = new List<DailyPlanCompletion> { dayCompletions[i] };
                    }
                }
                plans.Add(BuildActivityLogPlan(currentPlan, resourceLookup, skillLookup, filter, logger));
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

        logger.LogDebug("Built {WeekCount} weeks with {DayCount} active days", weeks.Count, activityLogDays.Count);

        return weeks;
    }

    private static ActivityLogPlan BuildActivityLogPlan(
        List<DailyPlanCompletion> completions,
        Dictionary<string, string> resourceLookup,
        Dictionary<string, string> skillLookup,
        ActivityCategory? filter,
        ILogger logger)
    {
        var entries = new List<ActivityLogEntry>();

        foreach (var completion in completions)
        {
            if (SentenceStudio.Services.Plans.PlanStepTypes.IsUntouchedExtra(completion))
                continue;
            // Parse ActivityType
            if (!Enum.TryParse<PlanActivityType>(completion.ActivityType, out var actType))
            {
                logger.LogWarning("Failed to parse ActivityType '{ActivityType}' for completion {Id}", completion.ActivityType, completion.Id);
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
                DescriptionKey: completion.DescriptionKey,
                IsUnfinishedExtra: SentenceStudio.Services.Plans.PlanStepTypes.IsUnfinishedExtra(completion)
            ));
        }

        var generatedAt = completions.FirstOrDefault()?.CreatedAt ?? DateTime.UtcNow;
        var rationale = completions.FirstOrDefault()?.Rationale;
        var narrativeJson = completions.FirstOrDefault()?.NarrativeJson;

        return new ActivityLogPlan(
            GeneratedAt: generatedAt,
            Items: entries,
            CompletedCount: entries.Count(e => e.IsCompleted),
            TotalCount: entries.Count(e => !e.IsUnfinishedExtra),
            IsFullyCompleted: entries.Any(e => e.IsCompleted) && entries.All(e => e.IsCompleted || e.IsUnfinishedExtra),
            TotalMinutesSpent: entries.Sum(e => e.MinutesSpent),
            TotalEstimatedMinutes: entries.Sum(e => e.EstimatedMinutes),
            Rationale: rationale,
            NarrativeJson: narrativeJson
        );
    }

    private static List<ActivityLogWeek> BuildWeeks(DateTime fromDate, DateTime toDate, List<ActivityLogDay> activityLogDays)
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
