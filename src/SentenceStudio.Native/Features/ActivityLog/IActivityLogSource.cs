using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Data;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Features.ActivityLog;

/// <summary>What the Activity Log reads of one owner's plan history, from EF or from the device's own database.</summary>
internal sealed record ActivityLogRows(
    List<DailyPlanCompletion> Completions, bool HasMore,
    IReadOnlyDictionary<string, string?> ResourceNames, IReadOnlyDictionary<string, string?> SkillNames);

internal interface IActivityLogSource
{
    /// <summary>
    /// The owner's completions dated <paramref name="fromDate"/> to <paramref name="toDate"/> (oldest
    /// first, then by creation and ID); whether an earlier one of <paramref name="eligibleTypes"/>
    /// exists; and, for the rows found, the titles of the owner's resources and not archived skills.
    /// </summary>
    Task<ActivityLogRows> ReadAsync(
        string owner, DateTime fromDate, DateTime toDate, IReadOnlyCollection<string> eligibleTypes,
        CancellationToken cancellationToken);
}
