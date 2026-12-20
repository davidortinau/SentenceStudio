using Microsoft.EntityFrameworkCore;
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

/// <summary>
/// Orchestrates the YouTube video import pipeline:
///   fetch transcript → AI cleanup → vocab generation → save LearningResource + VocabWords.
/// Works for both manual single-video imports and channel-polled imports.
/// </summary>
public class VideoImportPipelineService : IVideoImportPipeline
{
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<VideoImportPipelineService> _logger;
    private readonly IYouTubeImportService _youtubeImport;
    private readonly TranscriptFormattingService _formatting;
    private readonly AiService _aiService;
    private readonly IFileSystemService _fileSystem;
    private readonly SyncService? _syncService;

    public VideoImportPipelineService(
        IServiceProvider serviceProvider,
        ILogger<VideoImportPipelineService> logger,
        IYouTubeImportService youtubeImport,
        TranscriptFormattingService formatting,
        AiService aiService,
        IFileSystemService fileSystem,
        SyncService? syncService = null)
    {
        _serviceProvider = serviceProvider;
        _logger = logger;
        _youtubeImport = youtubeImport;
        _formatting = formatting;
        _aiService = aiService;
        _fileSystem = fileSystem;
        _syncService = syncService;
    }

    // ────────────────────────── Queries ──────────────────────────

    public async Task<List<VideoImport>> GetImportHistoryAsync(string userProfileId, int limit = 50)
    {
        if (string.IsNullOrWhiteSpace(userProfileId))
        {
            _logger.LogWarning("GetImportHistoryAsync called without a user profile id");
            return new List<VideoImport>();
        }

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.VideoImports
            .Where(vi => vi.UserProfileId == userProfileId)
            .OrderByDescending(vi => vi.CreatedAt)
            .Take(limit)
            .ToListAsync();
    }

    public async Task<VideoImport?> GetImportByIdAsync(string id, string userProfileId)
    {
        if (string.IsNullOrWhiteSpace(userProfileId))
        {
            _logger.LogWarning("GetImportByIdAsync called without a user profile id");
            return null;
        }

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.VideoImports
            .Include(vi => vi.LearningResource)
            .FirstOrDefaultAsync(vi => vi.Id == id && vi.UserProfileId == userProfileId);
    }

    /// <summary>
    /// The owner's newest import of each of these videos, however old (one query; the source
    /// channel page asked <see cref="ChannelMonitorService.GetVideoImportStatusAsync"/> per video).
    /// A video with no import is left out. Without an owner: nothing.
    /// </summary>
    public async Task<List<VideoImport>> GetLatestImportsForVideosAsync(
        IReadOnlyCollection<string> videoIds, string userProfileId)
    {
        ArgumentNullException.ThrowIfNull(videoIds);
        if (string.IsNullOrWhiteSpace(userProfileId))
        {
            _logger.LogWarning("GetLatestImportsForVideosAsync called without a user profile id");
            return new List<VideoImport>();
        }
        var ids = videoIds.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal).ToArray();
        if (ids.Length == 0)
            return new List<VideoImport>();

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var imports = await db.VideoImports
            .Where(vi => vi.UserProfileId == userProfileId && vi.VideoId != null && ids.Contains(vi.VideoId))
            .ToListAsync();
        return imports
            .GroupBy(vi => vi.VideoId!, StringComparer.Ordinal)
            .Select(group => group.OrderByDescending(vi => vi.CreatedAt).First())
            .ToList();
    }

    /// <summary>
    /// Retry a failed or stuck import by resetting its status and re-running the pipeline.
    /// Accepts Failed imports and any in-progress import older than the stale threshold.
    /// </summary>
    public async Task RetryImportAsync(string importId, string userProfileId)
    {
        if (string.IsNullOrWhiteSpace(userProfileId))
        {
            _logger.LogWarning("RetryImportAsync called without a user profile id");
            return;
        }

        var import = await GetImportByIdAsync(importId, userProfileId);
        if (import == null)
            throw new InvalidOperationException($"Import {importId} not found");

        if (import.Status == VideoImportStatus.Completed)
            throw new InvalidOperationException($"Import {importId} is already completed");

        // Allow retry for Failed, or any in-progress import older than 10 minutes (stuck)
        var isStuck = import.Status != VideoImportStatus.Failed
                   && import.Status != VideoImportStatus.Completed
                   && import.CreatedAt < DateTime.UtcNow.AddMinutes(-10);

        if (import.Status != VideoImportStatus.Failed && !isStuck)
            throw new InvalidOperationException($"Import {importId} is still in progress. Wait or retry after 10 minutes.");

        import.Status = VideoImportStatus.Pending;
        import.ErrorMessage = null;
        import.CompletedAt = null;
        await SaveImportAsync(import);

        await RunPipelineAsync(import);
    }

    /// <summary>
    /// Marks in-progress imports older than the threshold as Failed.
    /// Call on page load or startup to recover from orphaned pipeline tasks.
    /// </summary>
    public async Task<int> CleanupStaleImportsAsync(string userProfileId, TimeSpan? staleThreshold = null)
    {
        if (string.IsNullOrWhiteSpace(userProfileId))
        {
            _logger.LogWarning("CleanupStaleImportsAsync called without a user profile id");
            return 0;
        }

        var threshold = staleThreshold ?? TimeSpan.FromMinutes(10);
        var cutoff = DateTime.UtcNow - threshold;

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var staleImports = await db.VideoImports
            .Where(vi => vi.UserProfileId == userProfileId
                      && vi.Status != VideoImportStatus.Completed
                      && vi.Status != VideoImportStatus.Failed
                      && vi.CreatedAt < cutoff)
            .ToListAsync();

        if (staleImports.Count == 0) return 0;

        foreach (var import in staleImports)
        {
            var previousStatus = import.Status;
            import.Status = VideoImportStatus.Failed;
            import.ErrorMessage = $"Import timed out — stuck in {previousStatus} for over {threshold.TotalMinutes:0} minutes.";
            import.CompletedAt = DateTime.UtcNow;
            _logger.LogWarning("Marking stale import {Id} ({Title}) as failed — was {Status} since {CreatedAt}",
                import.Id, import.VideoTitle, previousStatus, import.CreatedAt);
        }

        await db.SaveChangesAsync();
        return staleImports.Count;
    }

    /// <summary>
    /// Gets the most recent failed import for a video, if any.
    /// </summary>
    public async Task<VideoImport?> GetFailedImportForVideoAsync(string videoId, string userProfileId)
    {
        if (string.IsNullOrWhiteSpace(userProfileId))
        {
            _logger.LogWarning("GetFailedImportForVideoAsync called without a user profile id");
            return null;
        }

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.VideoImports
            .Where(vi => vi.VideoId == videoId
                      && vi.UserProfileId == userProfileId
                      && vi.Status == VideoImportStatus.Failed)
            .OrderByDescending(vi => vi.CreatedAt)
            .FirstOrDefaultAsync();
    }

    // ────────────────────────── Pipeline ──────────────────────────

    /// <summary>
    /// Kick off a manual single-video import from a pasted URL.
    /// Creates the VideoImport record and runs the pipeline.
    /// </summary>
    public async Task<VideoImport> ImportFromUrlAsync(string videoUrl, string userProfileId, string? language = null)
    {
        if (string.IsNullOrWhiteSpace(userProfileId))
        {
            _logger.LogWarning("ImportFromUrlAsync called without a user profile id");
            throw new ArgumentException("A user profile id is required to import a video.", nameof(userProfileId));
        }

        var import = new VideoImport
        {
            UserProfileId = userProfileId,
            VideoUrl = videoUrl,
            Language = language ?? "Korean",
            CreatedAt = DateTime.UtcNow
        };

        // Persist the pending import
        using (var scope = _serviceProvider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.VideoImports.Add(import);
            await db.SaveChangesAsync();
        }

        // Run the pipeline (updates status in-place)
        await RunPipelineAsync(import);
        return import;
    }

    /// <summary>
    /// Run the full pipeline for an existing VideoImport record.
    /// Each stage updates status so callers can poll for progress.
    /// </summary>
    public async Task RunPipelineAsync(VideoImport import)
    {
        if (string.IsNullOrWhiteSpace(import.UserProfileId))
        {
            _logger.LogWarning("RunPipelineAsync called without a user profile id for import {ImportId}", import.Id);
            throw new ArgumentException("A user profile id is required to run an import.", nameof(import));
        }

        try
        {
            // ── Stage 1: Fetch metadata + transcript ──
            await UpdateStatusAsync(import, VideoImportStatus.FetchingTranscript);

            var metadata = await _youtubeImport.GetVideoMetadataAsync(import.VideoUrl!);
            import.VideoId = metadata.Id.Value;
            import.VideoTitle = metadata.Title;

            var tracks = await _youtubeImport.GetAvailableTranscriptsAsync(import.VideoUrl!);
            var targetTrack = PickBestTrack(tracks, import.Language);

            if (targetTrack == null)
            {
                await FailImportAsync(import, $"No {import.Language} transcript available for this video.");
                return;
            }

            var rawTranscript = await _youtubeImport.DownloadTranscriptTextAsync(targetTrack);
            import.RawTranscript = rawTranscript;
            await SaveImportAsync(import);

            // Guard: skip videos with trivially short transcripts (e.g. Shorts with <100 chars)
            const int MinTranscriptLength = 100;
            if (rawTranscript.Length < MinTranscriptLength)
            {
                await FailImportAsync(import,
                    $"Transcript too short ({rawTranscript.Length} chars). Minimum is {MinTranscriptLength} — this may be a YouTube Short.");
                return;
            }

            // ── Stage 2: Clean transcript ──
            await UpdateStatusAsync(import, VideoImportStatus.CleaningTranscript);

            var cleaned = _formatting.SmartCleanup(rawTranscript, import.Language);
            cleaned = await _formatting.PolishWithAiAsync(cleaned, import.Language);
            import.CleanedTranscript = cleaned;
            await SaveImportAsync(import);

            // ── Stage 3: Generate vocabulary ──
            await UpdateStatusAsync(import, VideoImportStatus.GeneratingVocabulary);

            var vocabItems = await ExtractVocabularyAsync(cleaned, import.Language!, import.UserProfileId);

            // ── Stage 4: Save LearningResource + VocabWords ──
            await UpdateStatusAsync(import, VideoImportStatus.SavingResource);

            var resourceId = await CreateLearningResourceAsync(import, vocabItems);
            import.LearningResourceId = resourceId;

            // ── Done ──
            import.Status = VideoImportStatus.Completed;
            import.CompletedAt = DateTime.UtcNow;
            await SaveImportAsync(import);

            _logger.LogInformation(
                "Import completed: {Title} → {WordCount} vocab words",
                import.VideoTitle, vocabItems.Count);
        }
        catch (OperationCanceledException)
        {
            _logger.LogInformation("Import {ImportId} was cancelled", import.Id);
            await FailImportAsync(import, "Import was cancelled.");
            throw;
        }
        catch (VideoImportException ex)
        {
            _logger.LogWarning(ex,
                "Import {ImportId} failed [{ErrorCode}]: {UserMessage}",
                import.Id, ex.ErrorCode, ex.Message);
            await FailImportAsync(import, ex.Message);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Pipeline failed for import {ImportId} with unclassified error", import.Id);
            await FailImportAsync(import, "An unexpected error occurred during import.");
        }
    }

    // ────────────────────── Internal Helpers ──────────────────────

    private TranscriptTrack? PickBestTrack(List<TranscriptTrack> tracks, string? language)
    {
        if (tracks.Count == 0) return null;

        var lang = language?.ToLowerInvariant() ?? "korean";

        // Prefer manual (non-auto) track in target language
        var manual = tracks.FirstOrDefault(t =>
            !t.IsAutoGenerated &&
            (t.LanguageName.Contains(lang, StringComparison.OrdinalIgnoreCase) ||
             t.LanguageCode.StartsWith(GetLangCode(lang), StringComparison.OrdinalIgnoreCase)));

        if (manual != null) return manual;

        // Fall back to auto-generated in target language
        var auto = tracks.FirstOrDefault(t =>
            t.LanguageName.Contains(lang, StringComparison.OrdinalIgnoreCase) ||
            t.LanguageCode.StartsWith(GetLangCode(lang), StringComparison.OrdinalIgnoreCase));

        return auto;
    }

    private static string GetLangCode(string language) => language.ToLowerInvariant() switch
    {
        "korean" => "ko",
        "english" => "en",
        "japanese" => "ja",
        "spanish" => "es",
        "chinese" => "zh",
        "french" => "fr",
        "german" => "de",
        _ => language[..2]
    };

    /// <summary>
    /// Uses AI to extract vocabulary pairs from a transcript.
    /// </summary>
    private async Task<List<ExtractedVocabularyForImport>> ExtractVocabularyAsync(
        string transcript, string language, string userProfileId)
    {
        string nativeLanguage = "English";
        string targetLanguage = language;

        using (var scope = _serviceProvider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var userProfile = await db.UserProfiles
                .FirstOrDefaultAsync(profile => profile.Id == userProfileId);
            if (userProfile != null)
            {
                nativeLanguage = userProfile.NativeLanguage ?? nativeLanguage;
            }
            else
                _logger.LogWarning("Profile {UserProfileId} not found during video vocabulary extraction; using default native language", userProfileId);
        }

        // Load and render the ExtractVocabularyFromTranscript Scriban template
        var prompt = string.Empty;
        using Stream templateStream = await _fileSystem.OpenAppPackageFileAsync("ExtractVocabularyFromTranscript.scriban-txt");
        using (StreamReader reader = new StreamReader(templateStream))
        {
            var template = Template.Parse(await reader.ReadToEndAsync());
            prompt = await template.RenderPromptAsync(new PromptModel
            {
                ["native_language"] = nativeLanguage,
                ["target_language"] = targetLanguage,
                ["video_title"] = (string?)null,      // Could be passed from import if needed
                ["channel_name"] = (string?)null,     // Could be passed from import if needed
                ["transcript"] = transcript,
                ["existing_terms"] = new List<string>(), // Empty for now - could filter known words
                ["max_words"] = 30,                    // Default extraction limit
                ["proficiency_level"] = (string?)null  // Optional TOPIK filter
            });
        }

        var result = await _aiService.SendPrompt<VocabularyExtractionResponse>(prompt);

        if (result?.Vocabulary == null || !result.Vocabulary.Any())
        {
            _logger.LogWarning("AI returned no vocabulary items");
            return new List<ExtractedVocabularyForImport>();
        }

        // Convert extracted items to VocabularyWord while preserving source sentence metadata.
        return result.Vocabulary
            .Select(item => new ExtractedVocabularyForImport(item.ToVocabularyWord(targetLanguage), item))
            .ToList();
    }

    /// <summary>
    /// Creates a LearningResource from the import and links vocabulary.
    /// </summary>
    /// <remarks>
    /// Runs in the API and Workers on PostgreSQL, whose retrying execution strategy refuses a
    /// transaction the code begins itself, so every server-side video import failed here (B76).
    /// The unit runs through <see cref="RetryableTransaction"/>: the resource id is chosen once,
    /// so a retry rebuilds the same resource and a commit whose acknowledgement was lost is
    /// recognized by it instead of saved twice.
    /// </remarks>
    internal async Task<string> CreateLearningResourceAsync(
        VideoImport import, List<ExtractedVocabularyForImport> vocabItems, CancellationToken cancellationToken = default)
    {
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var exampleSentenceRepository = scope.ServiceProvider.GetRequiredService<ExampleSentenceRepository>();
        var resourceId = Guid.NewGuid().ToString();

        return await RetryableTransaction.ExecuteAsync(db, async ct =>
        {
            var resource = new LearningResource
            {
                Id = resourceId,
                Title = import.VideoTitle,
                Description = $"Imported from YouTube: {import.VideoUrl}",
                MediaType = "Video",
                MediaUrl = import.VideoUrl,
                Transcript = import.CleanedTranscript,
                Language = import.Language,
                UserProfileId = import.UserProfileId,
                Tags = "youtube,video,import",
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };

            db.LearningResources.Add(resource);

            // Save or match vocab words and create mappings
            var mappedItems = new List<(VocabularyWord Word, ExtractedVocabularyItem Item)>();
            var batchWordsByTargetTerm = new Dictionary<string, VocabularyWord>(StringComparer.OrdinalIgnoreCase);
            var mappedWordIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var vocabItem in vocabItems)
            {
                var word = vocabItem.Word;
                var targetTerm = word.TargetLanguageTerm?.Trim();
                if (string.IsNullOrWhiteSpace(targetTerm))
                    continue;

                // Check for existing word with same target term
                var existing = batchWordsByTargetTerm.TryGetValue(targetTerm, out var batchWord)
                    ? batchWord
                    : await (
                        from mapping in db.ResourceVocabularyMappings
                        join existingResource in db.LearningResources on mapping.ResourceId equals existingResource.Id
                        join existingWord in db.VocabularyWords on mapping.VocabularyWordId equals existingWord.Id
                        where existingResource.UserProfileId == import.UserProfileId
                            // Reuse only the learner's own word (the one ownership rule).
                            && existingWord.UserProfileId == import.UserProfileId
                            && existingWord.TargetLanguageTerm == targetTerm
                        select existingWord)
                        .FirstOrDefaultAsync(ct);

                var wordId = existing?.Id ?? word.Id;
                if (existing == null)
                {
                    // The extracted word outlives an attempt: a rolled-back attempt's fix-up linked
                    // it to that attempt's resource, links and examples, and adding it again
                    // would bring them back.
                    word.LearningResources.Clear();
                    word.ResourceMappings.Clear();
                    word.ExampleSentences.Clear();
                    word.UserProfileId = import.UserProfileId;
                    word.TargetLanguageTerm = targetTerm;
                    word.Language = import.Language;
                    word.CreatedAt = DateTime.UtcNow;
                    word.UpdatedAt = DateTime.UtcNow;
                    db.VocabularyWords.Add(word);
                    wordId = word.Id;
                    batchWordsByTargetTerm[targetTerm] = word;
                }

                if (mappedWordIds.Add(wordId))
                {
                    db.ResourceVocabularyMappings.Add(new ResourceVocabularyMapping
                    {
                        Id = Guid.NewGuid().ToString(),
                        ResourceId = resource.Id,
                        VocabularyWordId = wordId
                    });
                }

                mappedItems.Add((existing ?? word, vocabItem.Item));
            }

            await db.SaveChangesAsync(ct);
            var mappedExampleWordIds = mappedItems
                .Select(mapped => mapped.Word.Id)
                .Distinct(StringComparer.Ordinal)
                .ToList();
            var existingExamplesByWordId = await db.ExampleSentences
                .Where(example => mappedExampleWordIds.Contains(example.VocabularyWordId))
                .ToListAsync(ct);
            var existingExamplesLookup = existingExamplesByWordId
                .GroupBy(example => example.VocabularyWordId)
                .ToDictionary(group => group.Key, group => (IReadOnlyCollection<ExampleSentence>)group.ToList());

            // The same rule as Import Content (ImportExampleSentencePolicy, with the transcript as
            // the source text): a kept example is a quiz hint, so it must be a target-language
            // sentence from the transcript that does not carry the word's meaning.
            var examples = mappedItems
                .Where(mapped => ImportExampleSentencePolicy.KeepsSentence(
                    mapped.Item.ExampleSentence, mapped.Item.ExampleSentenceTranslation,
                    import.CleanedTranscript,
                    [mapped.Item.TargetLanguageTerm, mapped.Word.TargetLanguageTerm, mapped.Word.Lemma],
                    [mapped.Item.NativeLanguageTerm, mapped.Word.NativeLanguageTerm]))
                .Select(mapped => new ExampleSentenceRepository.ReadingExample(
                    mapped.Word, mapped.Item.ExampleSentence!, mapped.Item.ExampleSentenceTranslation,
                    RequireTermInSentence: ImportExampleSentencePolicy.RequiresTerm(
                        mapped.Word.Language ?? import.Language, termEditedInReview: false)))
                .ToList();
            await exampleSentenceRepository.CreateFromReadingIfNewAsync(
                examples, resource.Id, existingExamplesLookup,
                status: ExampleSentenceStatus.Curated, ct: ct);

            return resource.Id;
        },
        verifySucceeded: ct => db.LearningResources.AsNoTracking().AnyAsync(r => r.Id == resourceId, ct),
        cancellationToken);
    }

    private async Task UpdateStatusAsync(VideoImport import, VideoImportStatus status)
    {
        import.Status = status;
        await SaveImportAsync(import);
        _logger.LogDebug("Import {Id} → {Status}", import.Id, status);
    }

    private async Task FailImportAsync(VideoImport import, string errorMessage)
    {
        import.Status = VideoImportStatus.Failed;
        import.ErrorMessage = errorMessage;
        import.CompletedAt = DateTime.UtcNow;
        await SaveImportAsync(import);
        _logger.LogWarning("Import {Id} failed: {Error}", import.Id, errorMessage);
    }

    private async Task SaveImportAsync(VideoImport import)
    {
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        
        var exists = await db.VideoImports.AnyAsync(v => v.Id == import.Id && v.UserProfileId == import.UserProfileId);
        if (exists)
            db.VideoImports.Update(import);
        else
            db.VideoImports.Add(import);
        
        await db.SaveChangesAsync();

        _syncService?.TriggerSyncAsync().ConfigureAwait(false);
    }

    internal sealed record ExtractedVocabularyForImport(VocabularyWord Word, ExtractedVocabularyItem Item);
}
