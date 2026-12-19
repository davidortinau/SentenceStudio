using SentenceStudio.Data;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native;

/// <summary>
/// The active learner's spoken-phrase history as How Do You Say lists and prunes it: the cached
/// phrase for a voice, every row newest first, and a delete. Saving a phrase is the speech path's
/// (<c>IStreamHistoryStore</c>). Reads and deletes touch only the active owner's rows.
/// </summary>
public interface INativeStreamHistoryLog
{
    Task<StreamHistory?> GetByPhraseAndVoiceAsync(string phrase, string voiceId);

    /// <summary>The active owner's rows, newest first.</summary>
    Task<List<StreamHistory>> GetAllAsync();

    /// <summary>1 when the active owner's row was deleted; 0 when refused; -1 on a database failure.</summary>
    Task<int> DeleteAsync(StreamHistory row);
}

/// <summary>The EF build's history log, over <see cref="StreamHistoryRepository"/>.</summary>
public sealed class EfNativeStreamHistoryLog(StreamHistoryRepository repository) : INativeStreamHistoryLog
{
    public Task<StreamHistory?> GetByPhraseAndVoiceAsync(string phrase, string voiceId) =>
        repository.GetStreamHistoryByPhraseAndVoiceAsync(phrase, voiceId);

    public Task<List<StreamHistory>> GetAllAsync() => repository.GetAllStreamHistoryAsync();

    public Task<int> DeleteAsync(StreamHistory row) => repository.DeleteStreamHistoryAsync(row);
}
