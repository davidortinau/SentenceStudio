using Microsoft.Extensions.Logging;
using SentenceStudio.Native.Device.History;
using SentenceStudio.Services.Progress;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Device.Activities;

/// <summary>
/// <see cref="INativeUserActivityWriter"/> on the device: the answer record goes through batch 0's
/// <see cref="DeviceHistoryWriter"/> (written once by its ID, queued as <c>history.add</c>). Like
/// <c>UserActivityRepository.SaveAsync</c> it answers -1, logged, when nothing was saved (no
/// signed-in learner, another learner's row, a database error), so the presenter shows its error.
/// </summary>
public sealed class DeviceUserActivityWriter(
    DeviceHistoryWriter history, ILogger<DeviceUserActivityWriter> logger, ProgressCacheService? cache = null)
    : INativeUserActivityWriter
{
    public async Task<int> SaveAsync(UserActivity item)
    {
        ArgumentNullException.ThrowIfNull(item);
        try
        {
            // No owner, no write: an unowned row is invisible to every learner and the server refuses it.
            if (string.IsNullOrWhiteSpace(item.UserProfileId))
            {
                logger.LogWarning("UserActivity save refused: no owner on the item.");
                return -1;
            }
            await history.AddUserActivityAsync(item, CancellationToken.None).ConfigureAwait(false);
            cache?.InvalidateVocabSummary();
            cache?.InvalidatePracticeHeat();
            return 1;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "A UserActivity row was not saved.");
            return -1;
        }
    }
}
