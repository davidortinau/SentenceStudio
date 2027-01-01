using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Scriban;
using SentenceStudio.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Data.Stores;
using SentenceStudio.DeviceData;
using SentenceStudio.DeviceData.Sync;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;
using static SentenceStudio.Native.Device.Library.DeviceLibraryWrites;
using DeviceLibraryRows = SentenceStudio.Native.Device.Library.DeviceLibraryRows;
using DeviceMyWords = SentenceStudio.Native.Device.Library.DeviceMyWords;

namespace SentenceStudio.Native.Device.Stores;

// The resource calls the shared Razor pages and AppLib services make (ILearningResourceAppStore),
// on the owner's device database. Every read and write is the owner's (an explicit owner, else
// the signed-in learner; none reads and writes nothing, logged). Each write is one transaction
// that queues its sync change. A smart list is the server's: the device never fills, edits or
// deletes one.
public sealed partial class DeviceLearningResourceStore
{
    private async Task<T> ReadAsync<T>(string? userProfileId, string operation, T refused,
        Func<SqliteConnection, string, Task<T>> read, CancellationToken cancellationToken)
    {
        var owner = _access.Resolve(userProfileId);
        await using var connection = await _access.OpenAsync(owner, operation, cancellationToken).ConfigureAwait(false);
        if (connection is null)
            return refused;
        return await read(connection, owner).ConfigureAwait(false);
    }

    private async Task<T> WriteAsync<T>(string? userProfileId, string operation, T refused,
        Func<SqliteConnection, SqliteTransaction, string, Task<T>> write, CancellationToken cancellationToken)
    {
        var owner = _access.Resolve(userProfileId);
        var database = await _access.DatabaseAsync(owner, operation, cancellationToken).ConfigureAwait(false);
        if (database is null)
            return refused;
        return await database.WriteAsync((connection, transaction) => write(connection, transaction, owner),
            cancellationToken).ConfigureAwait(false);
    }

    // Resources.

    public Task<List<LearningResource>> GetAllResourcesLightweightAsync(
        string filterType = null!, List<string> filterLanguages = null!, string? userProfileId = null) =>
        ReadAsync(userProfileId, nameof(GetAllResourcesLightweightAsync), new List<LearningResource>(),
            async (connection, owner) =>
            {
                var type = !string.IsNullOrEmpty(filterType) && filterType != "All" ? filterType : null;
                var list = await connection.QueryAsync(
                    """
                    SELECT * FROM "LearningResource" WHERE "UserProfileId" = @owner AND (@type IS NULL OR "MediaType" = @type)
                    ORDER BY "UpdatedAt" DESC, "CreatedAt" DESC
                    """, DeviceRows.ReadLearningResource, default, ("@owner", owner), ("@type", type))
                    .ConfigureAwait(false);
                if (filterLanguages is { Count: > 0 })
                    list = list.Where(resource => filterLanguages.Contains(resource.Language)).ToList();
                return LearningResourceRules.OrderResourcesSmartFirst(list);
            }, default);

    public Task<bool> StarterResourceExistsAsync(string? targetLanguage = null, string? userProfileId = null) =>
        ReadAsync(userProfileId, nameof(StarterResourceExistsAsync), false, (connection, owner) =>
            connection.ExistsAsync(
                """
                SELECT 1 FROM "LearningResource" WHERE "UserProfileId" = @owner AND "Tags" LIKE '%starter%'
                  AND (@language IS NULL OR "Language" = @language)
                """, default, ("@owner", owner),
                ("@language", string.IsNullOrEmpty(targetLanguage) ? null : targetLanguage)), default);

    public Task<List<LearningResource>> GetResourcesForVocabularyWordAsync(string wordId, string? userProfileId = null) =>
        ReadAsync(userProfileId, nameof(GetResourcesForVocabularyWordAsync), new List<LearningResource>(),
            (connection, owner) => connection.QueryAsync(
                """
                SELECT r.* FROM "LearningResource" r
                WHERE r."UserProfileId" = @owner
                  AND r."Id" IN (SELECT m."ResourceId" FROM "ResourceVocabularyMapping" m
                                 JOIN "VocabularyWord" w ON w."Id" = m."VocabularyWordId"
                                 WHERE m."VocabularyWordId" = @word AND w."UserProfileId" = @owner)
                """, DeviceRows.ReadLearningResource, default, ("@owner", owner), ("@word", wordId ?? string.Empty)),
            default);

    public Task<List<LearningResource>> SearchResourcesAsync(string query) =>
        ReadAsync(null, nameof(SearchResourcesAsync), new List<LearningResource>(),
            (connection, owner) => connection.QueryAsync(
                """
                SELECT * FROM "LearningResource" WHERE "UserProfileId" = @owner
                  AND (instr("Title", @q) > 0 OR instr("Description", @q) > 0 OR instr("Tags", @q) > 0
                       OR instr("Language", @q) > 0)
                """, DeviceRows.ReadLearningResource, default, ("@owner", owner), ("@q", query ?? string.Empty)),
            default);

    /// <summary>
    /// Creates or updates the owner's resource and links the owner's words listed in its
    /// <see cref="LearningResource.Vocabulary"/>; a link is never removed here. A new resource is
    /// queued as <c>resource.create</c>; an edit as a <c>row.upsert</c> of its fields and a
    /// <c>resource.link</c> of the words it adds. Empty, logged, for another learner's resource,
    /// a smart list, or a listed word that is not the owner's.
    /// </summary>
    public Task<string> SaveResourceAsync(LearningResource resource, string? userProfileId = null) =>
        WriteAsync(userProfileId, nameof(SaveResourceAsync), string.Empty, async (connection, transaction, owner) =>
        {
            if (resource is null)
                return string.Empty;
            var wordIds = (resource.Vocabulary ?? []).Select(word => word.Id).Where(id => !string.IsNullOrWhiteSpace(id))
                .Distinct(StringComparer.Ordinal).ToList();
            if (wordIds.Count > 0 && await OwnedCountAsync(connection, transaction, owner, wordIds).ConfigureAwait(false)
                != wordIds.Count)
            {
                logger.LogWarning("SaveResourceAsync refused a resource containing missing or unowned vocabulary.");
                return string.Empty;
            }
            if (string.IsNullOrWhiteSpace(resource.Id))
                resource.Id = Guid.NewGuid().ToString();
            var stored = await connection.FirstOrDefaultAsync(transaction,
                "SELECT \"UserProfileId\", \"IsSmartResource\", \"Language\", \"SourceKind\", \"MediaType\" FROM \"LearningResource\" WHERE \"Id\" = @id",
                r => (Owner: r.StrOrNull("UserProfileId"), Smart: r.Bool("IsSmartResource"),
                    Language: r.StrOrNull("Language"), SourceKind: r.StrOrNull("SourceKind"), MediaType: r.StrOrNull("MediaType"), Found: true),
                default, ("@id", resource.Id)).ConfigureAwait(false);
            var now = DateTime.UtcNow;
            if (!stored.Found)
            {
                resource.UserProfileId = owner;
                if (resource.CreatedAt == default)
                    resource.CreatedAt = now;
                resource.UpdatedAt = now;
                var status = await InsertResourceAsync(connection, transaction, owner, resource, [], wordIds, default)
                    .ConfigureAwait(false);
                if (status != ResourceCreationStatus.Success)
                {
                    logger.LogWarning("SaveResourceAsync could not create the resource: {Status}.", status);
                    return string.Empty;
                }
                return resource.Id;
            }
            if (stored.Owner != owner || stored.Smart)
            {
                logger.LogWarning("SaveResourceAsync refused an unowned resource or a smart list.");
                return string.Empty;
            }
            resource.UserProfileId = owner;
            resource.UpdatedAt = now;
            // A My Words list's language is fixed.
            if (MyWords.Is(resource.Id))
                resource.Language = stored.Language;
            // Written and sent only when the learner changed it here (LearningResource.SourceKindChosen).
            var source = resource.SourceKindChosen ? WordSources.Known(resource.SourceKind) : stored.SourceKind;
            resource.SourceKind = source;
            var fields = DeviceLibraryRows.ResourceFields(resource);
            if (resource.MediaType == stored.MediaType)
                fields = [.. fields.Where(field => field.Column != "MediaType")];
            if (source != stored.SourceKind)
                fields = [.. fields, ("SourceKind", source)];
            await connection.ExecuteAsync(transaction,
                """
                UPDATE "LearningResource" SET "Title" = @title, "Description" = @description, "MediaType" = @mediaType,
                    "MediaUrl" = @mediaUrl, "Transcript" = @transcript, "Translation" = @translation,
                    "Language" = @language, "Tags" = @tags, "SkillID" = @skill, "SourceKind" = @source,
                    "UpdatedAt" = @now
                WHERE "Id" = @id AND "UserProfileId" = @owner
                """, default, ("@title", resource.Title), ("@description", resource.Description),
                ("@mediaType", resource.MediaType), ("@mediaUrl", resource.MediaUrl),
                ("@transcript", resource.Transcript), ("@translation", resource.Translation),
                ("@language", resource.Language), ("@tags", resource.Tags), ("@skill", resource.SkillID),
                ("@source", source), ("@now", now), ("@id", resource.Id), ("@owner", owner)).ConfigureAwait(false);
            await DeviceOutbox.EnqueueRowAsync(connection, transaction, owner, "LearningResource", resource.Id,
                fields, now, default).ConfigureAwait(false);
            await LinkWordsAsync(connection, transaction, owner, resource.Id, wordIds, now).ConfigureAwait(false);
            resource.SourceKindChosen = false;
            return resource.Id;
        }, default);

    public Task<ResourceCreationResult> CreateOwnedResourceWithVocabularyAsync(
        LearningResource resource, IReadOnlyList<VocabularyWord> words, string userProfileId,
        CancellationToken cancellationToken = default, bool triggerSync = true)
    {
        if (string.IsNullOrWhiteSpace(userProfileId))
        {
            logger.LogWarning("CreateOwnedResourceWithVocabularyAsync refused an absent owner.");
            return Task.FromResult(new ResourceCreationResult(ResourceCreationStatus.NotFoundOrForbidden));
        }
        if (resource is null || words is null || resource.IsSmartResource || string.IsNullOrWhiteSpace(resource.Id)
            || string.IsNullOrWhiteSpace(resource.Title) || resource.Vocabulary.Count != 0
            || resource.VocabularyMappings.Count != 0)
            return Task.FromResult(new ResourceCreationResult(ResourceCreationStatus.Invalid));
        // The device's outbox is its sync: triggerSync has nothing to ask for here.
        return WriteAsync(userProfileId, nameof(CreateOwnedResourceWithVocabularyAsync),
            new ResourceCreationResult(ResourceCreationStatus.NotFoundOrForbidden), async (connection, transaction, owner) =>
            {
                var now = DateTime.UtcNow;
                resource.UserProfileId = owner;
                resource.CreatedAt = now;
                resource.UpdatedAt = now;
                foreach (var word in words)
                {
                    word.UserProfileId = owner;
                    // The language-filtered word search only sees words that carry a language.
                    if (string.IsNullOrWhiteSpace(word.Language)
                        && !string.IsNullOrWhiteSpace(resource.Language)
                        && !resource.Language.Equals("Other", StringComparison.OrdinalIgnoreCase))
                        word.Language = resource.Language;
                    word.CreatedAt = now;
                    word.UpdatedAt = now;
                }
                var status = await InsertResourceAsync(connection, transaction, owner, resource, words, null,
                    cancellationToken).ConfigureAwait(false);
                return status == ResourceCreationStatus.Success
                    ? new ResourceCreationResult(status, resource.Id)
                    : new ResourceCreationResult(status);
            }, cancellationToken);
    }

    /// <summary>
    /// Deletes the owner's resource and its links (its words stay, with their history; one that was
    /// in no other resource goes into My Words). 1 when deleted; 0, logged, for a missing or unowned
    /// resource, a smart list (the server's), or My Words while it is a word's only resource.
    /// </summary>
    public Task<int> DeleteResourceAsync(
        LearningResource resource, string? userProfileId = null, bool allowSmartResource = true, bool triggerSync = true) =>
        WriteAsync(userProfileId, nameof(DeleteResourceAsync), 0, async (connection, transaction, owner) =>
        {
            var status = await DeleteOwnedResourceAsync(connection, transaction, owner, resource?.Id ?? string.Empty, default)
                .ConfigureAwait(false);
            if (status == ResourceVocabularyWriteStatus.Success)
                return 1;
            logger.LogWarning("DeleteResourceAsync refused a resource: {Status}.", status);
            return 0;
        }, default);

    public Task<bool> AddVocabularyToResourceAsync(string resourceId, string vocabularyWordId, string? userProfileId = null) =>
        WriteAsync(userProfileId, nameof(AddVocabularyToResourceAsync), false, async (connection, transaction, owner) =>
        {
            if (!await EditableResourceAsync(connection, transaction, owner, resourceId).ConfigureAwait(false)
                || await OwnedCountAsync(connection, transaction, owner, [vocabularyWordId]).ConfigureAwait(false) != 1)
            {
                logger.LogWarning("AddVocabularyToResourceAsync refused a missing or unowned resource/vocabulary pair.");
                return false;
            }
            return await LinkWordsAsync(connection, transaction, owner, resourceId, [vocabularyWordId], DateTime.UtcNow)
                .ConfigureAwait(false) > 0;
        }, default);

    public Task<bool> RemoveVocabularyFromResourceAsync(string resourceId, string vocabularyWordId, string? userProfileId = null) =>
        WriteAsync(userProfileId, nameof(RemoveVocabularyFromResourceAsync), false, async (connection, transaction, owner) =>
        {
            if (!await EditableResourceAsync(connection, transaction, owner, resourceId).ConfigureAwait(false))
            {
                logger.LogWarning("RemoveVocabularyFromResourceAsync refused a missing or unowned resource, or a smart list.");
                return false;
            }
            if (MyWords.Is(resourceId) && await DeviceMyWords.CountOnlyInAsync(connection, transaction, owner, resourceId,
                    vocabularyWordId, default).ConfigureAwait(false) > 0)
            {
                logger.LogWarning("RemoveVocabularyFromResourceAsync refused to take a word out of its only resource, My Words.");
                return false;
            }
            var language = await connection.FirstOrDefaultAsync(transaction,
                "SELECT \"Language\" FROM \"LearningResource\" WHERE \"Id\" = @id", r => r.StrOrNull("Language"), default,
                ("@id", resourceId)).ConfigureAwait(false);
            // Only a link to the owner's own word.
            var removed = await connection.ExecuteAsync(transaction,
                """
                DELETE FROM "ResourceVocabularyMapping" WHERE "ResourceId" = @r AND "VocabularyWordId" = @w
                  AND EXISTS (SELECT 1 FROM "VocabularyWord" WHERE "Id" = @w AND "UserProfileId" = @owner)
                """, default, ("@r", resourceId), ("@w", vocabularyWordId), ("@owner", owner)).ConfigureAwait(false);
            if (removed == 0)
            {
                logger.LogWarning("RemoveVocabularyFromResourceAsync refused a missing or unowned resource/vocabulary pair.");
                return false;
            }
            await DeviceOutbox.EnqueueResourceLinksAsync(connection, transaction, owner, resourceId, [vocabularyWordId],
                false, DateTime.UtcNow, default).ConfigureAwait(false);
            await DeviceMyWords.EnsureAsync(connection, transaction, owner, [vocabularyWordId], language, default)
                .ConfigureAwait(false);
            return true;
        }, default);

    public Task<bool> EnsureWordsHaveResourceAsync(IReadOnlyCollection<string> wordIds, string? userProfileId = null,
        string? resourceLanguage = null) =>
        WriteAsync(userProfileId, nameof(EnsureWordsHaveResourceAsync), false, async (connection, transaction, owner) =>
        {
            await DeviceMyWords.EnsureAsync(connection, transaction, owner, wordIds ?? [], resourceLanguage, default).ConfigureAwait(false);
            return true;
        }, default);

    public Task<int> CountWordsOnlyInResourceAsync(string resourceId, string? wordId = null, string? userProfileId = null) =>
        ReadAsync(userProfileId, nameof(CountWordsOnlyInResourceAsync), 0, (connection, owner) =>
            DeviceMyWords.CountOnlyInAsync(connection, null, owner, resourceId ?? string.Empty, wordId, default), default);

    /// <summary>Links the owner's words to the owner's resource; false when the resource is a smart list or a word is not the owner's.</summary>
    public Task<bool> BulkAssociateWordsWithResourceAsync(
        string resourceId, List<string> vocabularyWordIds, string? userProfileId = null) =>
        WriteAsync(userProfileId, nameof(BulkAssociateWordsWithResourceAsync), false, async (connection, transaction, owner) =>
        {
            var ids = (vocabularyWordIds ?? []).Distinct(StringComparer.Ordinal).ToList();
            if (ids.Any(string.IsNullOrWhiteSpace)
                || !await EditableResourceAsync(connection, transaction, owner, resourceId).ConfigureAwait(false)
                || await OwnedCountAsync(connection, transaction, owner, ids).ConfigureAwait(false) != ids.Count)
            {
                logger.LogWarning("BulkAssociateWordsWithResourceAsync refused a missing or unowned resource/vocabulary set, or a smart list.");
                return false;
            }
            await LinkWordsAsync(connection, transaction, owner, resourceId, ids, DateTime.UtcNow).ConfigureAwait(false);
            return true;
        }, default);

    public Task<ResourceVocabularyWriteStatus> CreateAndAttachOwnedVocabularyAsync(
        string resourceId, VocabularyWord word, string language, string userProfileId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(userProfileId))
        {
            logger.LogWarning("CreateAndAttachOwnedVocabularyAsync refused an absent owner.");
            return Task.FromResult(ResourceVocabularyWriteStatus.NotFoundOrForbidden);
        }
        if (word is null || string.IsNullOrWhiteSpace(word.TargetLanguageTerm))
            return Task.FromResult(ResourceVocabularyWriteStatus.Invalid);
        return WriteAsync(userProfileId, nameof(CreateAndAttachOwnedVocabularyAsync),
            ResourceVocabularyWriteStatus.NotFoundOrForbidden, async (connection, transaction, owner) =>
            {
                if (string.IsNullOrWhiteSpace(resourceId) || string.IsNullOrWhiteSpace(language)
                    || language.Equals("Other", StringComparison.OrdinalIgnoreCase))
                    return ResourceVocabularyWriteStatus.Invalid;
                var row = await connection.FirstOrDefaultAsync(transaction,
                    "SELECT \"Language\", \"IsSmartResource\" FROM \"LearningResource\" WHERE \"Id\" = @id AND \"UserProfileId\" = @owner",
                    r => (Language: r.StrOrNull("Language"), Smart: r.Bool("IsSmartResource"), Found: true),
                    cancellationToken, ("@id", resourceId), ("@owner", owner)).ConfigureAwait(false);
                if (!row.Found)
                    return ResourceVocabularyWriteStatus.NotFoundOrForbidden;
                if (row.Smart)
                    return ResourceVocabularyWriteStatus.SmartReadOnly;
                if (row.Language != language)
                    return ResourceVocabularyWriteStatus.Invalid;
                var term = word.TargetLanguageTerm.Trim();
                if (await connection.ExistsAsync(transaction,
                        """
                        SELECT 1 FROM "ResourceVocabularyMapping" m JOIN "VocabularyWord" w ON w."Id" = m."VocabularyWordId"
                        WHERE m."ResourceId" = @r AND w."UserProfileId" = @owner AND lower(w."TargetLanguageTerm") = lower(@term)
                        """, cancellationToken, ("@r", resourceId), ("@owner", owner), ("@term", term)).ConfigureAwait(false))
                    return ResourceVocabularyWriteStatus.AlreadyPresent;
                await AttachNewOrReusedAsync(connection, transaction, owner, resourceId, word, term, language, null,
                    cancellationToken).ConfigureAwait(false);
                return ResourceVocabularyWriteStatus.Success;
            }, cancellationToken);
    }

    /// <summary>
    /// The starter resource for the language, its words written by the AI: one
    /// <c>resource.create</c> with its words. Nothing when the learner has one already, the AI
    /// is not registered here, or it answered nothing (each logged).
    /// </summary>
    public async Task GetStarterVocabulary(string nativeLanguage, string targetLanguage)
    {
        if (await StarterResourceExistsAsync(targetLanguage).ConfigureAwait(false))
        {
            logger.LogInformation("Starter resource already exists for {Language}, skipping creation", targetLanguage);
            return;
        }
        var ai = services?.GetService<AiService>();
        var files = services?.GetService<IFileSystemService>();
        if (ai is null || files is null)
        {
            logger.LogWarning("Starter vocabulary was not created: the AI or the app files are not available here.");
            return;
        }
        string prompt;
        await using (var stream = await files.OpenAppPackageFileAsync("GetStarterVocabulary.scriban-txt").ConfigureAwait(false))
        using (var reader = new StreamReader(stream))
        {
            prompt = await Template.Parse(await reader.ReadToEndAsync().ConfigureAwait(false)).RenderPromptAsync(
                new PromptModel { ["native_language"] = nativeLanguage, ["target_language"] = targetLanguage })
                .ConfigureAwait(false);
        }
        var response = await ai.SendPrompt<string>(prompt).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(response))
        {
            logger.LogWarning("AI returned empty response for starter vocabulary");
            return;
        }
        var now = DateTime.UtcNow;
        var resource = new LearningResource
        {
            Id = Guid.NewGuid().ToString(), Title = "Sentence Studio Starter Vocabulary",
            Description = $"Starter vocabulary for learning {targetLanguage}", MediaType = "Vocabulary List",
            Language = targetLanguage, Tags = "starter,vocabulary", CreatedAt = now, UpdatedAt = now,
        };
        // One word per term: the creation refuses a repeated term.
        var words = VocabularyWord.ParseVocabularyWords(response)
            .Where(word => !string.IsNullOrWhiteSpace(word.TargetLanguageTerm))
            .DistinctBy(word => word.TargetLanguageTerm!.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(word =>
            {
                word.Id = Guid.NewGuid().ToString();
                return word;
            }).ToList();
        var owner = _access.ActiveOwner;
        var created = await CreateOwnedResourceWithVocabularyAsync(resource, words, owner).ConfigureAwait(false);
        if (created.Status != ResourceCreationStatus.Success)
            logger.LogWarning("Starter vocabulary was not created: {Status}.", created.Status);
    }

    public Task<List<VocabularyWord>> GenerateStarterVocabularyAsync(
        string nativeLanguage, string targetLanguage, CancellationToken cancellationToken = default)
    {
        var ai = services?.GetService<AiService>();
        var files = services?.GetService<IFileSystemService>();
        if (ai is null || files is null)
            throw new InvalidOperationException("Starter words need the AI and the app files, which this host does not register.");
        return StarterVocabulary.GenerateAsync(ai, files, nativeLanguage, targetLanguage, cancellationToken);
    }

    // Helpers.

    /// <summary>The owner's resource exists and is not a smart list (the server fills those).</summary>
    private static Task<bool> EditableResourceAsync(SqliteConnection connection, SqliteTransaction transaction,
        string owner, string resourceId) =>
        connection.ExistsAsync(transaction,
            "SELECT 1 FROM \"LearningResource\" WHERE \"Id\" = @id AND \"UserProfileId\" = @owner AND \"IsSmartResource\" = 0",
            default, ("@id", resourceId ?? string.Empty), ("@owner", owner));

    private static async Task<int> OwnedCountAsync(SqliteConnection connection, SqliteTransaction? transaction,
        string owner, IReadOnlyCollection<string> wordIds)
    {
        var count = 0;
        foreach (var chunk in wordIds.Distinct(StringComparer.Ordinal).Chunk(500))
        {
            var list = Sql.InList("w", chunk);
            count += await connection.FirstOrDefaultAsync(transaction,
                $"SELECT COUNT(*) AS \"N\" FROM \"VocabularyWord\" WHERE \"UserProfileId\" = @owner AND \"Id\" IN ({list.Placeholders})",
                r => r.Int("N"), default, [("@owner", owner), .. list.Args]).ConfigureAwait(false);
        }
        return count;
    }

    /// <summary>Links the words not yet linked, queued as one <c>resource.link</c>; the count linked.</summary>
    private static async Task<int> LinkWordsAsync(SqliteConnection connection, SqliteTransaction transaction,
        string owner, string resourceId, IReadOnlyList<string> wordIds, DateTime at)
    {
        var added = new List<string>();
        foreach (var wordId in wordIds)
        {
            if (await connection.ExistsAsync(transaction,
                    "SELECT 1 FROM \"ResourceVocabularyMapping\" WHERE \"ResourceId\" = @r AND \"VocabularyWordId\" = @w",
                    default, ("@r", resourceId), ("@w", wordId)).ConfigureAwait(false))
                continue;
            await DeviceLibraryRows.LinkAsync(connection, transaction, resourceId, wordId, default).ConfigureAwait(false);
            added.Add(wordId);
        }
        if (added.Count > 0)
            await DeviceOutbox.EnqueueResourceLinksAsync(connection, transaction, owner, resourceId, added, true, at, default)
                .ConfigureAwait(false);
        return added.Count;
    }
}
