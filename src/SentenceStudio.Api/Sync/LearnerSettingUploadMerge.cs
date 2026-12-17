using CoreSync;
using Microsoft.EntityFrameworkCore;
using SentenceStudio.Data;

namespace SentenceStudio.Api.Sync;

/// <summary>
/// A learner's setting for one language has the same ID on every device and the web
/// (<see cref="SentenceStudio.Services.SyncIds.LearnerSetting"/>). When two devices changed it
/// before syncing, the copy changed most recently wins (<see cref="LatestCopyUploadMerge"/>), not
/// whichever upload arrives last. Only the authenticated owner's rows are read or written.
/// </summary>
internal static class LearnerSettingUploadMerge
{
    public const string Table = "LearnerSetting";
    internal const string OwnerColumn = "UserProfileId";

    public static LatestCopyUploadMerge.Plan Empty { get; } =
        LatestCopyUploadMerge.Plan.Empty(Table, OwnerColumn);

    public static async Task<LatestCopyUploadMerge.Plan> PrepareAsync(
        ApplicationDbContext db, IReadOnlyList<SyncItem> items, string owner, CancellationToken ct)
    {
        var uploaded = LatestCopyUploadMerge.UploadedById(items, Table);
        if (uploaded.Count == 0)
            return Empty;

        var ids = uploaded.Keys.ToArray();
        var stored = await db.LearnerSettings.AsNoTracking()
            .Where(row => ids.Contains(row.Id) && row.UserProfileId == owner)
            .Select(row => new { row.Id, row.UpdatedAt })
            .ToListAsync(ct);
        return LatestCopyUploadMerge.Compare(Table, OwnerColumn, "UpdatedAt", uploaded,
            stored.Select(row => (row.Id, (DateTime?)row.UpdatedAt)));
    }
}
