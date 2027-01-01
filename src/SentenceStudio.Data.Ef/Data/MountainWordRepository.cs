using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Data.Stores;
using SentenceStudio.Services;
using SentenceStudio.Services.Progress;

namespace SentenceStudio.Data;

/// <summary>
/// <see cref="IMountainWordStore"/> on the server's database: four reads however many words there are,
/// each of a few columns. What they mean is the shared <see cref="MountainWords"/>.
/// </summary>
public sealed class MountainWordRepository(IServiceProvider services, ILogger<MountainWordRepository> logger) : IMountainWordStore
{
    public async Task<IReadOnlyList<MountainWord>> GetMountainWordsAsync(
        string userProfileId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(userProfileId))
        {
            logger.LogWarning("GetMountainWordsAsync called without a learner: nothing was read.");
            return [];
        }
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var language = await TargetLanguageQueries.ForOwnerAsync(db, userProfileId, cancellationToken);
        var mode = await db.GetLearningModeAsync(userProfileId, cancellationToken);
        var words = await db.VocabularyWords.AsNoTracking().MetBy(userProfileId, language)
            .Select(word => new { word.Id, word.TargetLanguageTerm, word.NativeLanguageTerm, word.CreatedAt })
            .ToListAsync(cancellationToken);
        if (words.Count == 0)
            return [];
        var practice = await db.VocabularyProgresses.AsNoTracking().Where(row => row.UserId == userProfileId)
            .Select(row => new { row.VocabularyWordId, row.VerificationState, row.MasteryScore, row.ProductionInStreak,
                row.TotalAttempts, row.LastPracticedAt })
            .ToListAsync(cancellationToken);
        var own = db.LearningResources.AsNoTracking().Where(resource => resource.UserProfileId == userProfileId && !resource.IsSmartResource);
        var resources = await own.Select(resource => new { resource.Id, resource.SourceKind, resource.MediaType, resource.CreatedAt })
            .ToListAsync(cancellationToken);
        var links = await db.ResourceVocabularyMappings.AsNoTracking()
            .Join(own, link => link.ResourceId, resource => resource.Id, (link, _) => new { link.VocabularyWordId, link.ResourceId })
            .ToListAsync(cancellationToken);
        return MountainWords.From(
            words.Select(word => new MountainWords.Word(word.Id, word.TargetLanguageTerm, word.NativeLanguageTerm, word.CreatedAt)),
            practice.Select(row => new MountainWords.Practice(row.VocabularyWordId, row.VerificationState, row.MasteryScore,
                row.ProductionInStreak, row.TotalAttempts, row.LastPracticedAt)),
            resources.Select(resource => new WordSources.Resource(resource.Id, resource.SourceKind, resource.MediaType, false, resource.CreatedAt)),
            links.Select(link => (link.VocabularyWordId, link.ResourceId)), mode);
    }
}
