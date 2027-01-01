using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Services;

/// <summary><see cref="IContentImportCommitter"/> on the EF database.</summary>
public sealed class EfContentImportCommitter(
    IServiceProvider serviceProvider, ILogger<EfContentImportCommitter> logger,
    SentenceStudio.Abstractions.IPreferencesService? preferences = null) : IContentImportCommitter
{
    private readonly IServiceProvider _serviceProvider = serviceProvider;
    private readonly ILogger _logger = logger;

    private string ActiveUserId => preferences?.Get("active_profile_id", string.Empty) ?? string.Empty;

    private static string NormalizeTargetTerm(string? term) => VocabularyDuplicatePolicy.NormalizeTargetTerm(term);

    public async Task EnrichPreviewWithDuplicateInfoAsync(ContentImportPreview preview, CancellationToken ct = default)
    {
        if (preview == null) throw new ArgumentNullException(nameof(preview));
        if (preview.Rows.Count == 0) return;

        // Collect all non-empty, normalized target terms from the preview in one pass
        var termsByRow = new List<(ImportRow Row, string NormalizedTerm)>();
        var uniqueTerms = new HashSet<string>(StringComparer.Ordinal);

        foreach (var row in preview.Rows)
        {
            var normalized = NormalizeTargetTerm(row.TargetLanguageTerm);
            if (string.IsNullOrEmpty(normalized)) continue;

            termsByRow.Add((row, normalized));
            uniqueTerms.Add(normalized);
        }

        if (uniqueTerms.Count == 0) return;

        var userId = ActiveUserId;
        if (string.IsNullOrEmpty(userId))
        {
            _logger.LogWarning("Duplicate enrichment called without an active user — leaving rows unmarked to prevent cross-tenant lookup.");
            return;
        }

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var existingWords = await (
                from mapping in db.ResourceVocabularyMappings.AsNoTracking()
                join resource in db.LearningResources.AsNoTracking() on mapping.ResourceId equals resource.Id
                join word in db.VocabularyWords.AsNoTracking() on mapping.VocabularyWordId equals word.Id
                // Only the learner's own words (the one ownership rule).
                where resource.UserProfileId == userId && word.UserProfileId == userId
                select word)
            .Distinct()
            .ToListAsync(ct);

        var existingTermSet = new HashSet<string>(
            existingWords
                .Select(word => NormalizeTargetTerm(word.TargetLanguageTerm))
                .Where(term => uniqueTerms.Contains(term)),
            StringComparer.Ordinal);

        _logger.LogDebug("Duplicate enrichment: {PreviewTerms} unique terms, {ExistingMatches} existing in DB",
            uniqueTerms.Count, existingTermSet.Count);

        // Also detect intra-batch duplicates (same term appears multiple times in the preview)
        var seenInBatch = new HashSet<string>(StringComparer.Ordinal);

        foreach (var (row, normalizedTerm) in termsByRow)
        {
            if (existingTermSet.Contains(normalizedTerm))
            {
                row.IsDuplicate = true;
                row.DuplicateReason = "AlreadyInVocabulary";
            }
            else if (!seenInBatch.Add(normalizedTerm))
            {
                // Second+ occurrence of the same term within this preview batch
                row.IsDuplicate = true;
                row.DuplicateReason = "DuplicateWithinBatch";
            }
            else
            {
                row.IsDuplicate = false;
                row.DuplicateReason = null;
            }
        }
    }

    public async Task<ContentImportResult> CommitImportAsync(ContentImportCommit commit, CancellationToken ct = default)
    {
        if (commit == null)
            throw new ArgumentNullException(nameof(commit));
        if (commit.Preview == null)
            throw new ArgumentNullException(nameof(commit.Preview));
        if (commit.Target == null)
            throw new ArgumentNullException(nameof(commit.Target));

        ct.ThrowIfCancellationRequested();

        // Validate harvest checkboxes — at least one must be true
        if (!commit.HarvestTranscript && !commit.HarvestPhrases && !commit.HarvestWords && !commit.HarvestSentences)
        {
            throw new ArgumentException("At least one harvest option must be selected (Transcript, Sentences, Phrases, or Words).", nameof(commit));
        }

        // BUG-2 fix: If the UI didn't set TranscriptText explicitly, fall back to
        // the SourceText that round-tripped through the preview.
        var transcriptText = !string.IsNullOrEmpty(commit.TranscriptText)
            ? commit.TranscriptText
            : commit.Preview?.SourceText;

        // BUG-1 fix: Resolve the active user so imported resources are scoped correctly.
        // Matches the pattern in LearningResourceRepository.SaveAsync (ActiveUserId from prefs).
        var userId = ActiveUserId;
        if (string.IsNullOrEmpty(userId))
        {
            _logger.LogWarning("CommitImportAsync called without an active user — refusing import to prevent orphaned or cross-tenant data changes.");
            throw new InvalidOperationException("Cannot import content without an active user profile.");
        }

        // Chosen once, outside the retried unit (B76): every attempt builds the same resource and
        // links, so a commit whose acknowledgement was lost is recognized by them (verifySucceeded
        // below) instead of being written a second time.
        var newResourceId = Guid.NewGuid().ToString();
        var selectedRows = commit.Preview.Rows.Where(r => r.IsSelected && r.Status != RowStatus.Error).ToList();
        var mappingIds = selectedRows.Select(_ => Guid.NewGuid().ToString()).ToArray();

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var exampleSentenceRepository = scope.ServiceProvider.GetRequiredService<ExampleSentenceRepository>();
        ContentImportResult result;
        try
        {
            // The transaction belongs to the execution strategy: the Aspire Npgsql registration
            // (web, API) installs NpgsqlRetryingExecutionStrategy, which refuses one the code
            // begins itself, so on PostgreSQL every import failed at BeginTransactionAsync (B75).
            // Each attempt starts from the database and from empty results.
            result = await RetryableTransaction.ExecuteAsync(db, async token =>
            {
                var warnings = new List<string>(commit.Preview.Warnings);
                var items = new List<ContentImportItemResult>();
                int createdCount = 0;
                int skippedCount = 0;
                int updatedCount = 0;
                int failedCount = 0;

                // Step 1: Get or create the target resource
                LearningResource targetResource;

                if (commit.Target.Mode == ImportTargetMode.Existing)
                {
                    if (string.IsNullOrEmpty(commit.Target.ExistingResourceId))
                        throw new ArgumentException("ExistingResourceId is required when Mode is Existing.", nameof(commit.Target));

                    targetResource = await db.LearningResources
                        .Include(r => r.VocabularyMappings)
                        .FirstOrDefaultAsync(r => r.Id == commit.Target.ExistingResourceId && r.UserProfileId == userId, token);

                    if (targetResource == null)
                        throw new InvalidOperationException($"Resource with ID {commit.Target.ExistingResourceId} was not found for the active user.");

                    // If transcript harvest requested, store/overwrite transcript on existing resource
                    if (commit.HarvestTranscript && !string.IsNullOrEmpty(transcriptText))
                    {
                        targetResource.Transcript = transcriptText;
                        // Written only while nothing is chosen, so a choice another device just made stands.
                        if (WordSources.KeptAsTranscript(targetResource.SourceKind, targetResource.MediaType) is { } source)
                            await db.LearningResources.Where(r => r.Id == targetResource.Id && r.SourceKind == null)
                                .ExecuteUpdateAsync(set => set.SetProperty(r => r.SourceKind, source), token);
                        targetResource.MediaType = "Transcript";
                    }

                    _logger.LogInformation("Appending vocabulary to existing resource: {ResourceId} ({Title})",
                        targetResource.Id, targetResource.Title);
                }
                else // ImportTargetMode.New
                {
                    if (string.IsNullOrEmpty(commit.Target.NewResourceTitle))
                        throw new ArgumentException("NewResourceTitle is required when Mode is New.", nameof(commit.Target));

                    // Determine MediaType based on harvest checkboxes
                    var mediaType = commit.HarvestTranscript ? "Transcript" : "Vocabulary List";

                    targetResource = new LearningResource
                    {
                        Id = newResourceId,
                        Title = commit.Target.NewResourceTitle,
                        Description = commit.Target.NewResourceDescription ?? string.Empty,
                        MediaType = mediaType,
                        Transcript = commit.HarvestTranscript ? transcriptText : null,
                        Language = commit.Target.TargetLanguage,
                        Tags = "imported",
                        IsSmartResource = false,
                        UserProfileId = userId,
                        CreatedAt = DateTime.UtcNow,
                        UpdatedAt = DateTime.UtcNow,
                        VocabularyMappings = new List<ResourceVocabularyMapping>()
                    };

                    db.LearningResources.Add(targetResource);
                    // ID is set via Guid.NewGuid().ToString() above — no DB save needed yet.
                    // EF will persist the resource + vocab + mappings atomically at line 1631.

                    _logger.LogInformation("Created new resource: {ResourceId} ({Title})", targetResource.Id, targetResource.Title);
                }

                var effectiveTargetLanguage = string.IsNullOrWhiteSpace(targetResource.Language)
                    ? commit.Target.TargetLanguage
                    : targetResource.Language;

                // Step 2: Get existing mappings for this resource to prevent duplicates
                var existingMappingWordIds = new HashSet<string>(
                    targetResource.VocabularyMappings.Select(m => m.VocabularyWordId),
                    StringComparer.Ordinal);

                var existingUserWords = string.IsNullOrEmpty(userId)
                    ? new List<VocabularyWord>()
                    : await (
                        from mapping in db.ResourceVocabularyMappings
                        join resource in db.LearningResources on mapping.ResourceId equals resource.Id
                        join word in db.VocabularyWords on mapping.VocabularyWordId equals word.Id
                        // Reuse only the learner's own words (the one ownership rule); any other
                        // term becomes a new word recorded to them.
                        where resource.UserProfileId == userId && word.UserProfileId == userId
                        select word)
                        .Distinct()
                        .ToListAsync(token);
                var existingUserWordIds = existingUserWords.Select(word => word.Id).ToList();
                var sharedUserWordIds = existingUserWordIds.Count == 0
                    ? new HashSet<string>(StringComparer.Ordinal)
                    : new HashSet<string>(
                        await (
                            from mapping in db.ResourceVocabularyMappings
                            join resource in db.LearningResources on mapping.ResourceId equals resource.Id
                            where existingUserWordIds.Contains(mapping.VocabularyWordId) && resource.UserProfileId != userId
                            select mapping.VocabularyWordId)
                        .Distinct()
                        .ToListAsync(token),
                        StringComparer.Ordinal);
                var phraseLinkedExistingWordIds = new HashSet<string>(StringComparer.Ordinal);
                if (existingUserWordIds.Count > 0)
                {
                    var otherUserProgressWordIds = await db.VocabularyProgresses
                        .Where(p => existingUserWordIds.Contains(p.VocabularyWordId) && p.UserId != userId)
                        .Select(p => p.VocabularyWordId)
                        .Distinct()
                        .ToListAsync(token);
                    sharedUserWordIds.UnionWith(otherUserProgressWordIds);

                    var otherUserPairWords = await db.MinimalPairs
                        .Where(p => p.UserId != userId && (existingUserWordIds.Contains(p.VocabularyWordAId) || existingUserWordIds.Contains(p.VocabularyWordBId)))
                        .Select(p => new { p.VocabularyWordAId, p.VocabularyWordBId })
                        .ToListAsync(token);
                    foreach (var pair in otherUserPairWords)
                    {
                        if (existingUserWordIds.Contains(pair.VocabularyWordAId))
                            sharedUserWordIds.Add(pair.VocabularyWordAId);
                        if (existingUserWordIds.Contains(pair.VocabularyWordBId))
                            sharedUserWordIds.Add(pair.VocabularyWordBId);
                    }

                    var otherUserAttemptWords = await db.MinimalPairAttempts
                        .Where(a => a.UserId != userId && (existingUserWordIds.Contains(a.PromptWordId) || existingUserWordIds.Contains(a.SelectedWordId)))
                        .Select(a => new { a.PromptWordId, a.SelectedWordId })
                        .ToListAsync(token);
                    foreach (var attempt in otherUserAttemptWords)
                    {
                        if (existingUserWordIds.Contains(attempt.PromptWordId))
                            sharedUserWordIds.Add(attempt.PromptWordId);
                        if (existingUserWordIds.Contains(attempt.SelectedWordId))
                            sharedUserWordIds.Add(attempt.SelectedWordId);
                    }

                    var phraseConstituentWords = await db.PhraseConstituents
                        .Where(pc => existingUserWordIds.Contains(pc.PhraseWordId) || (pc.ConstituentWordId != null && existingUserWordIds.Contains(pc.ConstituentWordId)))
                        .Select(pc => new { pc.PhraseWordId, pc.ConstituentWordId })
                        .ToListAsync(token);
                    foreach (var phraseConstituent in phraseConstituentWords)
                    {
                        if (existingUserWordIds.Contains(phraseConstituent.PhraseWordId))
                            phraseLinkedExistingWordIds.Add(phraseConstituent.PhraseWordId);
                        if (phraseConstituent.ConstituentWordId != null && existingUserWordIds.Contains(phraseConstituent.ConstituentWordId))
                            phraseLinkedExistingWordIds.Add(phraseConstituent.ConstituentWordId);
                    }

                    var exampleReferences = await db.ExampleSentences
                        .Where(example => existingUserWordIds.Contains(example.VocabularyWordId))
                        .Select(example => new { example.VocabularyWordId, example.LearningResourceId })
                        .ToListAsync(token);
                    var exampleResourceIds = exampleReferences
                        .Select(example => example.LearningResourceId)
                        .Where(id => id != null)
                        .Distinct(StringComparer.Ordinal)
                        .ToList();
                    var exampleResourceOwners = exampleResourceIds.Count == 0
                        ? new Dictionary<string, string?>(StringComparer.Ordinal)
                        : await db.LearningResources
                            .Where(resource => exampleResourceIds.Contains(resource.Id))
                            .ToDictionaryAsync(resource => resource.Id, resource => resource.UserProfileId, StringComparer.Ordinal, token);
                    foreach (var example in exampleReferences)
                    {
                        if (example.LearningResourceId == null ||
                            !exampleResourceOwners.TryGetValue(example.LearningResourceId, out var ownerId) ||
                            ownerId != userId)
                        {
                            sharedUserWordIds.Add(example.VocabularyWordId);
                        }
                    }
                }
                var existingUserWordsByImportKey = existingUserWords
                    .GroupBy(word => ContentImportService.BuildImportDedupKey(word.TargetLanguageTerm, word.Language, word.LexicalUnitType), StringComparer.Ordinal)
                    .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);

                // In-batch dedup cache: tracks words created/reused during THIS commit so that
                // subsequent rows with the same duplicate-policy target key reuse the same VocabularyWord
                // instead of querying the DB (which can't see tracked-but-unsaved entities) and
                // accidentally creating duplicates within a single import. Honors DedupMode:
                // ImportAll bypasses this cache so it can intentionally create duplicates.
                var batchWordsByImportKey = new Dictionary<string, VocabularyWord>(StringComparer.Ordinal);
                var copiedWordIds = new List<string>();
                var pendingExampleRows = new List<(VocabularyWord Word, ImportRow Row)>();

                // Step 3: Process selected rows with dedup logic
                // CRITICAL: Follow the SaveResourceAsync transaction pattern from LearningResourceRepository
                // - Detach nav props
                // - Dedup check (shared duplicate policy, active-user scoped)
                // - Save words first
                // - Create mappings
                // - Single SaveChanges

                for (var rowIndex = 0; rowIndex < selectedRows.Count; rowIndex++)
                {
                    var row = selectedRows[rowIndex];
                    token.ThrowIfCancellationRequested();

                    if (string.IsNullOrEmpty(row.TargetLanguageTerm))
                    {
                        failedCount++;
                        var reason = "Target language term is empty";
                        warnings.Add($"Row {row.RowNumber}: {reason}.");
                        items.Add(new ContentImportItemResult
                        {
                            VocabularyWordId = null,
                            Lemma = string.Empty,
                            NativeLanguageTerm = row.NativeLanguageTerm ?? string.Empty,
                            Type = row.LexicalUnitType,
                            Status = ImportItemStatus.Failed,
                            Reason = reason
                        });
                        _logger.LogError("Import row failed for lemma {Lemma} (type {Type}): {Reason}",
                            string.Empty, row.LexicalUnitType, reason);
                        continue;
                    }

                    // TODO (River, Wave 2): Handle single-column imports with AI translation here
                    if (string.IsNullOrEmpty(row.NativeLanguageTerm))
                    {
                        failedCount++;
                        var reason = "Native language term is empty (AI translation not yet implemented)";
                        warnings.Add($"Row {row.RowNumber}: {reason}.");
                        items.Add(new ContentImportItemResult
                        {
                            VocabularyWordId = null,
                            Lemma = row.TargetLanguageTerm?.Trim() ?? string.Empty,
                            NativeLanguageTerm = string.Empty,
                            Type = row.LexicalUnitType,
                            Status = ImportItemStatus.Failed,
                            Reason = reason
                        });
                        _logger.LogError("Import row failed for lemma {Lemma} (type {Type}): {Reason}",
                            row.TargetLanguageTerm?.Trim(), row.LexicalUnitType, reason);
                        continue;
                    }

                    var importKey = ContentImportService.BuildImportDedupKey(row.TargetLanguageTerm, effectiveTargetLanguage, row.LexicalUnitType);
                    var trimmedTarget = row.TargetLanguageTerm?.Trim() ?? string.Empty;

                    VocabularyWord wordToMap;

                    // First, check the in-batch cache to avoid creating duplicates for same-term rows
                    // within this single import. ImportAll mode skips the cache so duplicates can be
                    // created intentionally (matching DB query bypass behavior).
                    if (commit.DedupMode != DedupMode.ImportAll &&
                        batchWordsByImportKey.TryGetValue(importKey, out var batchWord))
                    {
                        wordToMap = batchWord;

                        if (commit.DedupMode == DedupMode.Update)
                        {
                            // Apply the latest non-empty native term so the final saved value reflects
                            // the most recent row's translation, mirroring the "last write wins" semantics
                            // a user would expect from successive Update rows for the same term.
                            var trimmedNative = row.NativeLanguageTerm?.Trim();
                            if (!string.IsNullOrEmpty(trimmedNative))
                            {
                                wordToMap.NativeLanguageTerm = trimmedNative;
                                wordToMap.UpdatedAt = DateTime.UtcNow;
                            }
                        }

                        skippedCount++;
                        items.Add(new ContentImportItemResult
                        {
                            VocabularyWordId = wordToMap.Id,
                            Lemma = trimmedTarget,
                            NativeLanguageTerm = row.NativeLanguageTerm?.Trim() ?? string.Empty,
                            Type = row.LexicalUnitType,
                            Status = ImportItemStatus.Skipped,
                            Reason = "Duplicate within batch"
                        });
                        _logger.LogDebug("In-batch duplicate reused for term: {TargetTerm}", trimmedTarget);
                    }
                    else
                    {
                        existingUserWordsByImportKey.TryGetValue(importKey, out var existingWord);
                        var cacheImportedWord = true;

                    if (existingWord != null)
                    {
                        // Word already exists in database
                        switch (commit.DedupMode)
                        {
                            case DedupMode.Skip:
                                // Reuse existing word
                                wordToMap = existingWord;
                                skippedCount++;
                                items.Add(new ContentImportItemResult
                                {
                                    VocabularyWordId = existingWord.Id,
                                    Lemma = trimmedTarget,
                                    NativeLanguageTerm = row.NativeLanguageTerm?.Trim() ?? string.Empty,
                                    Type = row.LexicalUnitType,
                                    Status = ImportItemStatus.Skipped,
                                    Reason = "Already exists in resource"
                                });
                                _logger.LogDebug("Skipping duplicate word: {TargetTerm}", trimmedTarget);
                                break;

                            case DedupMode.Update:
                                if (phraseLinkedExistingWordIds.Contains(existingWord.Id))
                                {
                                    wordToMap = existingWord;
                                    skippedCount++;
                                    items.Add(new ContentImportItemResult
                                    {
                                        VocabularyWordId = existingWord.Id,
                                        Lemma = trimmedTarget,
                                        NativeLanguageTerm = row.NativeLanguageTerm?.Trim() ?? string.Empty,
                                        Type = row.LexicalUnitType,
                                        Status = ImportItemStatus.Skipped,
                                        Reason = "Phrase-linked entries require manual edit"
                                    });
                                    _logger.LogWarning(
                                        "Skipping update for phrase-linked word {WordId} to avoid ownerless phrase graph changes.",
                                        existingWord.Id);
                                    cacheImportedWord = false;
                                    break;
                                }

                                if (sharedUserWordIds.Contains(existingWord.Id))
                                {
                                    // Its links go to the copy.
                                    copiedWordIds.Add(existingWord.Id);
                                    // Memory aids belong to the word's owner; copy them only
                                    // when the importer owns the shared original.
                                    var ownsMemoryAids = !string.IsNullOrEmpty(userId)
                                        && existingWord.UserProfileId == userId;
                                    var clonedWord = new VocabularyWord
                                    {
                                        Id = Guid.NewGuid().ToString(),
                                        UserProfileId = userId,
                                        TargetLanguageTerm = trimmedTarget,
                                        NativeLanguageTerm = row.NativeLanguageTerm?.Trim(),
                                        Lemma = existingWord.Lemma,
                                        Language = effectiveTargetLanguage,
                                        Tags = existingWord.Tags,
                                        MnemonicText = ownsMemoryAids ? existingWord.MnemonicText : null,
                                        MnemonicImageUri = ownsMemoryAids ? existingWord.MnemonicImageUri : null,
                                        AudioPronunciationUri = existingWord.AudioPronunciationUri,
                                        LexicalUnitType = ContentImportService.NormalizeImportLexicalUnitType(row.LexicalUnitType),
                                        CreatedAt = DateTime.UtcNow,
                                        UpdatedAt = DateTime.UtcNow
                                    };
                                    db.VocabularyWords.Add(clonedWord);

                                    var activeMappingsToReplace = await (
                                            from mapping in db.ResourceVocabularyMappings
                                            join resource in db.LearningResources on mapping.ResourceId equals resource.Id
                                            where mapping.VocabularyWordId == existingWord.Id && resource.UserProfileId == userId
                                            select mapping)
                                        .ToListAsync(token);
                                    foreach (var mapping in activeMappingsToReplace)
                                    {
                                        mapping.VocabularyWordId = clonedWord.Id;
                                        if (mapping.ResourceId == targetResource.Id)
                                        {
                                            existingMappingWordIds.Remove(existingWord.Id);
                                            existingMappingWordIds.Add(clonedWord.Id);
                                        }
                                    }

                                    await ReparentActiveUserDataToCloneAsync(db, existingWord.Id, clonedWord.Id, userId, token);

                                    wordToMap = clonedWord;
                                    _logger.LogWarning(
                                        "Cloned shared word {ExistingWordId} for active user {UserId} instead of mutating cross-tenant vocabulary.",
                                        existingWord.Id, userId);
                                }
                                else
                                {
                                    // Update existing word with new native term. Safe only when the word is not mapped to another tenant.
                                    existingWord.NativeLanguageTerm = row.NativeLanguageTerm?.Trim();
                                    existingWord.Language = effectiveTargetLanguage;
                                    existingWord.UpdatedAt = DateTime.UtcNow;

                                    // Detach navigation properties to prevent cascade issues
                                    if (existingWord.LearningResources?.Any() == true)
                                    {
                                        foreach (var resource in existingWord.LearningResources)
                                        {
                                            db.Entry(resource).State = EntityState.Detached;
                                        }
                                        existingWord.LearningResources.Clear();
                                    }

                                    if (existingWord.ResourceMappings?.Any() == true)
                                    {
                                        foreach (var mapping in existingWord.ResourceMappings)
                                        {
                                            db.Entry(mapping).State = EntityState.Detached;
                                        }
                                        existingWord.ResourceMappings.Clear();
                                    }

                                    db.VocabularyWords.Update(existingWord);
                                    wordToMap = existingWord;
                                }

                                updatedCount++;
                                items.Add(new ContentImportItemResult
                                {
                                    VocabularyWordId = wordToMap.Id,
                                    Lemma = trimmedTarget,
                                    NativeLanguageTerm = row.NativeLanguageTerm?.Trim() ?? string.Empty,
                                    Type = row.LexicalUnitType,
                                    Status = ImportItemStatus.Updated,
                                    Reason = null
                                });
                                _logger.LogDebug("Updating existing word for active user import: {TargetTerm}", trimmedTarget);
                                break;

                            case DedupMode.ImportAll:
                                // Import as new word even if duplicate (creates duplicate entries)
                                var newDuplicate = new VocabularyWord
                                {
                                    Id = Guid.NewGuid().ToString(),
                                    UserProfileId = string.IsNullOrEmpty(userId) ? null : userId,
                                    TargetLanguageTerm = trimmedTarget,
                                    NativeLanguageTerm = row.NativeLanguageTerm?.Trim(),
                                    Language = effectiveTargetLanguage,
                                    LexicalUnitType = row.LexicalUnitType,
                                    CreatedAt = DateTime.UtcNow,
                                    UpdatedAt = DateTime.UtcNow
                                };
                                db.VocabularyWords.Add(newDuplicate);
                                wordToMap = newDuplicate;
                                createdCount++;
                                items.Add(new ContentImportItemResult
                                {
                                    VocabularyWordId = newDuplicate.Id,
                                    Lemma = trimmedTarget,
                                    NativeLanguageTerm = row.NativeLanguageTerm?.Trim() ?? string.Empty,
                                    Type = row.LexicalUnitType,
                                    Status = ImportItemStatus.Created,
                                    Reason = null
                                });
                                _logger.LogDebug("Importing duplicate word as new entry: {TargetTerm}", trimmedTarget);
                                break;

                            default:
                                throw new InvalidOperationException($"Unknown DedupMode: {commit.DedupMode}");
                        }
                    }
                    else
                    {
                        // New word — create it
                        var newWord = new VocabularyWord
                        {
                            Id = Guid.NewGuid().ToString(),
                            UserProfileId = string.IsNullOrEmpty(userId) ? null : userId,
                            TargetLanguageTerm = trimmedTarget,
                            NativeLanguageTerm = row.NativeLanguageTerm?.Trim(),
                            Language = effectiveTargetLanguage,
                            LexicalUnitType = row.LexicalUnitType,
                            CreatedAt = DateTime.UtcNow,
                            UpdatedAt = DateTime.UtcNow
                        };

                        db.VocabularyWords.Add(newWord);
                        wordToMap = newWord;
                        createdCount++;
                        items.Add(new ContentImportItemResult
                        {
                            VocabularyWordId = newWord.Id,
                            Lemma = trimmedTarget,
                            NativeLanguageTerm = row.NativeLanguageTerm?.Trim() ?? string.Empty,
                            Type = row.LexicalUnitType,
                            Status = ImportItemStatus.Created,
                            Reason = null
                        });
                        _logger.LogDebug("Creating new word: {TargetTerm}", trimmedTarget);
                    }

                        // Cache for the rest of this batch (skip ImportAll so duplicates remain intentional).
                        if (commit.DedupMode != DedupMode.ImportAll && cacheImportedWord)
                        {
                            batchWordsByImportKey[importKey] = wordToMap;
                            existingUserWordsByImportKey[importKey] = wordToMap;
                        }
                    }

                    // Step 4: Create mapping if it doesn't already exist for this resource
                    if (!existingMappingWordIds.Contains(wordToMap.Id))
                    {
                        var mapping = new ResourceVocabularyMapping
                        {
                            Id = mappingIds[rowIndex],
                            ResourceId = targetResource.Id,
                            VocabularyWordId = wordToMap.Id
                        };

                        db.ResourceVocabularyMappings.Add(mapping);
                        existingMappingWordIds.Add(wordToMap.Id); // Prevent duplicate mappings within this import
                        _logger.LogDebug("Creating mapping: Resource {ResourceId} -> Word {WordId}", targetResource.Id, wordToMap.Id);
                    }
                    else
                    {
                        _logger.LogDebug("Mapping already exists for word {WordId} in resource {ResourceId}", wordToMap.Id, targetResource.Id);
                    }

                    if (!string.IsNullOrWhiteSpace(row.SourceSentence))
                    {
                        pendingExampleRows.Add((wordToMap, row));
                    }
                }

                // Step 5: Update resource timestamp. The resource is tracked, so only the columns changed here
                // are written: Update() would write them all, another device's newer values included.
                targetResource.UpdatedAt = DateTime.UtcNow;
                // An updated word takes the resources it was read with out of the context, this one among them.
                if (db.Entry(targetResource).State == EntityState.Detached)
                {
                    var stored = db.LearningResources.Where(r => r.Id == targetResource.Id);
                    await (commit.HarvestTranscript && !string.IsNullOrEmpty(transcriptText)
                        ? stored.ExecuteUpdateAsync(set => set.SetProperty(r => r.UpdatedAt, targetResource.UpdatedAt)
                            .SetProperty(r => r.Transcript, targetResource.Transcript).SetProperty(r => r.MediaType, targetResource.MediaType), token)
                        : stored.ExecuteUpdateAsync(set => set.SetProperty(r => r.UpdatedAt, targetResource.UpdatedAt), token));
                    if (commit.HarvestTranscript && !string.IsNullOrEmpty(userId))
                        await WordPlaceLinkInterceptor.TextWrittenAsync(db, userId, targetResource.Id);
                }

                // Step 6: Single SaveChanges for the entire transaction
                await db.SaveChangesAsync(token);
                if (!string.IsNullOrEmpty(userId))
                    await MyWordsLinks.EnsureAsync(db, userId, copiedWordIds, effectiveTargetLanguage, token);

                if (pendingExampleRows.Count > 0)
                {
                    var pendingWordIds = pendingExampleRows
                        .Select(pending => pending.Word.Id)
                        .Distinct(StringComparer.Ordinal)
                        .ToList();
                    var existingExamples = await db.ExampleSentences
                        .Where(example => pendingWordIds.Contains(example.VocabularyWordId))
                        .ToListAsync(token);
                    var existingExamplesByWordId = existingExamples
                        .GroupBy(example => example.VocabularyWordId)
                        .ToDictionary(group => group.Key, group => (IReadOnlyCollection<ExampleSentence>)group.ToList());

                    // Each kept row's source sentence becomes an example on its word (the learner's,
                    // linked to the target resource), unless the word already has that sentence
                    // ("If the vocab was part of a sentence then retaining that
                    // as an example sentence on the vocab entry should occur."). Only a real
                    // target-language sentence from the pasted text is kept: an example is a quiz
                    // hint, and a line such as "사과 - apple" would show the answer
                    // (ImportExampleSentencePolicy). In Korean the sentence must contain the word,
                    // conjugated or not, except on a row whose term the learner edited in a
                    // reviewed preview; an unattended import (share sheet, shared link) never skips
                    // that check.
                    var sourceText = commit.Preview.SourceText;
                    var examples = new List<ExampleSentenceRepository.ReadingExample>();
                    foreach (var (word, row) in pendingExampleRows)
                    {
                        if (!ImportExampleSentencePolicy.KeepsSentence(
                                row.SourceSentence, row.SourceSentenceTranslation, sourceText,
                                [row.TargetLanguageTerm, row.ParsedTargetLanguageTerm, word.TargetLanguageTerm, word.Lemma],
                                [row.NativeLanguageTerm, word.NativeLanguageTerm]))
                            continue;
                        examples.Add(new(word, row.SourceSentence!, row.SourceSentenceTranslation,
                            RequireTermInSentence: ImportExampleSentencePolicy.RequiresTerm(
                                word.Language ?? effectiveTargetLanguage,
                                commit.ReviewedByLearner && ImportExampleSentencePolicy.TermEdited(row))));
                    }
                    var keptExamples = await exampleSentenceRepository.CreateFromReadingIfNewAsync(
                        examples, targetResource.Id, existingExamplesByWordId,
                        status: ExampleSentenceStatus.Curated, ct: token);
                    _logger.LogInformation(
                        "Import kept {Kept} of {Offered} source sentences as examples",
                        keptExamples, pendingExampleRows.Count);
                }

                // Zero-vocab edge case: if transcript was stored but no vocab extracted,
                // persist the resource with a clear status message rather than failing silently.
                if (createdCount == 0 && skippedCount == 0 && updatedCount == 0 && commit.HarvestTranscript)
                {
                    warnings.Add("Transcript stored on resource, but no vocabulary was extracted or committed.");
                }
                else if (createdCount == 0 && skippedCount == 0 && updatedCount == 0)
                {
                    warnings.Add("No vocabulary entries were imported. Check content format or harvest settings.");
                }

                return new ContentImportResult
                {
                    ResourceId = targetResource.Id,
                    CreatedCount = createdCount,
                    SkippedCount = skippedCount,
                    UpdatedCount = updatedCount,
                    FailedCount = failedCount,
                    Items = items,
                    Warnings = warnings
                };
            },
            verifySucceeded: async token => commit.Target.Mode == ImportTargetMode.New
                ? await db.LearningResources.AsNoTracking().AnyAsync(r => r.Id == newResourceId, token)
                : mappingIds.Length > 0 && await db.ResourceVocabularyMappings.AsNoTracking()
                    .AnyAsync(m => mappingIds.Contains(m.Id), token),
            ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Once, for the commit's final failure (a retried transient error is the strategy's).
            _logger.LogError(ex, "Error during import commit");
            throw;
        }

        _logger.LogInformation("Import complete: {Created} created, {Skipped} skipped, {Updated} updated, {Failed} failed",
            result.CreatedCount, result.SkippedCount, result.UpdatedCount, result.FailedCount);

        // Trigger sync (fire-and-forget)
        var syncService = _serviceProvider.GetService<ISyncService>();
        syncService?.TriggerSyncAsync().ConfigureAwait(false);

        return result;
    }

    private static async Task ReparentActiveUserDataToCloneAsync(
        ApplicationDbContext db,
        string sourceWordId,
        string cloneWordId,
        string userId,
        CancellationToken ct)
    {
        var progressRows = await db.VocabularyProgresses
            .Where(p => p.UserId == userId && p.VocabularyWordId == sourceWordId)
            .ToListAsync(ct);
        foreach (var progress in progressRows)
            progress.VocabularyWordId = cloneWordId;

        var activeResourceIds = await db.LearningResources
            .Where(r => r.UserProfileId == userId)
            .Select(r => r.Id)
            .ToListAsync(ct);
        var examples = await db.ExampleSentences
            .Where(e => e.VocabularyWordId == sourceWordId && e.LearningResourceId != null && activeResourceIds.Contains(e.LearningResourceId))
            .ToListAsync(ct);
        foreach (var example in examples)
        {
            example.VocabularyWordId = cloneWordId;
            example.UpdatedAt = DateTime.UtcNow;
        }

        var attempts = await db.MinimalPairAttempts
            .Where(a => a.UserId == userId && (a.PromptWordId == sourceWordId || a.SelectedWordId == sourceWordId))
            .ToListAsync(ct);
        foreach (var attempt in attempts)
        {
            if (attempt.PromptWordId == sourceWordId)
                attempt.PromptWordId = cloneWordId;
            if (attempt.SelectedWordId == sourceWordId)
                attempt.SelectedWordId = cloneWordId;
        }

        var allUserPairs = await db.MinimalPairs
            .Where(p => p.UserId == userId)
            .ToListAsync(ct);
        var pairByKey = allUserPairs
            .ToDictionary(pair => BuildImportPairKey(pair.VocabularyWordAId, pair.VocabularyWordBId), StringComparer.Ordinal);
        var pairsToMove = allUserPairs
            .Where(p => p.VocabularyWordAId == sourceWordId || p.VocabularyWordBId == sourceWordId)
            .ToList();
        foreach (var pair in pairsToMove)
        {
            pairByKey.Remove(BuildImportPairKey(pair.VocabularyWordAId, pair.VocabularyWordBId));
            var wordAId = pair.VocabularyWordAId == sourceWordId ? cloneWordId : pair.VocabularyWordAId;
            var wordBId = pair.VocabularyWordBId == sourceWordId ? cloneWordId : pair.VocabularyWordBId;
            (wordAId, wordBId) = NormalizeImportPairOrder(wordAId, wordBId);
            var targetKey = BuildImportPairKey(wordAId, wordBId);

            if (pairByKey.TryGetValue(targetKey, out var existingPair))
            {
                var pairAttempts = await db.MinimalPairAttempts
                    .Where(a => a.PairId == pair.Id)
                    .ToListAsync(ct);
                foreach (var attempt in pairAttempts)
                    attempt.PairId = existingPair.Id;

                db.MinimalPairs.Remove(pair);
            }
            else
            {
                pair.VocabularyWordAId = wordAId;
                pair.VocabularyWordBId = wordBId;
                pair.UpdatedAt = DateTime.UtcNow;
                pairByKey[targetKey] = pair;
            }
        }
    }

    private static (string WordAId, string WordBId) NormalizeImportPairOrder(string wordAId, string wordBId) =>
        StringComparer.Ordinal.Compare(wordAId, wordBId) <= 0
            ? (wordAId, wordBId)
            : (wordBId, wordAId);

    private static string BuildImportPairKey(string wordAId, string wordBId)
    {
        (wordAId, wordBId) = NormalizeImportPairOrder(wordAId, wordBId);
        return $"{wordAId}\u001f{wordBId}";
    }
}
