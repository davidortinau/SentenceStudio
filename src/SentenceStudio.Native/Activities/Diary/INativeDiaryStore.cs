using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native;

/// <summary>
/// Owner-bound diary reads and writes. Every call takes the owner, refuses an empty one and a row
/// of another owner. <see cref="NativeDiaryStore"/> is the EF build's; the device build's is in
/// plain SQL on the owner's device database.
/// </summary>
public interface INativeDiaryStore
{
    Task<List<DiaryEntry>> ListAsync(string owner, CancellationToken cancellationToken);

    Task<DiaryEntry?> GetByDateAsync(string owner, DateTime date, string language,
        CancellationToken cancellationToken);

    Task<DiaryEntry?> GetByIdAsync(string owner, string id, CancellationToken cancellationToken);

    /// <summary>Saves the entry for its day and language; returns a detached copy of the saved row.</summary>
    Task<DiaryEntry> UpsertAsync(string owner, DiaryEntry entry, CancellationToken cancellationToken);

    Task<DiaryEntry?> SaveFeedbackAsync(string owner, string id, string? recommended, string? notes,
        string? strengths, CancellationToken cancellationToken);
}
