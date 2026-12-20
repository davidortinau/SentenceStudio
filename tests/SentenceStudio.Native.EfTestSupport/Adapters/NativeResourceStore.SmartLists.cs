using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Services.Plans;

namespace SentenceStudio.Native.Adapters;

/// <summary>
/// The smart lists (Daily Review, New Words and the rest) follow the learner's progress on the
/// device (issue 490). A native head makes its plans on the device with a read-only generator, so
/// nothing a learner does in a native app alone reaches the server's refresh, and the Resources
/// screen went on showing the links as they were last synced: Daily Review full of Known words.
/// Opening Resources brings the owner's existing lists up to date before it reads them.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="SmartResourceService"/> is built here for the call and is not registered with the
/// head. Registered, it would switch on the seed in
/// <c>UserProfileRepository.EnsureSmartResourcesAsync</c> for every profile load the shared
/// services make, some of them inside the plan's SQLite write transaction, and would create lists
/// on a device. Here it only refreshes the lists the device already has, on the list read's own
/// connection, outside any other operation's transaction.
/// </para>
/// <para>
/// A refresh that fails throws. The stored lists are the learner's and stay as they were:
/// <c>NativeResourcePresenter</c> still reads and shows them, with the load error and Retry,
/// so stale lists are never shown as up to date. Links the refresh stored before it failed
/// are a local write all the same and are marked as waiting for sync.
/// </para>
/// </remarks>
public sealed partial class NativeResourceStore
{
    // The refresh reads the owner's words and progress, so a list read does not repeat it while
    // nothing it depends on can have changed: no local write since (every one moves the owner's
    // pending-write revision; practice does), the same local day (a word comes due with the
    // day), the same target language (the lists hold that language's words), and not long ago
    // (rows a sync downloaded move neither).
    private static readonly TimeSpan SmartListRefreshInterval = TimeSpan.FromMinutes(15);
    private readonly SemaphoreSlim _smartListRefresh = new(1, 1);
    private readonly Dictionary<string, SmartListStamp> _smartListsRefreshed = new(StringComparer.Ordinal);

    private readonly record struct SmartListStamp(
        long Revision, DateOnly LocalDate, string? Language, long Timestamp);

    public async Task BringSmartListsUpToDateAsync(string owner, CancellationToken cancellationToken)
    {
        if (!IsActiveOwner(owner))
        {
            logger.LogWarning("Native smart list refresh refused an absent owner.");
            return;
        }

        // One at a time: two refreshes working out the same difference would both add its links.
        await _smartListRefresh.WaitAsync(cancellationToken);
        try
        {
            using var scope = scopes.CreateScope();
            var localDate = scope.ServiceProvider.GetRequiredService<IPlanDateContext>().UserLocalDate;
            var language = await TargetLanguageQueries.ForOwnerAsync(
                scope.ServiceProvider.GetRequiredService<ApplicationDbContext>(), owner, cancellationToken);
            if (_smartListsRefreshed.TryGetValue(owner, out var last)
                && last.Revision == pendingWrites.Revision(owner)
                && last.LocalDate == localDate
                && string.Equals(last.Language, language, StringComparison.OrdinalIgnoreCase)
                && Stopwatch.GetElapsedTime(last.Timestamp) < SmartListRefreshInterval)
                return;

            var smartLists = ActivatorUtilities.CreateInstance<SmartResourceService>(scope.ServiceProvider);
            var linksWritten = false;
            try
            {
                await smartLists.RefreshAllSmartResourcesAsync(owner, () => linksWritten = true);
            }
            finally
            {
                // The changed links are a local write like any other: they wait for the next
                // sync. Also when the refresh then failed: a list refreshed before the one that
                // failed, or a removal stored before its list's addition was refused, is in the
                // database, and a retry that finds nothing more to change would never mark it.
                if (linksWritten)
                    pendingWrites.MarkPending(owner);
            }
            // Only a refresh that finished: one that failed is tried again by the next read.
            _smartListsRefreshed[owner] = new(
                pendingWrites.Revision(owner), localDate, language, Stopwatch.GetTimestamp());
        }
        finally
        {
            _smartListRefresh.Release();
        }
    }
}
