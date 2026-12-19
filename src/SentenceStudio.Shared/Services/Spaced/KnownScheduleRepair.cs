using Microsoft.EntityFrameworkCore;
using SentenceStudio.Data;

namespace SentenceStudio.Services.Spaced;

/// <summary>
/// Known words (MasteryScore &gt;= 0.85 and ProductionInStreak &gt;= 2) mastered before PR #155
/// may hold a near-term NextReviewDate, because SM-2 set a short interval before the mastery
/// check. This moves them to a 60-day interval. Idempotent: a repaired row no longer matches.
/// </summary>
/// <remarks>
/// MAUI devices run it at startup (<see cref="SyncService"/>); the API runs it at startup on its
/// fenced session, so the device layer (sync v2) receives repaired rows through an ordinary pull
/// and never runs it itself.
/// </remarks>
public static class KnownScheduleRepair
{
    /// <returns>How many progress rows were moved.</returns>
    public static Task<int> ApplyAsync(ApplicationDbContext db, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        var sql = db.Database.ProviderName?.Contains("Npgsql", StringComparison.Ordinal) == true
            ? """
              UPDATE "VocabularyProgress"
              SET "ReviewInterval" = 60,
                  "NextReviewDate" = NOW() + INTERVAL '60 days',
                  "UpdatedAt" = NOW()
              WHERE "MasteryScore" >= 0.85
                AND "ProductionInStreak" >= 2
                AND ("ReviewInterval" < 60 OR "ReviewInterval" IS NULL)
              """
            : """
              UPDATE VocabularyProgress
              SET ReviewInterval = 60,
                  NextReviewDate = datetime('now', '+60 days'),
                  UpdatedAt = datetime('now')
              WHERE MasteryScore >= 0.85
                AND ProductionInStreak >= 2
                AND (ReviewInterval < 60 OR ReviewInterval IS NULL)
              """;
        return db.Database.ExecuteSqlRawAsync(sql, cancellationToken);
    }
}
