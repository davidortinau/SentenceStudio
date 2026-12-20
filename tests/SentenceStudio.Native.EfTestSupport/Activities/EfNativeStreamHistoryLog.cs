using SentenceStudio.Data;
using SentenceStudio.Shared.Models;
namespace SentenceStudio.Native;

/// <summary>The EF build's history log, over <see cref="StreamHistoryRepository"/>.</summary>
public sealed class EfNativeStreamHistoryLog(StreamHistoryRepository repository) : INativeStreamHistoryLog
{
    public Task<StreamHistory?> GetByPhraseAndVoiceAsync(string phrase, string voiceId) =>
        repository.GetStreamHistoryByPhraseAndVoiceAsync(phrase, voiceId);

    public Task<List<StreamHistory>> GetAllAsync() => repository.GetAllStreamHistoryAsync();

    public Task<int> DeleteAsync(StreamHistory row) => repository.DeleteStreamHistoryAsync(row);
}
