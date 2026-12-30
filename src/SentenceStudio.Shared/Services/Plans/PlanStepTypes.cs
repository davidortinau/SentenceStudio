using SentenceStudio.Services.Progress;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Services.Plans;

/// <summary>
/// Reads a plan row's stored activity type. A synced plan can hold a step made by a newer build
/// than this one. Such a step is left out of what this build shows and counts, never shown as
/// another activity. Reading a plan never changes its row, and adjusting one (a regeneration that
/// merges, a change through Sam and its undo) keeps it for the clients that know it. Clearing the
/// day's plan clears it with the rest.
/// </summary>
public static class PlanStepTypes
{
    /// <summary>The activity type with exactly this name; false for one this build does not know.</summary>
    public static bool TryRead(string? stored, out PlanActivityType activity) =>
        Enum.TryParse(stored, ignoreCase: false, out activity)
        // TryParse also takes numbers and comma lists, which are never stored names.
        && string.Equals(Enum.GetName(activity), stored, StringComparison.Ordinal);

    public static bool IsKnown(string? stored) => TryRead(stored, out _);

    /// <summary>
    /// Priorities from here on are steps past the session length: what a longer study time would
    /// add. They are shown muted, can be done, and are in no total and no "plan finished".
    /// </summary>
    public const int FirstExtraPriority = 100;

    public static bool IsExtra(int priority) => priority >= FirstExtraPriority;

    /// <summary>A new step's priority behind <paramref name="offset"/>; an extra one keeps its place past the study time.</summary>
    public static int Behind(int offset, int priority) => IsExtra(priority) ? priority : offset + priority;

    /// <summary>
    /// A step past the study time that was not finished. The activity log shows its minutes, and does not
    /// count it: the day's plan is complete without it.
    /// </summary>
    public static bool IsUnfinishedExtra(DailyPlanCompletion row) =>
        IsExtra(row.Priority) && !row.IsCompleted && !row.PlanItemId.StartsWith(PlanDayRules.AdHocPlanItemPrefix, StringComparison.Ordinal);

    /// <summary>An extra step nobody did, which the activity log leaves out: the day's plan is complete without it.</summary>
    public static bool IsUntouchedExtra(DailyPlanCompletion row) =>
        IsUnfinishedExtra(row) && row.MinutesSpent == 0;
}
