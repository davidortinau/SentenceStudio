using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using SentenceStudio.Data;
using SentenceStudio.Data.Stores;
using SentenceStudio.DeviceData;
using SentenceStudio.Services.Plans;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Device.Stores;

/// <summary><see cref="ILearningResourceStore"/> in plain SQL on the owner's device database.</summary>
public sealed partial class DeviceLearningResourceStore(
    DeviceDatabases databases, IUserScopeProvider scope, ILogger<DeviceLearningResourceStore> logger,
    IServiceProvider? services = null)
    : ILearningResourceStore, ILearningResourceAppStore
{
    private readonly DeviceStoreAccess _access = new(databases, scope, logger);

    public async Task<List<LearningResource>> GetResourcesInTargetLanguageAsync(
        string? userProfileId = null, string? filterType = null, CancellationToken cancellationToken = default)
    {
        var owner = _access.Resolve(userProfileId);
        await using var connection = await _access.OpenAsync(owner, nameof(GetResourcesInTargetLanguageAsync), cancellationToken)
            .ConfigureAwait(false);
        if (connection is null)
            return [];

        var key = DeviceStoreAccess.LanguageKey(
            await DeviceStoreAccess.TargetLanguageAsync(connection, owner, cancellationToken).ConfigureAwait(false));
        var type = !string.IsNullOrEmpty(filterType) && filterType != "All" ? filterType : null;
        var list = await connection.QueryAsync(
            """
            SELECT * FROM "LearningResource"
            WHERE "UserProfileId" = @owner
              AND (@key IS NULL OR "IsSmartResource" = 1 OR lower(trim("Language")) = @key)
              AND (@type IS NULL OR "MediaType" = @type)
            ORDER BY "UpdatedAt" DESC, "CreatedAt" DESC
            """,
            DeviceRows.ReadLearningResource, cancellationToken,
            ("@owner", owner), ("@key", key), ("@type", type)).ConfigureAwait(false);
        return LearningResourceRepository.OrderResourcesSmartFirst(list);
    }

    public async Task<List<VocabularyWord>> GetVocabularyWordsInTargetLanguageAsync(
        string? userProfileId = null, CancellationToken cancellationToken = default)
    {
        var owner = _access.Resolve(userProfileId);
        await using var connection = await _access.OpenAsync(owner, nameof(GetVocabularyWordsInTargetLanguageAsync), cancellationToken)
            .ConfigureAwait(false);
        if (connection is null)
            return [];
        var key = DeviceStoreAccess.LanguageKey(
            await DeviceStoreAccess.TargetLanguageAsync(connection, owner, cancellationToken).ConfigureAwait(false));
        return await WordsWithResourcesAsync(connection, owner, key, cancellationToken).ConfigureAwait(false);
    }

    public async Task<List<VocabularyWord>> GetAllVocabularyWordsWithResourcesAsync(string? userProfileId = null)
    {
        var owner = _access.Resolve(userProfileId);
        await using var connection = await _access.OpenAsync(owner, nameof(GetAllVocabularyWordsWithResourcesAsync), default)
            .ConfigureAwait(false);
        if (connection is null)
            return [];
        return await WordsWithResourcesAsync(connection, owner, null, default).ConfigureAwait(false);
    }

    public async Task<LearningResource?> GetResourceAsync(string resourceId, string? userProfileId = null)
    {
        var owner = _access.Resolve(userProfileId);
        await using var connection = await _access.OpenAsync(owner, nameof(GetResourceAsync), default)
            .ConfigureAwait(false);
        if (connection is null)
            return null;

        var resource = await connection.FirstOrDefaultAsync(
            "SELECT * FROM \"LearningResource\" WHERE \"Id\" = @id AND \"UserProfileId\" = @owner",
            DeviceRows.ReadLearningResource, default, ("@id", resourceId), ("@owner", owner)).ConfigureAwait(false);
        if (resource is null)
        {
            logger.LogWarning("GetResourceAsync refused a missing or unowned resource for the active user.");
            return null;
        }
        // Only the learner's own words load; a word another learner owns stays linked but unseen.
        resource.Vocabulary = await connection.QueryAsync(
            """
            SELECT w.* FROM "VocabularyWord" w
            WHERE w."UserProfileId" = @owner
              AND w."Id" IN (SELECT "VocabularyWordId" FROM "ResourceVocabularyMapping" WHERE "ResourceId" = @id)
            """,
            DeviceRows.ReadVocabularyWord, default, ("@owner", owner), ("@id", resourceId)).ConfigureAwait(false);
        return resource;
    }

    /// <summary>
    /// The owner's words (those recorded to them), in the language when <paramref name="key"/> is
    /// set, each with the owner's resources that link it.
    /// </summary>
    private static async Task<List<VocabularyWord>> WordsWithResourcesAsync(
        SqliteConnection connection, string owner, string? key, CancellationToken cancellationToken)
    {
        var words = await connection.QueryAsync(
            $"""
            SELECT w.* FROM "VocabularyWord" w
            WHERE w."UserProfileId" = @owner AND {DeviceStoreAccess.WordInLanguage("w")}
            """,
            DeviceRows.ReadVocabularyWord, cancellationToken, ("@owner", owner), ("@key", key)).ConfigureAwait(false);
        if (words.Count == 0)
            return words;

        var byId = new Dictionary<string, VocabularyWord>(words.Count, StringComparer.Ordinal);
        foreach (var word in words)
            byId[word.Id] = word;

        var links = await connection.QueryAsync(
            """
            SELECT m."VocabularyWordId" AS "LinkedWordId", r.*
            FROM "ResourceVocabularyMapping" m
            JOIN "LearningResource" r ON r."Id" = m."ResourceId"
            JOIN "VocabularyWord" w ON w."Id" = m."VocabularyWordId"
            WHERE r."UserProfileId" = @owner AND w."UserProfileId" = @owner
            """,
            reader => (WordId: reader.Str("LinkedWordId"), Resource: DeviceRows.ReadLearningResource(reader)),
            cancellationToken, ("@owner", owner)).ConfigureAwait(false);
        foreach (var (wordId, resource) in links)
        {
            if (byId.TryGetValue(wordId, out var word)
                && !word.LearningResources.Any(linked => linked.Id == resource.Id))
                word.LearningResources.Add(resource);
        }
        return words;
    }
}
