using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Data.Stores;
using SentenceStudio.Services;
using SentenceStudio.Services.DailyReview;
using SentenceStudio.Services.Plans;
using SentenceStudio.Services.Progress;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Data;

/// <summary>
/// The mountain's words on the server's database: for the Library, for today on Study, and with their past. A few
/// reads however many words there are, each of a few columns; what they mean is shared
/// (<see cref="MountainWords"/>, <see cref="TodaysWords"/>, <see cref="MountainHistory"/>).
/// </summary>
public sealed class MountainWordRepository(IServiceProvider services, ILogger<MountainWordRepository> logger)
    : IMountainWordStore, ITodaysMountainStore, IMountainHistoryStore
{
    private bool IsLearner(string userProfileId, string operation)
    {
        if (!string.IsNullOrWhiteSpace(userProfileId))
            return true;
        logger.LogWarning("{Operation} called without a learner: nothing was read.", operation);
        return false;
    }

    public async Task<IReadOnlyList<MountainWord>> GetMountainWordsAsync(
        string userProfileId, CancellationToken cancellationToken = default)
    {
        if (!IsLearner(userProfileId, nameof(GetMountainWordsAsync)))
            return [];
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return (await ReadAsync(db, userProfileId, null, cancellationToken)).Words;
    }

    public async Task<TodaysWords> GetTodaysWordsAsync(string userProfileId, TodaysSet set, IPlanDateContext date,
        CancellationToken cancellationToken = default)
    {
        if (set.IsEmpty || !IsLearner(userProfileId, nameof(GetTodaysWordsAsync)))
            return TodaysWords.None;
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Expression<Func<VocabularyWord, bool>> only = set.WordIds.Count > 0
            ? word => set.WordIds.Contains(word.Id)
            : word => db.ResourceVocabularyMappings.Any(link => link.VocabularyWordId == word.Id && set.ResourceIds.Contains(link.ResourceId)
                && link.Resource.UserProfileId == userProfileId);
        var (words, _) = await ReadAsync(db, userProfileId, only, cancellationToken);
        var start = DateTime.SpecifyKind(date.ToUtcMidnight(date.UserLocalDate), DateTimeKind.Utc);
        // A day wider than asked on each side, because the columns differ in how they keep a time zone: the time read decides.
        var (early, late) = (start.AddDays(-1), start.AddDays(2));
        var answers = await db.VocabularyLearningContexts.AsNoTracking()
            .Where(answer => answer.LearnedAt < late && answer.InputMode.ToLower() != "passive"
                && (answer.ContextType == null || answer.ContextType.ToLower() != "exposure"))
            .Join(db.VocabularyProgresses.Where(row => row.UserId == userProfileId && row.TotalAttempts > 0 && row.LastPracticedAt >= early),
                answer => answer.VocabularyProgressId, row => row.Id, (answer, row) => new { row.VocabularyWordId, answer.LearnedAt })
            .ToListAsync(cancellationToken);
        var known = await db.VocabularyStageChanges.AsNoTracking()
            .Where(change => change.UserProfileId == userProfileId && change.ToStage == VocabularyStage.Known && change.ChangedAt >= early)
            .Select(change => new { change.VocabularyWordId, change.ChangedAt }).ToListAsync(cancellationToken);
        var day = DailyReviewRules.DayKey(date.UserLocalDate);
        var reviewed = await db.DailyReviewAnswers.AsNoTracking()
            .Where(answer => answer.UserProfileId == userProfileId && answer.SessionDay == day && answer.WasCorrect != null)
            .Select(answer => answer.VocabularyWordId).Distinct().ToListAsync(cancellationToken);
        return TodaysWords.From(words, answers.Select(answer => (answer.VocabularyWordId, answer.LearnedAt)),
            known.Select(change => (change.VocabularyWordId, change.ChangedAt)), start, reviewed);
    }

    public async Task<MountainHistory> GetMountainHistoryAsync(string userProfileId, CancellationToken cancellationToken = default)
    {
        if (!IsLearner(userProfileId, nameof(GetMountainHistoryAsync)))
            return MountainHistory.None;
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var (words, practice) = await ReadAsync(db, userProfileId, null, cancellationToken);
        var changes = await db.VocabularyStageChanges.AsNoTracking().Where(change => change.UserProfileId == userProfileId)
            .OrderBy(change => change.ChangedAt).ThenBy(change => change.Id)
            .Select(change => new { change.VocabularyWordId, change.FromStage, change.ToStage, change.ChangedAt })
            .ToListAsync(cancellationToken);
        return MountainHistory.From(words, practice, changes.Select(change =>
            (change.VocabularyWordId, new MountainChange(change.FromStage, change.ToStage, change.ChangedAt))), changes.FirstOrDefault()?.ChangedAt);
    }

    /// <param name="only">Which of the met words; null for all.</param>
    private static async Task<(IReadOnlyList<MountainWord> Words, List<MountainWords.Practice> Practice)> ReadAsync(
        ApplicationDbContext db, string owner, Expression<Func<VocabularyWord, bool>>? only, CancellationToken cancellationToken)
    {
        var language = await TargetLanguageQueries.ForOwnerAsync(db, owner, cancellationToken);
        var mode = await db.GetLearningModeAsync(owner, cancellationToken);
        var met = db.VocabularyWords.AsNoTracking().MetBy(owner, language);
        if (only is not null)
            met = met.Where(only);
        var words = await met.Select(word => new { word.Id, word.TargetLanguageTerm, word.NativeLanguageTerm, word.CreatedAt })
            .ToListAsync(cancellationToken);
        if (words.Count == 0)
            return ([], []);
        // All of the learner's rows, or those of the words asked for.
        var asked = db.VocabularyWords.OwnedBy(owner);
        if (only is not null)
            asked = asked.Where(only);
        var rows = db.VocabularyProgresses.AsNoTracking().Where(row => row.UserId == owner);
        var links = db.ResourceVocabularyMappings.AsNoTracking().AsQueryable();
        if (only is not null)
        {
            rows = rows.Where(row => asked.Any(word => word.Id == row.VocabularyWordId));
            links = links.Where(link => asked.Any(word => word.Id == link.VocabularyWordId));
        }
        var practice = (await rows.Select(row => new { row.VocabularyWordId, row.VerificationState, row.MasteryScore, row.ProductionInStreak,
                row.TotalAttempts, row.LastPracticedAt, row.FirstSeenAt, row.MasteredAt, row.UserDeclaredAt })
            .ToListAsync(cancellationToken)).Select(row => new MountainWords.Practice(row.VocabularyWordId, row.VerificationState,
                row.MasteryScore, row.ProductionInStreak, row.TotalAttempts, row.LastPracticedAt)
            {
                FirstSeenAt = row.FirstSeenAt, MasteredAt = row.MasteredAt, DeclaredAt = row.UserDeclaredAt,
            }).ToList();
        var own = db.LearningResources.AsNoTracking().Where(resource => resource.UserProfileId == owner && !resource.IsSmartResource);
        var resources = await own.Select(resource => new { resource.Id, resource.SourceKind, resource.MediaType, resource.CreatedAt })
            .ToListAsync(cancellationToken);
        var linked = await links.Join(own, link => link.ResourceId, resource => resource.Id, (link, _) => new { link.VocabularyWordId, link.ResourceId })
            .ToListAsync(cancellationToken);
        return (MountainWords.From(
            words.Select(word => new MountainWords.Word(word.Id, word.TargetLanguageTerm, word.NativeLanguageTerm, word.CreatedAt)), practice,
            resources.Select(resource => new WordSources.Resource(resource.Id, resource.SourceKind, resource.MediaType, false, resource.CreatedAt)),
            linked.Select(link => (link.VocabularyWordId, link.ResourceId)), mode), practice);
    }
}
