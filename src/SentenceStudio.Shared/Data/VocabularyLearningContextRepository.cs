using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace SentenceStudio.Data;

public class VocabularyLearningContextRepository : SentenceStudio.Data.Stores.IVocabularyLearningContextStore
{
    private readonly IServiceProvider _serviceProvider;
    private readonly ISyncService? _syncService;
    private readonly ILogger<VocabularyLearningContextRepository> _logger;

    public VocabularyLearningContextRepository(IServiceProvider serviceProvider, ILogger<VocabularyLearningContextRepository> logger, ISyncService? syncService = null)
    {
        _serviceProvider = serviceProvider;
        _logger = logger;
        _syncService = syncService;
    }

    public async Task<List<VocabularyLearningContext>> ListAsync()
    {
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.VocabularyLearningContexts
            .Include(vlc => vlc.VocabularyProgress)
                .ThenInclude(vp => vp.VocabularyWord)
            .Include(vlc => vlc.LearningResource)
            .ToListAsync();
    }

    public async Task<List<VocabularyLearningContext>> GetByProgressIdAsync(string vocabularyProgressId)
    {
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.VocabularyLearningContexts
            .Include(vlc => vlc.LearningResource)
            .Where(vlc => vlc.VocabularyProgressId == vocabularyProgressId)
            .OrderByDescending(vlc => vlc.LearnedAt)
            .ToListAsync();
    }

    public async Task<List<VocabularyLearningContext>> GetRecentAttemptsAsync(string vocabularyProgressId, int count)
    {
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.VocabularyLearningContexts
            .Where(vlc => vlc.VocabularyProgressId == vocabularyProgressId)
            .OrderByDescending(vlc => vlc.LearnedAt)
            .Take(count)
            .ToListAsync();
    }

    /// <summary>
    /// True when a quiz answer on one of the round's words was scored for the learner since the
    /// run started (<see cref="QuizRoundScoring"/>).
    /// </summary>
    public async Task<bool> QuizRoundWasScoredAsync(
        string userId, IEnumerable<string> roundWordIds, DateTime runStartedAt,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(userId))
        {
            _logger.LogWarning("QuizRoundWasScoredAsync called without a user; reporting no scored answer.");
            return false;
        }

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await QuizRoundScoring.WasScoredSinceAsync(
            db, userId, roundWordIds, runStartedAt, cancellationToken);
    }

    public async Task<List<VocabularyLearningContext>> GetByActivityAsync(string activity)
    {
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.VocabularyLearningContexts
            .Include(vlc => vlc.VocabularyProgress)
                .ThenInclude(vp => vp.VocabularyWord)
            .Include(vlc => vlc.LearningResource)
            .Where(vlc => vlc.Activity == activity)
            .OrderByDescending(vlc => vlc.LearnedAt)
            .ToListAsync();
    }

    public async Task<VocabularyLearningContext> SaveAsync(VocabularyLearningContext item)
    {
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        
        try
        {
            item.UpdatedAt = DateTime.UtcNow;
            
            var existsInDb = await db.VocabularyLearningContexts.AnyAsync(x => x.Id == item.Id);

            if (existsInDb)
            {
                // For updates, detach any tracked navigation properties to avoid conflicts
                if (item.VocabularyProgress != null)
                {
                    db.Entry(item.VocabularyProgress).State = EntityState.Detached;
                    item.VocabularyProgress = null;
                }
                
                if (item.LearningResource != null)
                {
                    db.Entry(item.LearningResource).State = EntityState.Detached;
                    item.LearningResource = null;
                }
                
                db.VocabularyLearningContexts.Update(item);
            }
            else
            {
                item.CreatedAt = DateTime.UtcNow;
                db.VocabularyLearningContexts.Add(item);
            }
            
            await db.SaveChangesAsync();
            
            _syncService?.TriggerSyncAsync().ConfigureAwait(false);
            
            return item;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error occurred in SaveAsync");
            throw;
        }
    }

    public async Task<int> DeleteAsync(VocabularyLearningContext item)
    {
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        
        try
        {
            db.VocabularyLearningContexts.Remove(item);
            int result = await db.SaveChangesAsync();
            
            _syncService?.TriggerSyncAsync().ConfigureAwait(false);
            
            return result;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error occurred in DeleteAsync");
            return -1;
        }
    }
}
