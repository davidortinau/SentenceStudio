using Microsoft.Data.Sqlite;
using SentenceStudio.DeviceData;
using SentenceStudio.DeviceData.Sync;
using SentenceStudio.Native.Device.Quiz;
using SentenceStudio.Native.Device.Stores;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Device.Library;

/// <summary>
/// <see cref="MyWords"/> on the owner's device database, inside the caller's write, each change
/// queued. The server keeps the same rule with the same IDs, so either may act first.
/// </summary>
internal static class DeviceMyWords
{
    /// <summary>
    /// Puts each of the owner's words among <paramref name="wordIds"/> that is in none of their
    /// resources into My Words, made when needed. <paramref name="leavingLanguage"/> is the
    /// language of the resource the words are leaving, for a word without one.
    /// </summary>
    internal static async Task EnsureAsync(SqliteConnection connection, SqliteTransaction transaction, string owner,
        IEnumerable<string> wordIds, string? leavingLanguage, CancellationToken cancellationToken,
        string? relabelledList = null)
    {
        string? target = null;
        var haveTarget = false;
        foreach (var chunk in wordIds.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal).Chunk(500))
        {
            var list = Sql.InList("w", chunk);
            var words = await connection.QueryAsync(transaction,
                $"SELECT \"Id\", \"Language\" FROM \"VocabularyWord\" WHERE \"UserProfileId\" = @owner AND \"Id\" IN ({list.Placeholders})",
                r => new MyWords.Word(r.Str("Id"), r.StrOrNull("Language")), cancellationToken,
                [("@owner", owner), .. list.Args]).ConfigureAwait(false);
            var links = await connection.QueryAsync(transaction,
                $"""
                SELECT DISTINCT m."VocabularyWordId", r."Id", r."Language" FROM "ResourceVocabularyMapping" m
                JOIN "LearningResource" r ON r."Id" = m."ResourceId"
                WHERE r."UserProfileId" = @owner AND r."IsSmartResource" = 0
                  AND m."VocabularyWordId" IN ({list.Placeholders})
                """, r => new MyWords.Link(r.Str("VocabularyWordId"), r.Str("Id"), r.StrOrNull("Language")),
                cancellationToken, [("@owner", owner), .. list.Args]).ConfigureAwait(false);
            if (!haveTarget)
            {
                target = await connection.FirstOrDefaultAsync(transaction,
                    "SELECT \"TargetLanguage\" FROM \"UserProfile\" WHERE \"Id\" = @owner",
                    r => r.StrOrNull("TargetLanguage"), cancellationToken, ("@owner", owner)).ConfigureAwait(false);
                haveTarget = true;
            }
            var changes = MyWords.Plan(words, links, leavingLanguage, target, relabelledList);
            foreach (var (language, ids) in changes.Join)
                await JoinAsync(connection, transaction, owner, language, ids, cancellationToken).ConfigureAwait(false);
            foreach (var link in changes.Leave)
            {
                await connection.ExecuteAsync(transaction,
                    "DELETE FROM \"ResourceVocabularyMapping\" WHERE \"ResourceId\" = @r AND \"VocabularyWordId\" = @w",
                    cancellationToken, ("@r", link.ResourceId), ("@w", link.WordId)).ConfigureAwait(false);
                await DeviceOutbox.EnqueueResourceLinksAsync(connection, transaction, owner, link.ResourceId, [link.WordId],
                    false, DateTime.UtcNow, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// After the owner's resource was saved with <paramref name="language"/>: a My Words list given
    /// another language keeps only the words that belong in it now.
    /// </summary>
    internal static async Task RelabelledAsync(SqliteConnection connection, SqliteTransaction transaction, string owner,
        string resourceId, string? oldLanguage, string? language, CancellationToken cancellationToken)
    {
        if (!MyWords.Is(resourceId) || MyWords.SameLanguage(oldLanguage, language))
            return;
        var words = await connection.QueryAsync(transaction,
            "SELECT \"VocabularyWordId\" FROM \"ResourceVocabularyMapping\" WHERE \"ResourceId\" = @id",
            r => r.Str("VocabularyWordId"), cancellationToken, ("@id", resourceId)).ConfigureAwait(false);
        await EnsureAsync(connection, transaction, owner, words, oldLanguage, cancellationToken, resourceId).ConfigureAwait(false);
    }

    /// <summary>The owner's words in this resource and in no other (smart lists do not count).</summary>
    internal static Task<int> CountOnlyInAsync(SqliteConnection connection, SqliteTransaction? transaction, string owner,
        string resourceId, string? wordId, CancellationToken cancellationToken) =>
        connection.FirstOrDefaultAsync(transaction,
            """
            SELECT COUNT(*) AS "N" FROM "VocabularyWord" w
            WHERE w."UserProfileId" = @owner AND (@word IS NULL OR w."Id" = @word)
              AND EXISTS (SELECT 1 FROM "ResourceVocabularyMapping" m JOIN "LearningResource" r ON r."Id" = m."ResourceId"
                          WHERE m."VocabularyWordId" = w."Id" AND r."Id" = @resource AND r."UserProfileId" = @owner
                            AND r."IsSmartResource" = 0)
              AND NOT EXISTS (SELECT 1 FROM "ResourceVocabularyMapping" m JOIN "LearningResource" r ON r."Id" = m."ResourceId"
                              WHERE m."VocabularyWordId" = w."Id" AND r."Id" <> @resource AND r."UserProfileId" = @owner
                                AND r."IsSmartResource" = 0)
            """, r => r.Int("N"), cancellationToken, ("@owner", owner), ("@word", wordId), ("@resource", resourceId));

    /// <summary>
    /// Links the words to the language's list. Always queued as <c>resource.create</c>, also when
    /// the device holds the list: the server then links the words whether it holds the list, never
    /// had it, or another device deleted it.
    /// </summary>
    private static async Task JoinAsync(SqliteConnection connection, SqliteTransaction transaction, string owner,
        string language, IReadOnlyList<string> wordIds, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        LearningResource? list = null;
        for (var number = 0; list is null; number++)
        {
            var id = SyncIds.MyWords(owner, language, number);
            var stored = await connection.FirstOrDefaultAsync(transaction,
                "SELECT * FROM \"LearningResource\" WHERE \"Id\" = @id AND \"UserProfileId\" = @owner",
                DeviceRows.ReadLearningResource, cancellationToken, ("@id", id), ("@owner", owner)).ConfigureAwait(false);
            if (stored is null)
            {
                list = MyWords.NewList(id, owner, language, now);
                await DeviceLibraryRows.InsertResourceAsync(connection, transaction, list, cancellationToken).ConfigureAwait(false);
            }
            // The learner gave that list another language: the next one is this language's.
            else if (MyWords.SameLanguage(stored.Language, language))
                list = stored;
        }
        foreach (var wordId in wordIds)
            await DeviceLibraryRows.LinkAsync(connection, transaction, list.Id, wordId, cancellationToken).ConfigureAwait(false);
        await DeviceOutbox.EnqueueResourceCreateAsync(connection, transaction, owner, list.Id,
            DeviceLibraryRows.ResourceFields(list), null, wordIds, now, cancellationToken).ConfigureAwait(false);
    }
}
