using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Scriban;
using SentenceStudio.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Shared.Models;
namespace SentenceStudio.Services;

/// <summary>
/// Minimal interface over <see cref="VideoImportPipelineService"/> so the shared-ingest
/// processor (and its unit tests) can depend on an abstraction rather than the concrete class.
/// </summary>
public interface IVideoImportPipeline
{
    /// <summary>
    /// Kicks off the full YouTube import pipeline (fetch transcript, AI cleanup, vocab
    /// generation, persist LearningResource + vocab).  Long-running — call from a
    /// detached <c>Task.Run</c> when invoked from the shared-ingest drain.
    /// </summary>
    Task<SentenceStudio.Shared.Models.VideoImport> ImportFromUrlAsync(
        string videoUrl, string userProfileId, string? language = null);

    /// <summary>The learner's imports, newest first.</summary>
    Task<List<SentenceStudio.Shared.Models.VideoImport>> GetImportHistoryAsync(string userProfileId, int limit = 50);

    Task RetryImportAsync(string importId, string userProfileId);

    /// <summary>Marks the learner's imports stuck in progress as failed; how many.</summary>
    Task<int> CleanupStaleImportsAsync(string userProfileId, TimeSpan? staleThreshold = null);

    /// <summary>The learner's newest import of the video when it failed; null otherwise.</summary>
    Task<SentenceStudio.Shared.Models.VideoImport?> GetFailedImportForVideoAsync(string videoId, string userProfileId);

    /// <summary>Runs the import of a video the page described (a channel's video).</summary>
    Task RunPipelineAsync(SentenceStudio.Shared.Models.VideoImport import);
}
