using SentenceStudio.Services.Progress;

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
}
