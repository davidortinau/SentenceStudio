using SentenceStudio.Shared.Models;

namespace SentenceStudio.Data.Stores;

/// <summary>
/// The diary calls the shared pages make, for the signed-in learner. The web answers it with
/// <see cref="DiaryEntryRepository"/>; a device data layer with its own store.
/// </summary>
public interface IDiaryEntryStore
{
    Task<List<DiaryEntry>> ListAsync();
    Task<DiaryEntry?> GetByDateAsync(DateTime date, string language);
    Task<DiaryEntry?> GetByIdAsync(string id);
    Task<DiaryEntry> UpsertAsync(DiaryEntry entry);
    Task<DiaryEntry?> SaveFeedbackAsync(string id, string? recommended, string? notes, string? strengths);
}

/// <summary>Minimal pairs as the shared pages use them; the owner is passed. The web answers it with
/// <see cref="SentenceStudio.Repositories.MinimalPairRepository"/>.</summary>
public interface IMinimalPairStore
{
    Task<MinimalPair?> CreatePairAsync(string userId, string wordAId, string wordBId, string? contrastLabel = null);
    Task<List<MinimalPair>> GetUserPairsAsync(string userId);
    Task<MinimalPair?> GetPairByIdAsync(string userId, string pairId);
    Task<bool> DeletePairAsync(string userId, string pairId);
}

/// <summary>Minimal pair practice sessions as the shared pages use them. The web answers it with
/// <see cref="SentenceStudio.Repositories.MinimalPairSessionRepository"/>.</summary>
public interface IMinimalPairSessionStore
{
    Task<MinimalPairSession?> StartSessionAsync(string userId, string mode, int? plannedTrialCount = null);
    Task<MinimalPairAttempt?> RecordAttemptAsync(string userId, string sessionId, string pairId,
        string promptWordId, string selectedWordId, bool isCorrect);
    Task<bool> EndSessionAsync(string userId, string sessionId);
}
