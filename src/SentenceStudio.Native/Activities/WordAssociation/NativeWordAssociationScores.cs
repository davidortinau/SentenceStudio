using Microsoft.Extensions.Logging;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native;

/// <summary>
/// Source WordAssociationService high scores: one
/// <see cref="WordAssociationScore"/> row per finished round (a history row, kept once by its
/// ID and sent as <c>history.add</c> on the device data layer), an all-time high and a weekly high
/// (Monday-anchored, local calendar). Unlike the source, every read and write
/// requires an owner and never uses an empty profile id.
/// </summary>
public sealed class NativeWordAssociationScores(
    INativeWordAssociationScoreStore scores, ILogger<NativeWordAssociationScores> logger)
{
    /// <summary>Source CheckHighScoreAsync, evaluated before the round is saved.</summary>
    public async Task<NativeWordAssociationHighScore> CheckHighScoreAsync(
        string owner, int score, DateTime localNow, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(owner))
            return NativeWordAssociationHighScore.None;
        var allTime = await scores.BestScoreAsync(owner, null, cancellationToken);
        if (score > allTime)
            return NativeWordAssociationHighScore.AllTime;
        var weekly = await scores.BestScoreAsync(owner, WeekStartUtc(localNow), cancellationToken);
        return score > weekly ? NativeWordAssociationHighScore.Weekly : NativeWordAssociationHighScore.None;
    }

    /// <summary>Source SaveRoundScoreAsync. Returns false when the row could not be written.</summary>
    public async Task<bool> SaveAsync(string owner, int score, int totalClues,
        IReadOnlyList<string> wordIds, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(owner))
            return false;
        try
        {
            var now = DateTime.UtcNow;
            await scores.AddAsync(new WordAssociationScore
            {
                UserProfileId = owner,
                RoundScore = score,
                TotalClues = totalClues,
                WordCount = wordIds.Count,
                WordIds = string.Join(",", wordIds),
                CreatedAt = now,
                UpdatedAt = now
            }, cancellationToken);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Word Association could not save a round score.");
            return false;
        }
    }

    /// <summary>Monday 00:00 of the local week, as the UTC instant the table stores.</summary>
    internal static DateTime WeekStartUtc(DateTime localNow)
    {
        var today = localNow.Date;
        var daysSinceMonday = ((int)today.DayOfWeek + 6) % 7;
        var start = DateTime.SpecifyKind(today.AddDays(-daysSinceMonday), DateTimeKind.Local);
        return start.ToUniversalTime();
    }
}
