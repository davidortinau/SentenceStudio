using CoreSync;
using Microsoft.EntityFrameworkCore;
using SentenceStudio.Data;

namespace SentenceStudio.Api.Sync;

/// <summary>
/// A Recent Self study combination has the same ID on every device and the web
/// (<see cref="SentenceStudio.Services.SyncIds.SelfStudyRecent"/>). When two devices studied it
/// before syncing, the copy studied most recently wins (<see cref="LatestCopyUploadMerge"/>), so
/// every client lists the combinations in the same order. Only the authenticated owner's rows are
/// read or written.
/// </summary>
internal static class SelfStudyRecentUploadMerge
{
    public const string Table = "SelfStudyRecent";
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
        var stored = await db.SelfStudyRecents.AsNoTracking()
            .Where(row => ids.Contains(row.Id) && row.UserProfileId == owner)
            .Select(row => new { row.Id, row.LastStudiedAt })
            .ToListAsync(ct);
        return LatestCopyUploadMerge.Compare(Table, OwnerColumn, "LastStudiedAt", uploaded,
            stored.Select(row => (row.Id, (DateTime?)row.LastStudiedAt)));
    }
}
