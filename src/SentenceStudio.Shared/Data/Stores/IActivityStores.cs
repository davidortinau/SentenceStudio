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
