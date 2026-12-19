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
    IOwnerBoundNativeAiGateway? gateway = null) : INativeResourceStore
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
            return LearningResourceRepository.OrderResourcesSmartFirst(rows)
                .Select(resource => new NativeResourceItem(
                    resource.Id, resource.Title ?? string.Empty, resource.Description, resource.Tags,
                    resource.MediaType, resource.Language, resource.IsSmartResource,
                    resource.CreatedAt, resource.UpdatedAt))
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
                Vocabulary = rows,
                OriginalContent = new ResourceContentSnapshot(metadata, resource.MediaType, resource.Language,
                    resource.MediaUrl, resource.Transcript, resource.Translation),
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
            null, null, cancellationToken);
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
            content.Translation, cancellationToken);
    }

    /// <summary>
    /// One edit of an owned, non-smart resource that still holds the values the editor read
    /// (the stored time text and the original fields), else Conflict. Queued as a
    /// <c>row.upsert</c> of the fields it changed.
    /// </summary>
    private Task<ResourceMetadataUpdateResult> SaveResourceAsync(
        string owner, string resourceId, ResourceMetadataSnapshot metadata, ResourceContentSnapshot? content,
        string title, string? description, string? tags, string? mediaType, string? language, string? mediaUrl,
        string? transcript, string? translation, CancellationToken cancellationToken) =>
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
                sql += ", \"MediaType\" = @mediaType, \"Language\" = @language, \"MediaUrl\" = @mediaUrl, "
                    + "\"Transcript\" = @transcript, \"Translation\" = @translation";
                where += " AND \"MediaType\" IS @oMediaType AND \"Language\" IS @oLanguage AND \"MediaUrl\" IS @oMediaUrl"
                    + " AND \"Transcript\" IS @oTranscript AND \"Translation\" IS @oTranslation";
                args.AddRange([
                    ("@mediaType", mediaType), ("@language", language), ("@mediaUrl", mediaUrl),
                    ("@transcript", transcript), ("@translation", translation),
                    ("@oMediaType", content.MediaType), ("@oLanguage", content.Language),
                    ("@oMediaUrl", content.MediaUrl), ("@oTranscript", content.Transcript),
                    ("@oTranslation", content.Translation)]);
                fields.AddRange([("MediaType", mediaType), ("Language", language), ("MediaUrl", mediaUrl),
                    ("Transcript", transcript), ("Translation", translation)]);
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
            CreatedAt = now, UpdatedAt = now,
        };
        var staged = draft.StagedVocabulary.IsDefault ? [] : draft.StagedVocabulary;
        var words = staged.Select(row => new VocabularyWord
        {
            Id = row.Id, UserProfileId = owner, TargetLanguageTerm = row.TargetTerm.Trim(),
            NativeLanguageTerm = row.NativeTerm.Trim(), Language = row.Language ?? resource.Language,
            Tags = row.Tags, Lemma = row.Lemma, PartOfSpeech = row.PartOfSpeech,
            LexicalUnitType = row.LexicalUnitType == LexicalUnitType.Unknown
                ? VocabularyClassificationBackfillService.ClassifyHeuristic(row.TargetTerm, row.Tags)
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
            {
                if (words.Any(word => string.IsNullOrWhiteSpace(word.Id) || string.IsNullOrWhiteSpace(word.TargetLanguageTerm))
                    || words.Select(word => word.Id).Distinct(StringComparer.Ordinal).Count() != words.Count
                    || words.Select(word => word.TargetLanguageTerm!.Trim())
                        .Distinct(StringComparer.OrdinalIgnoreCase).Count() != words.Count)
                    return new NativeResourceCreateResult(NativeResourceMutationResult.Invalid,
                        ErrorKey: "NativeResources_SaveInvalid");
                if (!await connection.ExistsAsync(transaction, "SELECT 1 FROM \"UserProfile\" WHERE \"Id\" = @owner",
                        cancellationToken, ("@owner", owner)).ConfigureAwait(false))
                    return new NativeResourceCreateResult(NativeResourceMutationResult.NotFoundOrForbidden);
                if (await connection.ExistsAsync(transaction, "SELECT 1 FROM \"LearningResource\" WHERE \"Id\" = @id",
                        cancellationToken, ("@id", resource.Id)).ConfigureAwait(false))
                    return new NativeResourceCreateResult(NativeResourceMutationResult.AlreadyPresent);
                foreach (var word in words)
                    if (await connection.ExistsAsync(transaction, "SELECT 1 FROM \"VocabularyWord\" WHERE \"Id\" = @id",
                            cancellationToken, ("@id", word.Id)).ConfigureAwait(false))
                        return new NativeResourceCreateResult(NativeResourceMutationResult.AlreadyPresent);
                if (resource.Tags?.Contains("starter", StringComparison.OrdinalIgnoreCase) == true
                    && await connection.ExistsAsync(transaction,
                        """
                        SELECT 1 FROM "LearningResource" WHERE "UserProfileId" = @owner AND "Language" IS @language
                          AND "Tags" LIKE '%starter%'
                        """, cancellationToken, ("@owner", owner), ("@language", resource.Language)).ConfigureAwait(false))
                    return new NativeResourceCreateResult(NativeResourceMutationResult.AlreadyPresent);

                await connection.ExecuteAsync(transaction,
                    """
                    INSERT INTO "LearningResource" ("Id", "SkillID", "IsSmartResource", "CreatedAt", "UpdatedAt",
                        "UserProfileId", "Title", "Description", "MediaType", "MediaUrl", "Transcript", "Translation",
                        "Language", "Tags")
                    VALUES (@id, @skill, 0, @created, @updated, @owner, @title, @description, @mediaType, @mediaUrl,
                        @transcript, @translation, @language, @tags)
                    """, cancellationToken,
                    ("@id", resource.Id), ("@skill", resource.SkillID), ("@created", resource.CreatedAt),
                    ("@updated", resource.UpdatedAt), ("@owner", owner), ("@title", resource.Title),
                    ("@description", resource.Description), ("@mediaType", resource.MediaType),
                    ("@mediaUrl", resource.MediaUrl), ("@transcript", resource.Transcript),
                    ("@translation", resource.Translation), ("@language", resource.Language),
                    ("@tags", resource.Tags)).ConfigureAwait(false);
                foreach (var word in words)
                {
                    await DeviceLibraryRows.InsertWordAsync(connection, transaction, word, cancellationToken)
                        .ConfigureAwait(false);
                    await DeviceLibraryRows.LinkAsync(connection, transaction, resource.Id, word.Id, cancellationToken)
                        .ConfigureAwait(false);
                }
                await DeviceOutbox.EnqueueResourceCreateAsync(connection, transaction, owner, resource.Id,
                    DeviceLibraryRows.ResourceFields(resource),
                    words.Select(word => (word.Id, DeviceLibraryRows.WordFields(word))).ToList(), null,
                    resource.CreatedAt, cancellationToken).ConfigureAwait(false);
                return new NativeResourceCreateResult(NativeResourceMutationResult.Success, resource.Id);
            }, cancellationToken);

    public Task<NativeResourceMutationResult> DeleteAsync(
        string owner, string resourceId, CancellationToken cancellationToken) =>
        WriteAsync(owner, NativeResourceMutationResult.NotFoundOrForbidden, async (connection, transaction) =>
        {
            if (string.IsNullOrWhiteSpace(resourceId))
                return NativeResourceMutationResult.NotFoundOrForbidden;
            var smart = await connection.FirstOrDefaultAsync(transaction,
                "SELECT \"IsSmartResource\" FROM \"LearningResource\" WHERE \"Id\" = @id AND \"UserProfileId\" = @owner",
                r => (bool?)r.Bool("IsSmartResource"), cancellationToken, ("@id", resourceId), ("@owner", owner))
                .ConfigureAwait(false);
            if (smart is null)
                return NativeResourceMutationResult.NotFoundOrForbidden;
            if (smart.Value)
                return NativeResourceMutationResult.SmartReadOnly;
            // Its links go; its words stay, with their progress and history.
            await connection.ExecuteAsync(transaction,
                "DELETE FROM \"ResourceVocabularyMapping\" WHERE \"ResourceId\" = @id", cancellationToken,
                ("@id", resourceId)).ConfigureAwait(false);
            await connection.ExecuteAsync(transaction,
                "DELETE FROM \"LearningResource\" WHERE \"Id\" = @id AND \"UserProfileId\" = @owner", cancellationToken,
                ("@id", resourceId), ("@owner", owner)).ConfigureAwait(false);
            await DeviceOutbox.EnqueueResourceDeleteAsync(connection, transaction, owner, resourceId, DateTime.UtcNow,
                cancellationToken).ConfigureAwait(false);
            return NativeResourceMutationResult.Success;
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
                return new NativeResourceImportResult(added, skipped, NativeResourceMutationResult.Success)
                {
                    CreatedCount = created, ExistingLinkedCount = existing,
                };
            }, cancellationToken);

    /// <summary>
    /// Links the learner's word with these terms and language to the resource, or makes it. A reused
    /// word's ID is added to <paramref name="linkedExisting"/> (the caller queues one link change; null
    /// for a single add, which queues its own); a new word is queued with
    /// its own <c>vocabulary.create</c> naming the resource. True when the word is new.
    /// </summary>
    private static async Task<bool> AttachNewOrReusedAsync(SqliteConnection connection, SqliteTransaction transaction,
        string owner, string resourceId, VocabularyWord word, string target, string? language,
        List<string>? linkedExisting, CancellationToken cancellationToken)
    {
        var reusable = await connection.FirstOrDefaultAsync(transaction,
            """
            SELECT "Id" FROM "VocabularyWord"
            WHERE "UserProfileId" = @owner AND "TargetLanguageTerm" = @term AND "Language" IS @language
            ORDER BY "Id" LIMIT 1
            """, r => r.Str("Id"), cancellationToken, ("@owner", owner), ("@term", target), ("@language", language))
            .ConfigureAwait(false);
        var now = DateTime.UtcNow;
        if (reusable is null)
        {
            word.Id = Guid.NewGuid().ToString();
            word.UserProfileId = owner;
            word.TargetLanguageTerm = target;
            word.NativeLanguageTerm = word.NativeLanguageTerm?.Trim() ?? string.Empty;
            word.Language = language;
            word.CreatedAt = now;
            word.UpdatedAt = now;
            if (word.LexicalUnitType == LexicalUnitType.Unknown)
                word.LexicalUnitType = VocabularyClassificationBackfillService.ClassifyHeuristic(target, word.Tags);
            await DeviceLibraryRows.InsertWordAsync(connection, transaction, word, cancellationToken).ConfigureAwait(false);
            await DeviceLibraryRows.LinkAsync(connection, transaction, resourceId, word.Id, cancellationToken)
                .ConfigureAwait(false);
            await DeviceOutbox.EnqueueVocabularyCreateAsync(connection, transaction, owner, word.Id,
                DeviceLibraryRows.WordFields(word), [resourceId], now, cancellationToken).ConfigureAwait(false);
            return true;
        }
        await DeviceLibraryRows.LinkAsync(connection, transaction, resourceId, reusable, cancellationToken)
            .ConfigureAwait(false);
        if (linkedExisting is not null)
            linkedExisting.Add(reusable);
        else
            await DeviceOutbox.EnqueueResourceLinksAsync(connection, transaction, owner, resourceId, [reusable], true, now,
                cancellationToken).ConfigureAwait(false);
        return false;
    }

    public Task<NativeResourceMutationResult> RemoveVocabularyAsync(
        string owner, string resourceId, string wordId, CancellationToken cancellationToken) =>
        WriteAsync(owner, NativeResourceMutationResult.NotFoundOrForbidden, async (connection, transaction) =>
        {
            var (_, refusal) = await EditableAsync(connection, transaction, owner, resourceId, null, false,
                cancellationToken).ConfigureAwait(false);
            if (refusal != NativeResourceMutationResult.Success)
                return refusal;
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
