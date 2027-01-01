using static SentenceStudio.Native.Device.Library.DeviceLibraryWrites;
using System.Collections.Immutable;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using SentenceStudio.Data;
using SentenceStudio.DeviceData;
using SentenceStudio.DeviceData.Sync;
using SentenceStudio.Native.Device.Stores;
using SentenceStudio.Services;
using SentenceStudio.Services.Plans;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Device.Library;

/// <summary>
/// The Library (resources and vocabulary) on the device database (docs/nativeaot-phase2-plan.md,
/// batch B), replacing the EF <c>NativeResourceStore</c>. Every query is scoped to the active
/// owner (no owner: nothing is read or written, logged); every write is one transaction that
/// also queues its change for the server (<c>resource.*</c>, <c>vocabulary.*</c>,
/// <c>row.upsert</c> of <c>ExampleSentence</c>). The device never refreshes smart lists: the
/// server owns them and the device only reads what it pulled.
/// </summary>
public sealed partial class DeviceResourceStore(
    DeviceDatabases databases,
    IUserScopeProvider scope,
    ILogger<DeviceResourceStore> logger,
    IOwnerBoundNativeAiGateway? gateway = null,
    ILoggerFactory? loggerFactory = null) : INativeResourceStore
{
    private readonly DeviceStoreAccess _access = new(databases, scope, logger);

    private bool IsActiveOwner(string? owner)
    {
        var active = !string.IsNullOrWhiteSpace(owner) && Guid.TryParse(owner, out _)
            && string.Equals(owner, _access.ActiveOwner, StringComparison.Ordinal);
        if (!active)
            logger.LogWarning("Device resource operation refused a missing or changed active owner.");
        return active;
    }

    private async Task<DeviceDatabase> DatabaseAsync(string owner, CancellationToken cancellationToken) =>
        await databases.ForOwnerAsync(owner, cancellationToken).ConfigureAwait(false);

    /// <summary>Runs a read for the active owner; <paramref name="refused"/> when there is none.</summary>
    private async Task<T> ReadAsync<T>(string owner, T refused,
        Func<SqliteConnection, Task<T>> read, CancellationToken cancellationToken)
    {
        if (!IsActiveOwner(owner))
            return refused;
        await using var connection = await (await DatabaseAsync(owner, cancellationToken).ConfigureAwait(false))
            .OpenAsync(cancellationToken).ConfigureAwait(false);
        return await read(connection).ConfigureAwait(false);
    }

    private async Task<T> WriteAsync<T>(string owner, T refused,
        Func<SqliteConnection, SqliteTransaction, Task<T>> write, CancellationToken cancellationToken)
    {
        if (!IsActiveOwner(owner))
            return refused;
        return await (await DatabaseAsync(owner, cancellationToken).ConfigureAwait(false))
            .WriteAsync(write, cancellationToken).ConfigureAwait(false);
    }

    // Resources.

    public Task<IReadOnlyList<NativeResourceItem>> ListAsync(string owner, CancellationToken cancellationToken) =>
        ReadAsync<IReadOnlyList<NativeResourceItem>>(owner, [], async connection =>
        {
            var rows = await connection.QueryAsync(
                "SELECT * FROM \"LearningResource\" WHERE \"UserProfileId\" = @owner",
                DeviceRows.ReadLearningResource, cancellationToken, ("@owner", owner)).ConfigureAwait(false);
            return LearningResourceRules.OrderResourcesSmartFirst(rows)
                .Select(resource => new NativeResourceItem(
                    resource.Id, resource.Title ?? string.Empty, resource.Description, resource.Tags,
                    resource.MediaType, resource.Language, resource.IsSmartResource,
                    resource.CreatedAt, resource.UpdatedAt) { SourceKind = resource.SourceKind })
                .ToArray();
        }, cancellationToken);

    public Task<NativeResourceDetail?> GetAsync(string owner, string resourceId, CancellationToken cancellationToken) =>
        ReadAsync<NativeResourceDetail?>(owner, null, async connection =>
        {
            if (string.IsNullOrWhiteSpace(resourceId))
                return null;
            var found = await connection.FirstOrDefaultAsync(
                "SELECT * FROM \"LearningResource\" WHERE \"UserProfileId\" = @owner AND \"Id\" = @id",
                r => (Resource: DeviceRows.ReadLearningResource(r), StoredUpdatedAt: r.Str("UpdatedAt")),
                cancellationToken, ("@owner", owner), ("@id", resourceId)).ConfigureAwait(false);
            if (found.Resource is null)
                return null;
            var resource = found.Resource;
            // Only the owner's own words; a word linked twice shows once.
            var words = await connection.QueryAsync(
                """
                SELECT w.* FROM "VocabularyWord" w
                WHERE w."UserProfileId" = @owner
                  AND w."Id" IN (SELECT "VocabularyWordId" FROM "ResourceVocabularyMapping" WHERE "ResourceId" = @id)
                ORDER BY w."TargetLanguageTerm", w."Id"
                """, DeviceRows.ReadVocabularyWord, cancellationToken, ("@owner", owner), ("@id", resourceId))
                .ConfigureAwait(false);
            var rows = words.Select(word => new NativeResourceVocabularyRow(
                word.Id, NativeShownTerm.Of(word.TargetLanguageTerm), NativeShownTerm.Of(word.NativeLanguageTerm),
                word.LexicalUnitType, word.Tags, word.Language, word.Lemma, word.PartOfSpeech)).ToImmutableArray();
            var metadata = new ResourceMetadataSnapshot(resource.UpdatedAt, resource.Title, resource.Description,
                resource.Tags, found.StoredUpdatedAt);
            return new NativeResourceDetail(
                resource.Id, resource.Title ?? string.Empty, resource.Description, resource.Tags,
                resource.MediaType, resource.Language, resource.MediaUrl, resource.IsSmartResource,
                resource.CreatedAt, resource.UpdatedAt,
                !string.IsNullOrEmpty(resource.Transcript), Preview(resource.Transcript),
                !string.IsNullOrEmpty(resource.Translation), Preview(resource.Translation),
                rows.Length, metadata)
            {
                Transcript = resource.Transcript,
                Translation = resource.Translation,
                SourceKind = resource.SourceKind,
                Vocabulary = rows,
                OriginalContent = new ResourceContentSnapshot(metadata, resource.MediaType, resource.Language,
                    resource.MediaUrl, resource.Transcript, resource.Translation, resource.SourceKind),
            };
        }, cancellationToken);

    private static string? Preview(string? text) =>
        text is null ? null : text.Length > 240 ? text[..240] : text;

    public Task<ResourceMetadataUpdateResult> SaveMetadataAsync(
        string owner, string resourceId, ResourceMetadataSnapshot original,
        string title, string? description, string? tags, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(resourceId) || string.IsNullOrWhiteSpace(title) || original is null
            || string.IsNullOrEmpty(original.SqliteUpdatedAtText))
            return Task.FromResult(IsActiveOwner(owner)
                ? ResourceMetadataUpdateResult.ValidationFailed : ResourceMetadataUpdateResult.NotFoundOrForbidden);
        return SaveResourceAsync(owner, resourceId, original, null, title, description, tags, null, null, null,
            null, null, null, cancellationToken);
    }

    public Task<ResourceMetadataUpdateResult> SaveContentAsync(
        string owner, string resourceId, ResourceContentSnapshot original,
        ResourceContentUpdate content, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(resourceId) || original is null || content is null
            || string.IsNullOrWhiteSpace(content.Title) || string.IsNullOrEmpty(original.Metadata.SqliteUpdatedAtText))
            return Task.FromResult(IsActiveOwner(owner)
                ? ResourceMetadataUpdateResult.ValidationFailed : ResourceMetadataUpdateResult.NotFoundOrForbidden);
        return SaveResourceAsync(owner, resourceId, original.Metadata, original, content.Title, content.Description,
            content.Tags, content.MediaType, content.Language, content.MediaUrl, content.Transcript,
            content.Translation, content.SourceKind, cancellationToken);
    }

    /// <summary>
    /// One edit of an owned, non-smart resource that still holds the values the editor read
    /// (the stored time text and the original fields), else Conflict. Queued as a
    /// <c>row.upsert</c> of the fields it changed.
    /// </summary>
    private Task<ResourceMetadataUpdateResult> SaveResourceAsync(
        string owner, string resourceId, ResourceMetadataSnapshot metadata, ResourceContentSnapshot? content,
        string title, string? description, string? tags, string? mediaType, string? language, string? mediaUrl,
        string? transcript, string? translation, string? sourceKind, CancellationToken cancellationToken) =>
        WriteAsync(owner, ResourceMetadataUpdateResult.NotFoundOrForbidden, async (connection, transaction) =>
        {
            var updatedAt = DateTime.UtcNow;
            if (updatedAt <= metadata.UpdatedAt)
                updatedAt = metadata.UpdatedAt.AddTicks(10);
            var fields = new List<(string Column, object? Value)>
                { ("Title", title), ("Description", description), ("Tags", tags) };
            var sql = """
                UPDATE "LearningResource" SET "Title" = @title, "Description" = @description, "Tags" = @tags,
                    "UpdatedAt" = @now
                """;
            var args = new List<(string, object?)>
            {
                ("@title", title), ("@description", description), ("@tags", tags), ("@now", updatedAt),
                ("@owner", owner), ("@id", resourceId), ("@stored", metadata.SqliteUpdatedAtText),
                ("@oTitle", metadata.Title), ("@oDescription", metadata.Description), ("@oTags", metadata.Tags),
            };
            var where = """
                 WHERE "Id" = @id AND "UserProfileId" = @owner AND "IsSmartResource" = 0
                   AND "UpdatedAt" = @stored AND "Title" IS @oTitle AND "Description" IS @oDescription
                   AND "Tags" IS @oTags
                """;
            if (content is not null)
            {
                // A My Words list's language is fixed.
                if (MyWords.Is(resourceId))
                    language = content.Language;
                sql += ", \"MediaType\" = @mediaType, \"Language\" = @language, \"MediaUrl\" = @mediaUrl, "
                    + "\"Transcript\" = @transcript, \"Translation\" = @translation, \"SourceKind\" = @source";
                where += " AND \"MediaType\" IS @oMediaType AND \"Language\" IS @oLanguage AND \"MediaUrl\" IS @oMediaUrl"
                    + " AND \"Transcript\" IS @oTranscript AND \"Translation\" IS @oTranslation"
                    + " AND \"SourceKind\" IS @oSource";
                args.AddRange([
                    ("@mediaType", mediaType), ("@language", language), ("@mediaUrl", mediaUrl),
                    ("@transcript", transcript), ("@translation", translation),
                    ("@oMediaType", content.MediaType), ("@oLanguage", content.Language),
                    ("@oMediaUrl", content.MediaUrl), ("@oTranscript", content.Transcript),
                    ("@oTranslation", content.Translation), ("@source", sourceKind), ("@oSource", content.SourceKind)]);
                fields.AddRange([("MediaType", mediaType), ("Language", language), ("MediaUrl", mediaUrl),
                    ("Transcript", transcript), ("Translation", translation)]);
                // Sent only when the learner changed it (docs/sync-contract.md, "Where a resource is from").
                if (sourceKind != content.SourceKind)
                    fields.Add(("SourceKind", sourceKind));
            }
            var changed = await connection.ExecuteAsync(transaction, sql + where, cancellationToken,
                [.. args]).ConfigureAwait(false);
            if (changed == 1)
            {
                fields.Add(("UpdatedAt", updatedAt));
                await DeviceOutbox.EnqueueRowAsync(connection, transaction, owner, "LearningResource", resourceId,
                    fields, updatedAt, cancellationToken).ConfigureAwait(false);
                return ResourceMetadataUpdateResult.Success;
            }
            var smart = await connection.FirstOrDefaultAsync(transaction,
                "SELECT \"IsSmartResource\" FROM \"LearningResource\" WHERE \"Id\" = @id AND \"UserProfileId\" = @owner",
                r => (bool?)r.Bool("IsSmartResource"), cancellationToken, ("@id", resourceId), ("@owner", owner))
                .ConfigureAwait(false);
            if (smart is null)
                return ResourceMetadataUpdateResult.NotFoundOrForbidden;
            return smart.Value ? ResourceMetadataUpdateResult.SmartReadOnly : ResourceMetadataUpdateResult.Conflict;
        }, cancellationToken);

    public Task<NativeResourceCreateResult> CreateAsync(
        string owner, NativeResourceDraft draft, CancellationToken cancellationToken)
    {
        if (!IsActiveOwner(owner))
            return Task.FromResult(new NativeResourceCreateResult(NativeResourceMutationResult.NotFoundOrForbidden));
        if (draft is null || string.IsNullOrWhiteSpace(draft.Title))
            return Task.FromResult(new NativeResourceCreateResult(NativeResourceMutationResult.Invalid,
                ErrorKey: "ResourceAdd_TitleRequired"));
        var now = DateTime.UtcNow;
        var resource = new LearningResource
        {
            Id = Guid.NewGuid().ToString(), UserProfileId = owner, Title = draft.Title,
            Description = draft.Description, Tags = draft.Tags,
            MediaType = string.IsNullOrWhiteSpace(draft.MediaType) ? "Other" : draft.MediaType,
            Language = string.IsNullOrWhiteSpace(draft.Language) ? "Other" : draft.Language,
            MediaUrl = draft.MediaUrl, Transcript = draft.Transcript, Translation = draft.Translation,
            SourceKind = WordSources.Known(draft.SourceKind),
            CreatedAt = now, UpdatedAt = now,
        };
        var staged = draft.StagedVocabulary.IsDefault ? [] : draft.StagedVocabulary;
        var words = staged.Select(row => new VocabularyWord
        {
            Id = row.Id, UserProfileId = owner, TargetLanguageTerm = row.TargetTerm.Trim(),
            NativeLanguageTerm = row.NativeTerm.Trim(), Language = row.Language ?? resource.Language,
            Tags = row.Tags, Lemma = row.Lemma, PartOfSpeech = row.PartOfSpeech,
            LexicalUnitType = row.LexicalUnitType == LexicalUnitType.Unknown
                ? VocabularyClassificationRules.ClassifyHeuristic(row.TargetTerm, row.Tags)
                : row.LexicalUnitType,
            CreatedAt = now, UpdatedAt = now,
        }).ToArray();
        return CreateResourceAsync(owner, resource, words, cancellationToken);
    }

    /// <summary>The resource with its new words (each linked to it) in one write and one queued <c>resource.create</c>.</summary>
    internal Task<NativeResourceCreateResult> CreateResourceAsync(
        string owner, LearningResource resource, IReadOnlyList<VocabularyWord> words, CancellationToken cancellationToken) =>
        WriteAsync(owner, new NativeResourceCreateResult(NativeResourceMutationResult.NotFoundOrForbidden),
            async (connection, transaction) =>
                await InsertResourceAsync(connection, transaction, owner, resource, words, null, cancellationToken)
                    .ConfigureAwait(false) switch
                {
                    ResourceCreationStatus.Success => new NativeResourceCreateResult(NativeResourceMutationResult.Success, resource.Id),
                    ResourceCreationStatus.Invalid => new NativeResourceCreateResult(NativeResourceMutationResult.Invalid,
                        ErrorKey: "NativeResources_SaveInvalid"),
                    ResourceCreationStatus.AlreadyExists => new NativeResourceCreateResult(NativeResourceMutationResult.AlreadyPresent),
                    _ => new NativeResourceCreateResult(NativeResourceMutationResult.NotFoundOrForbidden),
                }, cancellationToken);

    public Task<NativeResourceMutationResult> DeleteAsync(
        string owner, string resourceId, CancellationToken cancellationToken) =>
        WriteAsync(owner, NativeResourceMutationResult.NotFoundOrForbidden, async (connection, transaction) =>
            await DeleteOwnedResourceAsync(connection, transaction, owner, resourceId, cancellationToken)
                .ConfigureAwait(false) switch
            {
                ResourceVocabularyWriteStatus.Success => NativeResourceMutationResult.Success,
                ResourceVocabularyWriteStatus.SmartReadOnly => NativeResourceMutationResult.SmartReadOnly,
                ResourceVocabularyWriteStatus.LastResource => NativeResourceMutationResult.LastResource,
                _ => NativeResourceMutationResult.NotFoundOrForbidden,
            }, cancellationToken);

    // Words in a resource (the resource form).

    public Task<IReadOnlyList<NativeResourceVocabularyRow>> SearchVocabularyAsync(
        string owner, string resourceId, string language, string query, CancellationToken cancellationToken) =>
        ReadAsync<IReadOnlyList<NativeResourceVocabularyRow>>(owner, [], async connection =>
        {
            if (string.IsNullOrWhiteSpace(language) || language.Equals("Other", StringComparison.OrdinalIgnoreCase)
                || string.IsNullOrWhiteSpace(resourceId))
                return [];
            if (!await connection.ExistsAsync(
                    "SELECT 1 FROM \"LearningResource\" WHERE \"Id\" = @id AND \"UserProfileId\" = @owner AND \"IsSmartResource\" = 0",
                    cancellationToken, ("@id", resourceId), ("@owner", owner)).ConfigureAwait(false))
                return [];
            var search = (query ?? string.Empty).ToLowerInvariant().Trim();
            var words = await connection.QueryAsync(
                """
                SELECT w.* FROM "VocabularyWord" w
                WHERE w."UserProfileId" = @owner AND w."Language" = @language
                  AND w."Id" NOT IN (SELECT "VocabularyWordId" FROM "ResourceVocabularyMapping" WHERE "ResourceId" = @resource)
                  AND (@q = '' OR instr(lower(w."TargetLanguageTerm"), @q) > 0 OR instr(lower(w."NativeLanguageTerm"), @q) > 0)
                ORDER BY (w."TargetLanguageTerm" IS NULL OR substr(lower(w."TargetLanguageTerm"), 1, length(@q)) <> @q),
                    w."TargetLanguageTerm"
                LIMIT 20
                """, DeviceRows.ReadVocabularyWord, cancellationToken,
                ("@owner", owner), ("@language", language), ("@resource", resourceId), ("@q", search))
                .ConfigureAwait(false);
            return words.Select(word => new NativeResourceVocabularyRow(
                word.Id, NativeShownTerm.Of(word.TargetLanguageTerm), NativeShownTerm.Of(word.NativeLanguageTerm),
                word.LexicalUnitType, word.Tags, word.Language, word.Lemma, word.PartOfSpeech)
            { IsExisting = true }).ToArray();
        }, cancellationToken);

    /// <summary>The owner's non-smart resource, or why not (Invalid for a blank id or language, as the shared rule).</summary>
    private static async Task<(string? Language, NativeResourceMutationResult Refusal)> EditableAsync(
        SqliteConnection connection, SqliteTransaction transaction, string owner, string resourceId,
        string? language, bool allowOther, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(resourceId)
            || language is not null && (string.IsNullOrWhiteSpace(language)
                || !allowOther && language.Equals("Other", StringComparison.OrdinalIgnoreCase)))
            return (null, NativeResourceMutationResult.Invalid);
        var row = await connection.FirstOrDefaultAsync(transaction,
            "SELECT \"Language\", \"IsSmartResource\" FROM \"LearningResource\" WHERE \"Id\" = @id AND \"UserProfileId\" = @owner",
            r => (Language: r.StrOrNull("Language"), Smart: r.Bool("IsSmartResource"), Found: true),
            cancellationToken, ("@id", resourceId), ("@owner", owner)).ConfigureAwait(false);
        if (!row.Found)
            return (null, NativeResourceMutationResult.NotFoundOrForbidden);
        if (row.Smart)
            return (null, NativeResourceMutationResult.SmartReadOnly);
        if (language is not null && row.Language != language)
            return (null, NativeResourceMutationResult.Invalid);
        return (row.Language, NativeResourceMutationResult.Success);
    }

    public Task<NativeResourceMutationResult> AttachVocabularyAsync(
        string owner, string resourceId, string wordId, string language, CancellationToken cancellationToken) =>
        WriteAsync(owner, NativeResourceMutationResult.NotFoundOrForbidden, async (connection, transaction) =>
        {
            var (_, refusal) = await EditableAsync(connection, transaction, owner, resourceId, language, false,
                cancellationToken).ConfigureAwait(false);
            if (refusal != NativeResourceMutationResult.Success)
                return refusal;
            if (!await connection.ExistsAsync(transaction,
                    "SELECT 1 FROM \"VocabularyWord\" WHERE \"Id\" = @id AND \"UserProfileId\" = @owner AND \"Language\" = @language",
                    cancellationToken, ("@id", wordId), ("@owner", owner), ("@language", language)).ConfigureAwait(false))
                return NativeResourceMutationResult.NotFoundOrForbidden;
            if (await connection.ExistsAsync(transaction,
                    "SELECT 1 FROM \"ResourceVocabularyMapping\" WHERE \"ResourceId\" = @r AND \"VocabularyWordId\" = @w",
                    cancellationToken, ("@r", resourceId), ("@w", wordId)).ConfigureAwait(false))
                return NativeResourceMutationResult.AlreadyPresent;
            await DeviceLibraryRows.LinkAsync(connection, transaction, resourceId, wordId, cancellationToken)
                .ConfigureAwait(false);
            await DeviceOutbox.EnqueueResourceLinksAsync(connection, transaction, owner, resourceId, [wordId], true,
                DateTime.UtcNow, cancellationToken).ConfigureAwait(false);
            return NativeResourceMutationResult.Success;
        }, cancellationToken);

    public Task<NativeResourceImportResult> AttachVocabularyAsync(
        string owner, string resourceId, IReadOnlyCollection<string> wordIds, CancellationToken cancellationToken) =>
        WriteAsync(owner, new NativeResourceImportResult(0, 0, NativeResourceMutationResult.NotFoundOrForbidden), async (connection, transaction) =>
        {
            var (language, refusal) = await EditableAsync(connection, transaction, owner, resourceId, null, false,
                cancellationToken).ConfigureAwait(false);
            if (refusal != NativeResourceMutationResult.Success)
                return new NativeResourceImportResult(0, wordIds.Count, refusal);
            var link = new List<string>();
            foreach (var wordId in wordIds.Distinct(StringComparer.Ordinal))
                if (await connection.ExistsAsync(transaction,
                        """
                        SELECT 1 FROM "VocabularyWord" w WHERE w."Id" = @w AND w."UserProfileId" = @owner AND w."Language" = @language
                          AND NOT EXISTS (SELECT 1 FROM "ResourceVocabularyMapping" m WHERE m."ResourceId" = @r AND m."VocabularyWordId" = w."Id")
                        """, cancellationToken, ("@w", wordId), ("@owner", owner), ("@language", language), ("@r", resourceId))
                        .ConfigureAwait(false))
                {
                    await DeviceLibraryRows.LinkAsync(connection, transaction, resourceId, wordId, cancellationToken).ConfigureAwait(false);
                    link.Add(wordId);
                }
            if (link.Count > 0)
                await DeviceOutbox.EnqueueResourceLinksAsync(connection, transaction, owner, resourceId, link, true,
                    DateTime.UtcNow, cancellationToken).ConfigureAwait(false);
            return new NativeResourceImportResult(link.Count, wordIds.Count - link.Count, NativeResourceMutationResult.Success);
        }, cancellationToken);

    public Task<NativeResourceMutationResult> CreateVocabularyAsync(
        string owner, string resourceId, NativeResourceVocabularyRow word, string language,
        CancellationToken cancellationToken) =>
        WriteAsync(owner, NativeResourceMutationResult.NotFoundOrForbidden, async (connection, transaction) =>
        {
            if (word is null || string.IsNullOrWhiteSpace(word.TargetTerm))
                return NativeResourceMutationResult.Invalid;
            var (_, refusal) = await EditableAsync(connection, transaction, owner, resourceId, language, false,
                cancellationToken).ConfigureAwait(false);
            if (refusal != NativeResourceMutationResult.Success)
                return refusal;
            var term = word.TargetTerm.Trim();
            // Only the learner's own words in the resource count.
            if (await connection.ExistsAsync(transaction,
                    """
                    SELECT 1 FROM "ResourceVocabularyMapping" m JOIN "VocabularyWord" w ON w."Id" = m."VocabularyWordId"
                    WHERE m."ResourceId" = @r AND w."UserProfileId" = @owner AND lower(w."TargetLanguageTerm") = lower(@term)
                    """, cancellationToken, ("@r", resourceId), ("@owner", owner), ("@term", term)).ConfigureAwait(false))
                return NativeResourceMutationResult.AlreadyPresent;
            await AttachNewOrReusedAsync(connection, transaction, owner, resourceId, ToWord(word, owner), term,
                language, null, cancellationToken).ConfigureAwait(false);
            return NativeResourceMutationResult.Success;
        }, cancellationToken);

    public Task<NativeResourceImportResult> ImportVocabularyAsync(
        string owner, string resourceId, string? language, IReadOnlyList<NativeResourceVocabularyRow> words,
        CancellationToken cancellationToken) =>
        WriteAsync(owner, new NativeResourceImportResult(0, 0, NativeResourceMutationResult.NotFoundOrForbidden),
            async (connection, transaction) =>
            {
                if (words is null)
                    return new NativeResourceImportResult(0, 0, NativeResourceMutationResult.Invalid);
                var (_, refusal) = await EditableAsync(connection, transaction, owner, resourceId, language, true,
                    cancellationToken).ConfigureAwait(false);
                if (refusal != NativeResourceMutationResult.Success)
                    return new NativeResourceImportResult(0, 0, refusal);
                var attached = await connection.QueryAsync(transaction,
                    """
                    SELECT w."TargetLanguageTerm" FROM "VocabularyWord" w
                    WHERE w."UserProfileId" = @owner
                      AND w."Id" IN (SELECT "VocabularyWordId" FROM "ResourceVocabularyMapping" WHERE "ResourceId" = @r)
                    """, r => r.StrOrNull("TargetLanguageTerm"), cancellationToken, ("@owner", owner), ("@r", resourceId))
                    .ConfigureAwait(false);
                var seen = attached.Where(term => term is not null).Select(term => term!.Trim())
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                var linked = new List<string>();
                int added = 0, skipped = 0, created = 0, existing = 0;
                foreach (var candidate in words)
                {
                    var target = candidate.TargetTerm?.Trim();
                    if (string.IsNullOrWhiteSpace(target) || !seen.Add(target))
                    {
                        skipped++;
                        continue;
                    }
                    var wordLanguage = string.IsNullOrWhiteSpace(candidate.Language) ? language : candidate.Language;
                    var isNew = await AttachNewOrReusedAsync(connection, transaction, owner, resourceId,
                        ToWord(candidate, owner), target, wordLanguage, linked, cancellationToken).ConfigureAwait(false);
                    if (isNew) created++; else existing++;
                    added++;
                }
                // The reused words go as one link change; each new word went with its own create.
                if (linked.Count > 0)
                    await DeviceOutbox.EnqueueResourceLinksAsync(connection, transaction, owner, resourceId, linked, true,
                        DateTime.UtcNow, cancellationToken).ConfigureAwait(false);
                // A word of another language belongs in that language's list.
                if (MyWords.Is(resourceId))
                    await DeviceMyWords.EnsureAsync(connection, transaction, owner, await connection.QueryAsync(transaction,
                        "SELECT \"VocabularyWordId\" FROM \"ResourceVocabularyMapping\" WHERE \"ResourceId\" = @r",
                        r => r.Str("VocabularyWordId"), cancellationToken, ("@r", resourceId)).ConfigureAwait(false), null,
                        cancellationToken).ConfigureAwait(false);
                return new NativeResourceImportResult(added, skipped, NativeResourceMutationResult.Success)
                {
                    CreatedCount = created, ExistingLinkedCount = existing,
                };
            }, cancellationToken);


    public Task<NativeResourceMutationResult> RemoveVocabularyAsync(
        string owner, string resourceId, string wordId, CancellationToken cancellationToken) =>
        WriteAsync(owner, NativeResourceMutationResult.NotFoundOrForbidden, async (connection, transaction) =>
        {
            var (language, refusal) = await EditableAsync(connection, transaction, owner, resourceId, null, false,
                cancellationToken).ConfigureAwait(false);
            if (refusal != NativeResourceMutationResult.Success)
                return refusal;
            if (MyWords.Is(resourceId)
                && await DeviceMyWords.CountOnlyInAsync(connection, transaction, owner, resourceId, wordId, cancellationToken)
                    .ConfigureAwait(false) > 0)
                return NativeResourceMutationResult.LastResource;
            // Only a link to the learner's own word.
            var removed = await connection.ExecuteAsync(transaction,
                """
                DELETE FROM "ResourceVocabularyMapping" WHERE "ResourceId" = @r AND "VocabularyWordId" = @w
                  AND EXISTS (SELECT 1 FROM "VocabularyWord" WHERE "Id" = @w AND "UserProfileId" = @owner)
                """, cancellationToken, ("@r", resourceId), ("@w", wordId), ("@owner", owner)).ConfigureAwait(false);
            if (removed == 0)
                return NativeResourceMutationResult.NotFoundOrForbidden;
            await DeviceOutbox.EnqueueResourceLinksAsync(connection, transaction, owner, resourceId, [wordId], false,
                DateTime.UtcNow, cancellationToken).ConfigureAwait(false);
            await DeviceMyWords.EnsureAsync(connection, transaction, owner, [wordId], language, cancellationToken)
                .ConfigureAwait(false);
            return NativeResourceMutationResult.Success;
        }, cancellationToken);

    // A new word is recorded to the owner who creates it; an existing one keeps its own.
    private static VocabularyWord ToWord(NativeResourceVocabularyRow row, string owner) => new()
    {
        Id = row.Id, UserProfileId = owner, TargetLanguageTerm = row.TargetTerm, NativeLanguageTerm = row.NativeTerm,
        LexicalUnitType = row.LexicalUnitType, Language = row.Language, Lemma = row.Lemma, Tags = row.Tags,
        PartOfSpeech = row.PartOfSpeech,
    };

    /// <summary>An imported video: a new resource with no words (one <c>resource.create</c>).</summary>
    public Task<NativeResourceCreateResult> SaveVideoResourceAsync(
        string owner, LearningResource resource, CancellationToken cancellationToken)
    {
        if (!IsActiveOwner(owner) || resource is null || string.IsNullOrWhiteSpace(resource.Title))
            return Task.FromResult(new NativeResourceCreateResult(NativeResourceMutationResult.Invalid));
        var now = DateTime.UtcNow;
        resource.Id = Guid.NewGuid().ToString();
        resource.UserProfileId = owner;
        resource.CreatedAt = now;
        resource.UpdatedAt = now;
        return CreateResourceAsync(owner, resource, [], cancellationToken);
    }

    public Task<string?> GetOwnerTargetLanguageAsync(string owner, CancellationToken cancellationToken) =>
        ReadAsync<string?>(owner, null, connection => connection.FirstOrDefaultAsync(
            "SELECT \"TargetLanguage\" FROM \"UserProfile\" WHERE \"Id\" = @owner",
            r => r.StrOrNull("TargetLanguage"), cancellationToken, ("@owner", owner)), cancellationToken);
}
