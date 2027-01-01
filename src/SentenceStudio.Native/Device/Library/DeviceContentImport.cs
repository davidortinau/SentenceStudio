using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Data;
using SentenceStudio.DeviceData;
using SentenceStudio.DeviceData.Sync;
using SentenceStudio.Native.Adapters;
using SentenceStudio.Native.Features.Import;
using SentenceStudio.Native.Device.Stores;
using SentenceStudio.Services;
using SentenceStudio.Services.Plans;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Device.Library;

/// <summary>
/// Import Content on the device database. Classifying and parsing are the shared
/// <see cref="ContentImportService"/> (AI through the owner-bound gateway, no database); the
/// duplicate check and the commit are written here as the same rules over the owner's device rows
/// (every word is the owner's, so none is "shared"). A commit is one write: the new resource and
/// its new words go out as one <c>resource.create</c> (an existing resource gets a
/// <c>vocabulary.create</c> per new word and a <c>resource.link</c> for reused ones), so it is
/// all kept or none.
/// </summary>
public sealed class DeviceContentImport(
    IServiceProvider services,
    DeviceDatabases databases,
    IUserScopeProvider scope,
    ILoggerFactory loggers,
    IOwnerBoundNativeAiGateway? ai = null) : INativeContentImport
{
    private readonly ILogger _logger = loggers.CreateLogger<DeviceContentImport>();
    private readonly DeviceStoreAccess _access = new(databases, scope, loggers.CreateLogger<DeviceContentImport>());

    private bool IsActiveOwner(string owner) =>
        !string.IsNullOrWhiteSpace(owner) && string.Equals(owner, _access.ActiveOwner, StringComparison.Ordinal);

    private void RequireOwner(string owner)
    {
        if (!IsActiveOwner(owner))
        {
            _logger.LogWarning("Content import refused an absent or changed owner.");
            throw new UnauthorizedAccessException("Content import requires the current device owner.");
        }
    }

    private ContentImportService Service(IServiceScope scope, string owner, CancellationToken cancellationToken) =>
        new(services,
            loggers.CreateLogger<ContentImportService>(),
            new OwnerBoundImportAi(owner, ai, IsActiveOwner, cancellationToken), NativeImportPrompts.Instance);

    public async Task<ContentClassificationResult> ClassifyAsync(string owner, string content, CancellationToken cancellationToken)
    {
        RequireOwner(owner);
        using var scope = services.CreateScope();
        var result = await Service(scope, owner, cancellationToken).ClassifyContentAsync(content, null, cancellationToken)
            .ConfigureAwait(false);
        RequireOwner(owner);
        return result;
    }

    public async Task<ContentImportPreview> PreviewAsync(string owner, ContentImportRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        RequireOwner(owner);
        using var scope = services.CreateScope();
        var preview = await Service(scope, owner, cancellationToken).ParseContentAsync(request, cancellationToken)
            .ConfigureAwait(false);
        RequireOwner(owner);
        await EnrichAsync(owner, preview, cancellationToken).ConfigureAwait(false);
        RequireOwner(owner);
        return preview;
    }

    /// <summary>Marks rows whose term the owner already has (in a resource of theirs) or repeats earlier in the preview.</summary>
    public async Task EnrichAsync(string owner, ContentImportPreview preview, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(preview);
        RequireOwner(owner);
        if (preview.Rows.Count == 0)
            return;
        var terms = preview.Rows.Select(row => (Row: row, Term: VocabularyDuplicatePolicy.NormalizeTargetTerm(row.TargetLanguageTerm)))
            .Where(item => !string.IsNullOrEmpty(item.Term)).ToList();
        if (terms.Count == 0)
            return;
        var database = await databases.ForOwnerAsync(owner, cancellationToken).ConfigureAwait(false);
        await using var connection = await database.OpenAsync(cancellationToken).ConfigureAwait(false);
        var wanted = terms.Select(item => item.Term).ToHashSet(StringComparer.Ordinal);
        var existing = (await connection.QueryAsync(
            """
            SELECT DISTINCT w."TargetLanguageTerm" FROM "VocabularyWord" w
            WHERE w."UserProfileId" = @owner AND w."Id" IN (
                SELECT m."VocabularyWordId" FROM "ResourceVocabularyMapping" m
                JOIN "LearningResource" r ON r."Id" = m."ResourceId" WHERE r."UserProfileId" = @owner)
            """, r => VocabularyDuplicatePolicy.NormalizeTargetTerm(r.StrOrNull("TargetLanguageTerm")), cancellationToken,
            ("@owner", owner)).ConfigureAwait(false)).Where(wanted.Contains).ToHashSet(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (row, term) in terms)
        {
            if (existing.Contains(term))
            {
                row.IsDuplicate = true;
                row.DuplicateReason = "AlreadyInVocabulary";
            }
            else if (!seen.Add(term))
            {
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

    public async Task<IReadOnlyList<NativeImportTargetResource>> ListTargetResourcesAsync(
        string owner, CancellationToken cancellationToken)
    {
        RequireOwner(owner);
        var database = await databases.ForOwnerAsync(owner, cancellationToken).ConfigureAwait(false);
        await using var connection = await database.OpenAsync(cancellationToken).ConfigureAwait(false);
        var rows = await connection.QueryAsync(
            "SELECT \"Id\", \"Title\", \"Language\" FROM \"LearningResource\" WHERE \"UserProfileId\" = @owner AND \"IsSmartResource\" = 0",
            r => (Id: r.Str("Id"), Title: r.StrOrNull("Title"), Language: r.StrOrNull("Language")), cancellationToken,
            ("@owner", owner)).ConfigureAwait(false);
        RequireOwner(owner);
        return rows.OrderBy(row => row.Title, Comparer<string?>.Default)
            .Select(row => new NativeImportTargetResource(row.Id, row.Title ?? string.Empty, row.Language)).ToList();
    }

    public async Task<NativeImportCommitted> CommitAsync(string owner, ContentImportCommit commit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(commit);
        ArgumentNullException.ThrowIfNull(commit.Preview);
        ArgumentNullException.ThrowIfNull(commit.Target);
        RequireOwner(owner);
        if (!commit.HarvestTranscript && !commit.HarvestPhrases && !commit.HarvestWords && !commit.HarvestSentences)
            throw new ArgumentException(
                "At least one harvest option must be selected (Transcript, Sentences, Phrases, or Words).", nameof(commit));
        var database = await databases.ForOwnerAsync(owner, cancellationToken).ConfigureAwait(false);
        var result = await database.WriteAsync((connection, transaction) =>
            CommitCoreAsync(connection, transaction, owner, commit, cancellationToken), cancellationToken).ConfigureAwait(false);
        // The rows are committed for the owner checked before the write; a changed owner gets nothing to show.
        if (IsActiveOwner(owner))
            return new NativeImportCommitted(result);
        _logger.LogWarning("Content import committed, but the device owner changed: no result to show.");
        return new NativeImportCommitted(null);
    }

    private async Task<ContentImportResult> CommitCoreAsync(SqliteConnection connection, SqliteTransaction transaction,
        string owner, ContentImportCommit commit, CancellationToken cancellationToken)
    {
        var transcriptText = !string.IsNullOrEmpty(commit.TranscriptText) ? commit.TranscriptText : commit.Preview.SourceText;
        var selected = commit.Preview.Rows.Where(row => row.IsSelected && row.Status != RowStatus.Error).ToList();
        var warnings = new List<string>(commit.Preview.Warnings);
        var items = new List<ContentImportItemResult>();
        int created = 0, skipped = 0, updated = 0, failed = 0;
        var now = DateTime.UtcNow;

        // Step 1: the target resource.
        var isNew = commit.Target.Mode == ImportTargetMode.New;
        string resourceId, resourceLanguage;
        LearningResource? newResource = null;
        var resourceFieldsChanged = new List<(string Column, string? Value)>();
        if (!isNew)
        {
            if (string.IsNullOrEmpty(commit.Target.ExistingResourceId))
                throw new ArgumentException("ExistingResourceId is required when Mode is Existing.", nameof(commit));
            var existing = await connection.FirstOrDefaultAsync(transaction,
                "SELECT \"Id\", \"Language\", \"IsSmartResource\", \"MediaType\", \"SourceKind\" FROM \"LearningResource\" WHERE \"Id\" = @id AND \"UserProfileId\" = @owner",
                r => (Id: r.Str("Id"), Language: r.StrOrNull("Language"), Smart: r.Bool("IsSmartResource"),
                    MediaType: r.StrOrNull("MediaType"), SourceKind: r.StrOrNull("SourceKind")), cancellationToken,
                ("@id", commit.Target.ExistingResourceId), ("@owner", owner)).ConfigureAwait(false);
            if (existing.Id is null || existing.Smart)
                throw new InvalidOperationException(
                    $"Resource with ID {commit.Target.ExistingResourceId} was not found for the active user.");
            resourceId = existing.Id;
            resourceLanguage = string.IsNullOrWhiteSpace(existing.Language) ? commit.Target.TargetLanguage : existing.Language;
            if (commit.HarvestTranscript && !string.IsNullOrEmpty(transcriptText))
            {
                resourceFieldsChanged.AddRange([("Transcript", transcriptText), ("MediaType", "Transcript")]);
                // Kept here until the next pull. Sent only with a type or source chosen in the form and not sent yet: else the server works it out from its own row
                // (docs/sync-contract.md, "Where a resource is from").
                var source = WordSources.KeptAsTranscript(existing.SourceKind, existing.MediaType);
                await connection.ExecuteAsync(transaction,
                    "UPDATE \"LearningResource\" SET \"Transcript\" = @t, \"MediaType\" = 'Transcript', \"SourceKind\" = @s WHERE \"Id\" = @id",
                    cancellationToken, ("@t", transcriptText), ("@s", source), ("@id", resourceId)).ConfigureAwait(false);
            }
        }
        else
        {
            if (string.IsNullOrEmpty(commit.Target.NewResourceTitle))
                throw new ArgumentException("NewResourceTitle is required when Mode is New.", nameof(commit));
            newResource = new LearningResource
            {
                Id = Guid.NewGuid().ToString(), Title = commit.Target.NewResourceTitle,
                Description = commit.Target.NewResourceDescription ?? string.Empty,
                MediaType = commit.HarvestTranscript ? "Transcript" : "Vocabulary List",
                Transcript = commit.HarvestTranscript ? transcriptText : null, Language = commit.Target.TargetLanguage,
                Tags = "imported", UserProfileId = owner, CreatedAt = now, UpdatedAt = now,
            };
            resourceId = newResource.Id;
            resourceLanguage = commit.Target.TargetLanguage;
            await connection.ExecuteAsync(transaction,
                """
                INSERT INTO "LearningResource" ("Id", "IsSmartResource", "CreatedAt", "UpdatedAt", "UserProfileId", "Title",
                    "Description", "MediaType", "Transcript", "Language", "Tags")
                VALUES (@id, 0, @now, @now, @owner, @title, @description, @mediaType, @transcript, @language, @tags)
                """, cancellationToken, ("@id", resourceId), ("@now", now), ("@owner", owner),
                ("@title", newResource.Title), ("@description", newResource.Description), ("@mediaType", newResource.MediaType),
                ("@transcript", newResource.Transcript), ("@language", newResource.Language), ("@tags", newResource.Tags))
                .ConfigureAwait(false);
        }

        // Step 2: the owner's words linked to one of their resources, by import key, and what this resource holds.
        var owned = await connection.QueryAsync(transaction,
            """
            SELECT * FROM "VocabularyWord" w WHERE w."UserProfileId" = @owner AND w."Id" IN (
                SELECT m."VocabularyWordId" FROM "ResourceVocabularyMapping" m
                JOIN "LearningResource" r ON r."Id" = m."ResourceId" WHERE r."UserProfileId" = @owner)
            """, DeviceRows.ReadVocabularyWord, cancellationToken, ("@owner", owner)).ConfigureAwait(false);
        var phraseLinked = (await connection.QueryAsync(transaction,
            "SELECT \"PhraseWordId\", \"ConstituentWordId\" FROM \"PhraseConstituent\"",
            r => (Phrase: r.Str("PhraseWordId"), Part: r.StrOrNull("ConstituentWordId")), cancellationToken)
            .ConfigureAwait(false)).SelectMany(link => new[] { link.Phrase, link.Part }).OfType<string>()
            .ToHashSet(StringComparer.Ordinal);
        var existingByKey = owned.GroupBy(word => Key(word.TargetLanguageTerm, word.Language, word.LexicalUnitType), StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        var mapped = (await connection.QueryAsync(transaction,
            "SELECT \"VocabularyWordId\" FROM \"ResourceVocabularyMapping\" WHERE \"ResourceId\" = @r", r => r.Str("VocabularyWordId"),
            cancellationToken, ("@r", resourceId)).ConfigureAwait(false)).ToHashSet(StringComparer.Ordinal);

        var batch = new Dictionary<string, VocabularyWord>(StringComparer.Ordinal);
        var newWords = new List<VocabularyWord>();
        var linkExisting = new List<string>();
        var updates = new List<(VocabularyWord Word, string? NativeBefore, string? LanguageBefore)>();
        var pendingExamples = new List<(VocabularyWord Word, ImportRow Row)>();

        foreach (var row in selected)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrEmpty(row.TargetLanguageTerm) || string.IsNullOrEmpty(row.NativeLanguageTerm))
            {
                failed++;
                var reason = string.IsNullOrEmpty(row.TargetLanguageTerm)
                    ? "Target language term is empty"
                    : "Native language term is empty (AI translation not yet implemented)";
                warnings.Add($"Row {row.RowNumber}: {reason}.");
                items.Add(new ContentImportItemResult
                {
                    VocabularyWordId = null, Lemma = row.TargetLanguageTerm?.Trim() ?? string.Empty,
                    NativeLanguageTerm = row.NativeLanguageTerm ?? string.Empty, Type = row.LexicalUnitType,
                    Status = ImportItemStatus.Failed, Reason = reason,
                });
                continue;
            }
            var key = Key(row.TargetLanguageTerm, resourceLanguage, row.LexicalUnitType);
            var target = row.TargetLanguageTerm.Trim();
            var native = row.NativeLanguageTerm.Trim();
            VocabularyWord wordToMap;

            ContentImportItemResult Item(ImportItemStatus status, string? reason, string id) => new()
            {
                VocabularyWordId = id, Lemma = target, NativeLanguageTerm = native, Type = row.LexicalUnitType,
                Status = status, Reason = reason,
            };
            VocabularyWord NewWord() => new()
            {
                Id = Guid.NewGuid().ToString(), UserProfileId = owner, TargetLanguageTerm = target, NativeLanguageTerm = native,
                Language = resourceLanguage, LexicalUnitType = row.LexicalUnitType, CreatedAt = now, UpdatedAt = now,
            };

            if (commit.DedupMode != DedupMode.ImportAll && batch.TryGetValue(key, out var batchWord))
            {
                wordToMap = batchWord;
                if (commit.DedupMode == DedupMode.Update && !string.IsNullOrEmpty(native))
                {
                    wordToMap.NativeLanguageTerm = native;
                    wordToMap.UpdatedAt = now;
                }
                skipped++;
                items.Add(Item(ImportItemStatus.Skipped, "Duplicate within batch", wordToMap.Id));
            }
            else
            {
                existingByKey.TryGetValue(key, out var existingWord);
                var cache = true;
                if (existingWord is not null)
                {
                    switch (commit.DedupMode)
                    {
                        case DedupMode.Skip:
                            wordToMap = existingWord;
                            skipped++;
                            items.Add(Item(ImportItemStatus.Skipped, "Already exists in resource", existingWord.Id));
                            break;
                        case DedupMode.Update:
                            if (phraseLinked.Contains(existingWord.Id))
                            {
                                wordToMap = existingWord;
                                skipped++;
                                items.Add(Item(ImportItemStatus.Skipped, "Phrase-linked entries require manual edit", existingWord.Id));
                                cache = false;
                                break;
                            }
                            if (!newWords.Contains(existingWord))
                                updates.Add((existingWord, existingWord.NativeLanguageTerm, existingWord.Language));
                            existingWord.NativeLanguageTerm = native;
                            existingWord.Language = resourceLanguage;
                            existingWord.UpdatedAt = now;
                            wordToMap = existingWord;
                            updated++;
                            items.Add(Item(ImportItemStatus.Updated, null, existingWord.Id));
                            break;
                        case DedupMode.ImportAll:
                            wordToMap = NewWord();
                            newWords.Add(wordToMap);
                            created++;
                            items.Add(Item(ImportItemStatus.Created, null, wordToMap.Id));
                            break;
                        default:
                            throw new InvalidOperationException($"Unknown DedupMode: {commit.DedupMode}");
                    }
                }
                else
                {
                    wordToMap = NewWord();
                    newWords.Add(wordToMap);
                    created++;
                    items.Add(Item(ImportItemStatus.Created, null, wordToMap.Id));
                }
                if (commit.DedupMode != DedupMode.ImportAll && cache)
                {
                    batch[key] = wordToMap;
                    existingByKey[key] = wordToMap;
                }
            }
            if (mapped.Add(wordToMap.Id) && !newWords.Contains(wordToMap))
                linkExisting.Add(wordToMap.Id);
            if (!string.IsNullOrWhiteSpace(row.SourceSentence))
                pendingExamples.Add((wordToMap, row));
        }

        // Step 3: write the words, their links and the existing words' edits.
        foreach (var word in newWords)
        {
            await DeviceLibraryRows.InsertWordAsync(connection, transaction, word, cancellationToken).ConfigureAwait(false);
            await DeviceLibraryRows.LinkAsync(connection, transaction, resourceId, word.Id, cancellationToken).ConfigureAwait(false);
        }
        foreach (var wordId in linkExisting)
            await DeviceLibraryRows.LinkAsync(connection, transaction, resourceId, wordId, cancellationToken).ConfigureAwait(false);
        foreach (var (word, nativeBefore, languageBefore) in updates)
            await connection.ExecuteAsync(transaction,
                "UPDATE \"VocabularyWord\" SET \"NativeLanguageTerm\" = @n, \"Language\" = @l, \"UpdatedAt\" = @u WHERE \"Id\" = @id AND \"UserProfileId\" = @owner",
                cancellationToken, ("@n", word.NativeLanguageTerm), ("@l", word.Language), ("@u", word.UpdatedAt),
                ("@id", word.Id), ("@owner", owner)).ConfigureAwait(false);
        await connection.ExecuteAsync(transaction,
            "UPDATE \"LearningResource\" SET \"UpdatedAt\" = @now WHERE \"Id\" = @id", cancellationToken,
            ("@now", now), ("@id", resourceId)).ConfigureAwait(false);

        // Step 4: example sentences, as the shared policy keeps them.
        var kept = await WriteExamplesAsync(connection, transaction, owner, resourceId, resourceLanguage, commit,
            pendingExamples, now, cancellationToken).ConfigureAwait(false);

        // Step 5: queue it for the server.
        if (isNew)
            await DeviceOutbox.EnqueueResourceCreateAsync(connection, transaction, owner, resourceId,
                DeviceLibraryRows.NewResourceFields(newResource!),
                newWords.Select(word => (word.Id, DeviceLibraryRows.WordFields(word))).ToList(), linkExisting, now,
                cancellationToken).ConfigureAwait(false);
        else
        {
            if (resourceFieldsChanged.Count > 0)
                await DeviceLibraryRows.QueueEditAsync(connection, transaction, owner, resourceId, resourceFieldsChanged, now,
                    harvest: true, cancellationToken).ConfigureAwait(false);
            foreach (var word in newWords)
                await DeviceOutbox.EnqueueVocabularyCreateAsync(connection, transaction, owner, word.Id,
                    DeviceLibraryRows.WordFields(word), [resourceId], now, cancellationToken).ConfigureAwait(false);
            if (linkExisting.Count > 0)
                await DeviceOutbox.EnqueueResourceLinksAsync(connection, transaction, owner, resourceId, linkExisting, true,
                    now, cancellationToken).ConfigureAwait(false);
        }
        foreach (var (word, nativeBefore, languageBefore) in updates)
            await DeviceOutbox.EnqueueVocabularyUpdateAsync(connection, transaction, owner, word.Id,
                [("NativeLanguageTerm", word.NativeLanguageTerm, nativeBefore), ("Language", word.Language, languageBefore)],
                now, cancellationToken).ConfigureAwait(false);

        _logger.LogInformation("Import kept {Kept} of {Offered} source sentences as examples", kept, pendingExamples.Count);
        if (created == 0 && skipped == 0 && updated == 0 && commit.HarvestTranscript)
            warnings.Add("Transcript stored on resource, but no vocabulary was extracted or committed.");
        else if (created == 0 && skipped == 0 && updated == 0)
            warnings.Add("No vocabulary entries were imported. Check content format or harvest settings.");
        return new ContentImportResult
        {
            ResourceId = resourceId, CreatedCount = created, SkippedCount = skipped, UpdatedCount = updated,
            FailedCount = failed, Items = items, Warnings = warnings,
        };
    }

    /// <summary>
    /// A row's source sentence becomes an example on its word (linked to the resource) unless the policy
    /// refuses it, the word already has it, or the word already has two from this resource.
    /// </summary>
    private static async Task<int> WriteExamplesAsync(SqliteConnection connection, SqliteTransaction transaction,
        string owner, string resourceId, string resourceLanguage, ContentImportCommit commit,
        IReadOnlyList<(VocabularyWord Word, ImportRow Row)> pending, DateTime now, CancellationToken cancellationToken)
    {
        var added = 0;
        var perWord = new Dictionary<string, List<(string Sentence, string? Resource)>>(StringComparer.Ordinal);
        foreach (var (word, row) in pending)
        {
            if (!ImportExampleSentencePolicy.KeepsSentence(row.SourceSentence, row.SourceSentenceTranslation,
                    commit.Preview.SourceText, [row.TargetLanguageTerm, row.ParsedTargetLanguageTerm, word.TargetLanguageTerm, word.Lemma],
                    [row.NativeLanguageTerm, word.NativeLanguageTerm]))
                continue;
            var sentence = row.SourceSentence!.Trim();
            if (sentence.Length == 0 || sentence.Length > NativeExampleSentenceDraft.MaxLength)
                continue;
            if (ImportExampleSentencePolicy.RequiresTerm(word.Language ?? resourceLanguage,
                    commit.ReviewedByLearner && ImportExampleSentencePolicy.TermEdited(row))
                && !new[] { word.TargetLanguageTerm, word.Lemma }.Any(term => !string.IsNullOrWhiteSpace(term)
                    && sentence.Contains(term.Trim(), StringComparison.OrdinalIgnoreCase)))
                continue;
            if (!perWord.TryGetValue(word.Id, out var have))
                perWord[word.Id] = have = (await connection.QueryAsync(transaction,
                    "SELECT \"TargetSentence\", \"LearningResourceId\" FROM \"ExampleSentence\" WHERE \"VocabularyWordId\" = @w AND \"UserProfileId\" = @owner",
                    r => (r.Str("TargetSentence"), r.StrOrNull("LearningResourceId")), cancellationToken,
                    ("@w", word.Id), ("@owner", owner)).ConfigureAwait(false));
            if (have.Any(example => string.Equals(example.Sentence.Trim(), sentence, StringComparison.OrdinalIgnoreCase))
                || have.Count(example => example.Resource == resourceId) >= 2)
                continue;
            have.Add((sentence, resourceId));
            var id = Guid.NewGuid().ToString();
            var translation = string.IsNullOrWhiteSpace(row.SourceSentenceTranslation) ? null : row.SourceSentenceTranslation.Trim();
            await connection.ExecuteAsync(transaction,
                """
                INSERT INTO "ExampleSentence" ("Id", "VocabularyWordId", "LearningResourceId", "TargetSentence", "NativeSentence",
                    "AudioUri", "IsCore", "CreatedAt", "UpdatedAt", "Source", "Status", "Register", "DifficultyLevel", "IsFlagged",
                    "UserProfileId")
                VALUES (@id, @w, @r, @t, @n, NULL, 0, @now, @now, @source, @status, 0, NULL, 0, @owner)
                """, cancellationToken, ("@id", id), ("@w", word.Id), ("@r", resourceId), ("@t", sentence), ("@n", translation),
                ("@now", now), ("@source", ExampleSentenceSource.FromReading), ("@status", ExampleSentenceStatus.Curated),
                ("@owner", owner)).ConfigureAwait(false);
            await DeviceOutbox.EnqueueRowAsync(connection, transaction, owner, "ExampleSentence", id,
            [
                ("VocabularyWordId", word.Id), ("LearningResourceId", resourceId), ("TargetSentence", sentence),
                ("NativeSentence", translation), ("AudioUri", null), ("IsCore", false), ("CreatedAt", now), ("UpdatedAt", now),
                ("Source", ExampleSentenceSource.FromReading), ("Status", ExampleSentenceStatus.Curated),
                ("Register", SpeechRegister.Unspecified), ("DifficultyLevel", null), ("IsFlagged", false),
            ], now, cancellationToken).ConfigureAwait(false);
            added++;
        }
        return added;
    }

    private static string Key(string? target, string? language, LexicalUnitType type) =>
        string.Join('\u001f', VocabularyDuplicatePolicy.NormalizeTargetTerm(target),
            VocabularyDuplicatePolicy.NormalizeKeyPart(language),
            ((int)(type == LexicalUnitType.Unknown ? LexicalUnitType.Word : type)).ToString());
}
