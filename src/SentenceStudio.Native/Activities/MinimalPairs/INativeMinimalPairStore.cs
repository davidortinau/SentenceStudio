using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native;

/// <summary>
/// Owner-bound Minimal Pairs reads and writes. Every call takes the owner, refuses an empty one
/// and never touches another owner's rows. <see cref="NativeMinimalPairStore"/> is the EF build's;
/// the device build's is in plain SQL on the owner's device database.
/// </summary>
public interface INativeMinimalPairStore
{
    /// <summary>The owner's vocabulary in their target language, ordered by target term.</summary>
    Task<List<VocabularyWord>> ListWordsAsync(string owner, CancellationToken cancellationToken);

    /// <summary>The owner's pairs of their target language, oldest first, with both words.</summary>
    Task<List<MinimalPair>> ListPairsAsync(string owner, CancellationToken cancellationToken);

    /// <summary>The owner's pairs among <paramref name="ids"/>, in that order; unknown ids are skipped.</summary>
    Task<List<MinimalPair>> GetPairsAsync(string owner, IReadOnlyCollection<string> ids,
        CancellationToken cancellationToken);

    /// <summary>Normalizes A &lt; B; null for a duplicate, the same word twice, or a word that is not the owner's.</summary>
    Task<MinimalPair?> CreatePairAsync(string owner, string wordAId, string wordBId, string? contrastLabel,
        CancellationToken cancellationToken);

    Task<bool> DeletePairAsync(string owner, string pairId, CancellationToken cancellationToken);

    Task<MinimalPairSession> StartSessionAsync(string owner, string mode, int? plannedTrials,
        CancellationToken cancellationToken);

    /// <summary>The next attempt of the session; null unless the session and pair are the owner's and both words belong to the pair.</summary>
    Task<MinimalPairAttempt?> RecordAttemptAsync(string owner, string sessionId, string pairId,
        string promptWordId, string selectedWordId, bool isCorrect, CancellationToken cancellationToken);

    Task<bool> EndSessionAsync(string owner, string sessionId, CancellationToken cancellationToken);
}
