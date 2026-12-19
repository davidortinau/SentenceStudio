using Microsoft.Extensions.Logging;
using SentenceStudio.Data;
using SentenceStudio.DeviceData;
using SentenceStudio.DeviceData.Sync;
using SentenceStudio.Native.Device.Stores;
using SentenceStudio.Services;
using SentenceStudio.Services.Plans;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Device.Activities;

/// <summary>
/// <see cref="INativeActivityVocabulary"/> in plain SQL on the owner's device database. The two
/// term lookups read only the owner's words. "Remember this word" (Reading) makes the owner's word
/// when they have none with that term, links it to their resource under <c>SyncIds.ResourceLink</c>
/// and queues <c>vocabulary.create</c> (a new word with its link) or <c>resource.link</c> (an
/// existing word), in the same transaction as the rows. A write names the signed-in learner or is
/// refused.
/// </summary>
public sealed class DeviceActivityVocabulary(
    DeviceDatabases databases, IUserScopeProvider scope, ILogger<DeviceActivityVocabulary> logger,
    TimeProvider? clock = null) : INativeActivityVocabulary
{
    private readonly DeviceStoreAccess _access = new(databases, scope, logger);
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    public async Task<VocabularyWord?> GetWordByNativeTermAsync(string nativeTerm, string owner)
    {
        var resolved = _access.Resolve(owner);
        await using var connection = await _access.OpenAsync(resolved, nameof(GetWordByNativeTermAsync), default)
            .ConfigureAwait(false);
        if (connection is null)
            return null;
        return await connection.FirstOrDefaultAsync(
            """
            SELECT * FROM "VocabularyWord"
            WHERE "UserProfileId" = @owner AND "NativeLanguageTerm" = @term
            ORDER BY "Id" LIMIT 1
            """, DeviceRows.ReadVocabularyWord, default, ("@owner", resolved), ("@term", nativeTerm))
            .ConfigureAwait(false);
    }

    public async Task<VocabularyWord?> GetWordByTargetTermAsync(string targetTerm, string owner)
    {
        var resolved = _access.Resolve(owner);
        var term = targetTerm?.Trim();
        if (string.IsNullOrWhiteSpace(term))
            return null;
        await using var connection = await _access.OpenAsync(resolved, nameof(GetWordByTargetTermAsync), default)
            .ConfigureAwait(false);
        if (connection is null)
            return null;
        // The owner's words with the term; one a resource of theirs links comes first.
        return await connection.FirstOrDefaultAsync(
            """
            SELECT w.* FROM "VocabularyWord" w
            WHERE w."UserProfileId" = @owner AND w."TargetLanguageTerm" = @term
            ORDER BY EXISTS (SELECT 1 FROM "ResourceVocabularyMapping" m
                             JOIN "LearningResource" r ON r."Id" = m."ResourceId"
                             WHERE m."VocabularyWordId" = w."Id" AND r."UserProfileId" = @owner) DESC,
                     w."Id"
            LIMIT 1
            """, DeviceRows.ReadVocabularyWord, default, ("@owner", resolved), ("@term", term))
            .ConfigureAwait(false);
    }

    public async Task<ResourceVocabularyWriteStatus> CreateAndAttachOwnedVocabularyAsync(
        string resourceId, VocabularyWord word, string language, string owner,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(owner) || owner != _access.ActiveOwner)
        {
            logger.LogWarning("CreateAndAttachOwnedVocabularyAsync refused an absent or inactive owner.");
            return ResourceVocabularyWriteStatus.NotFoundOrForbidden;
        }
        if (word is null || string.IsNullOrWhiteSpace(word.TargetLanguageTerm))
            return ResourceVocabularyWriteStatus.Invalid;
        if (string.IsNullOrWhiteSpace(resourceId)
            || language is not null && (string.IsNullOrWhiteSpace(language)
                || language.Equals("Other", StringComparison.OrdinalIgnoreCase)))
            return ResourceVocabularyWriteStatus.Invalid;
        var database = await _access.DatabaseAsync(owner, nameof(CreateAndAttachOwnedVocabularyAsync), cancellationToken)
            .ConfigureAwait(false);
        if (database is null)
            return ResourceVocabularyWriteStatus.NotFoundOrForbidden;

        var targetTerm = word.TargetLanguageTerm.Trim();
        return await database.WriteAsync(async (connection, transaction) =>
        {
            var resource = await connection.FirstOrDefaultAsync(transaction,
                "SELECT \"IsSmartResource\" AS \"Smart\", \"Language\" AS \"Language\" FROM \"LearningResource\" "
                + "WHERE \"Id\" = @id AND \"UserProfileId\" = @owner",
                r => new ResourceInfo(r.Bool("Smart"), r.StrOrNull("Language")), cancellationToken,
                ("@id", resourceId), ("@owner", owner)).ConfigureAwait(false);
            if (resource is null)
                return ResourceVocabularyWriteStatus.NotFoundOrForbidden;
            if (resource.Smart)
                return ResourceVocabularyWriteStatus.SmartReadOnly;
            if (language is not null && resource.Language != language)
                return ResourceVocabularyWriteStatus.Invalid;

            // Only the learner's own words in the resource count.
            if (await connection.ExistsAsync(transaction,
                """
                SELECT 1 FROM "ResourceVocabularyMapping" m
                JOIN "VocabularyWord" w ON w."Id" = m."VocabularyWordId"
                WHERE m."ResourceId" = @resource AND w."UserProfileId" = @owner
                  AND lower(w."TargetLanguageTerm") = lower(@term)
                """, cancellationToken, ("@resource", resourceId), ("@owner", owner), ("@term", targetTerm))
                .ConfigureAwait(false))
                return ResourceVocabularyWriteStatus.AlreadyPresent;

            var now = _clock.GetUtcNow().UtcDateTime;
            var reusable = await connection.FirstOrDefaultAsync(transaction,
                """
                SELECT "Id" FROM "VocabularyWord"
                WHERE "UserProfileId" = @owner AND "TargetLanguageTerm" = @term AND "Language" IS @language
                ORDER BY "Id" LIMIT 1
                """, r => r.Str("Id"), cancellationToken,
                ("@owner", owner), ("@term", targetTerm), ("@language", language)).ConfigureAwait(false);

            string wordId;
            if (reusable is null)
            {
                wordId = Guid.NewGuid().ToString();
                var native = word.NativeLanguageTerm?.Trim() ?? string.Empty;
                var lexical = word.LexicalUnitType == LexicalUnitType.Unknown
                    ? VocabularyClassificationBackfillService.ClassifyHeuristic(targetTerm, word.Tags)
                    : word.LexicalUnitType;
                // The caller's object takes the stored values, as the EF repository leaves it.
                word.Id = wordId;
                word.UserProfileId = owner;
                word.TargetLanguageTerm = targetTerm;
                word.NativeLanguageTerm = native;
                word.Language = language;
                word.CreatedAt = now;
                word.UpdatedAt = now;
                word.LexicalUnitType = lexical;
                (string Column, object? Value)[] fields =
                [
                    ("NativeLanguageTerm", native), ("TargetLanguageTerm", targetTerm), ("Language", language),
                    ("Tags", word.Tags), ("LexicalUnitType", lexical), ("CreatedAt", now), ("UpdatedAt", now),
                ];
                await connection.ExecuteAsync(transaction,
                    $"INSERT INTO \"VocabularyWord\" (\"Id\", \"UserProfileId\", {string.Join(", ", fields.Select(f => $"\"{f.Column}\""))}) "
                    + $"VALUES (@id, @owner, {string.Join(", ", fields.Select((_, i) => $"@f{i}"))})",
                    cancellationToken,
                    [("@id", wordId), ("@owner", owner), .. fields.Select((f, i) => ($"@f{i}", f.Value))])
                    .ConfigureAwait(false);
                await LinkAsync(connection, transaction, resourceId, wordId, cancellationToken).ConfigureAwait(false);
                await DeviceOutbox.EnqueueVocabularyCreateAsync(connection, transaction, owner, wordId, fields,
                    [resourceId], now, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                wordId = reusable;
                await LinkAsync(connection, transaction, resourceId, wordId, cancellationToken).ConfigureAwait(false);
                await DeviceOutbox.EnqueueResourceLinksAsync(connection, transaction, owner, resourceId, [wordId],
                    link: true, now, cancellationToken).ConfigureAwait(false);
            }
            return ResourceVocabularyWriteStatus.Success;
        }, cancellationToken).ConfigureAwait(false);
    }

    private sealed record ResourceInfo(bool Smart, string? Language);

    // The link row under the ID every client gives that pair, so the server's row and this one are one.
    private static Task LinkAsync(Microsoft.Data.Sqlite.SqliteConnection connection,
        Microsoft.Data.Sqlite.SqliteTransaction transaction, string resourceId, string wordId,
        CancellationToken cancellationToken) =>
        connection.ExecuteAsync(transaction,
            "INSERT OR IGNORE INTO \"ResourceVocabularyMapping\" (\"Id\", \"ResourceId\", \"VocabularyWordId\") "
            + "VALUES (@id, @resource, @word)", cancellationToken,
            ("@id", SyncIds.ResourceLink(resourceId, wordId)), ("@resource", resourceId), ("@word", wordId));
}
