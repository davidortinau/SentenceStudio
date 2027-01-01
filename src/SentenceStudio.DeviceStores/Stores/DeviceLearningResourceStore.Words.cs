using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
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

// The word calls of ILearningResourceAppStore. A new word is queued as vocabulary.create, an edit
// as vocabulary.update (field by field, each with the value it replaced), a delete as
// vocabulary.delete: the word goes from this device, the server hides it and keeps its history.
public sealed partial class DeviceLearningResourceStore
{
    public Task<VocabularyWord?> GetWordByTargetTermAsync(string targetTerm, string? userProfileId = null)
    {
        var term = targetTerm?.Trim();
        if (string.IsNullOrWhiteSpace(term))
            return Task.FromResult<VocabularyWord?>(null);
        // One the owner's resources link first.
        return ReadAsync<VocabularyWord?>(userProfileId, nameof(GetWordByTargetTermAsync), null,
            (connection, owner) => connection.FirstOrDefaultAsync(
                """
                SELECT w.* FROM "VocabularyWord" w WHERE w."UserProfileId" = @owner AND w."TargetLanguageTerm" = @term
                ORDER BY EXISTS (SELECT 1 FROM "ResourceVocabularyMapping" m JOIN "LearningResource" r ON r."Id" = m."ResourceId"
                                 WHERE m."VocabularyWordId" = w."Id" AND r."UserProfileId" = @owner) DESC, w."Id"
                LIMIT 1
                """, DeviceRows.ReadVocabularyWord, default, ("@owner", owner), ("@term", term)), default);
    }

    public Task<VocabularyWord?> GetWordByNativeTermAsync(string nativeTerm, string? userProfileId = null) =>
        ReadAsync<VocabularyWord?>(userProfileId, nameof(GetWordByNativeTermAsync), null,
            (connection, owner) => connection.FirstOrDefaultAsync(
                "SELECT * FROM \"VocabularyWord\" WHERE \"UserProfileId\" = @owner AND \"NativeLanguageTerm\" = @term ORDER BY \"Id\" LIMIT 1",
                DeviceRows.ReadVocabularyWord, default, ("@owner", owner), ("@term", nativeTerm ?? string.Empty)), default);

    public Task<List<VocabularyWord>> GetAllVocabularyWordsAsync() =>
        ReadAsync(null, nameof(GetAllVocabularyWordsAsync), new List<VocabularyWord>(),
            (connection, owner) => connection.QueryAsync(
                "SELECT * FROM \"VocabularyWord\" WHERE \"UserProfileId\" = @owner",
                DeviceRows.ReadVocabularyWord, default, ("@owner", owner)), default);

    public Task<VocabularyWord?> FindDuplicateVocabularyWordAsync(string targetTerm, string nativeTerm, CancellationToken ct = default) =>
        ReadAsync<VocabularyWord?>(null, nameof(FindDuplicateVocabularyWordAsync), null, async (connection, owner) =>
        {
            var targetKey = VocabularyDuplicatePolicy.NormalizeTargetTerm(targetTerm);
            var nativeKey = VocabularyDuplicatePolicy.NormalizeKeyPart(nativeTerm);
            var words = await connection.QueryAsync(
                "SELECT * FROM \"VocabularyWord\" WHERE \"UserProfileId\" = @owner ORDER BY \"Id\"",
                DeviceRows.ReadVocabularyWord, ct, ("@owner", owner)).ConfigureAwait(false);
            return words.FirstOrDefault(word =>
                VocabularyDuplicatePolicy.NormalizeTargetTerm(word.TargetLanguageTerm) == targetKey
                && VocabularyDuplicatePolicy.NormalizeKeyPart(word.NativeLanguageTerm) == nativeKey);
        }, ct);

    public Task<List<VocabularyWord>> SearchVocabularyWordsForResourceAsync(
        string query, string language, string resourceId, int limit = 20, string? userProfileId = null,
        CancellationToken cancellationToken = default) =>
        ReadAsync(userProfileId, nameof(SearchVocabularyWordsForResourceAsync), new List<VocabularyWord>(),
            async (connection, owner) =>
            {
                if (string.IsNullOrWhiteSpace(language) || language.Equals("Other", StringComparison.OrdinalIgnoreCase)
                    || !await connection.ExistsAsync(
                        """
                        SELECT 1 FROM "LearningResource" WHERE "Id" = @id AND "UserProfileId" = @owner
                          AND "IsSmartResource" = 0 AND "Language" = @language
                        """, cancellationToken, ("@id", resourceId ?? string.Empty), ("@owner", owner),
                        ("@language", language)).ConfigureAwait(false))
                    return [];
                var search = (query ?? string.Empty).ToLowerInvariant().Trim();
                return await connection.QueryAsync(
                    """
                    SELECT w.* FROM "VocabularyWord" w
                    WHERE w."UserProfileId" = @owner AND w."Language" = @language
                      AND w."Id" NOT IN (SELECT "VocabularyWordId" FROM "ResourceVocabularyMapping" WHERE "ResourceId" = @resource)
                      AND (@q = '' OR instr(lower(w."TargetLanguageTerm"), @q) > 0 OR instr(lower(w."NativeLanguageTerm"), @q) > 0)
                    ORDER BY (@q <> '' AND (w."TargetLanguageTerm" IS NULL OR substr(lower(w."TargetLanguageTerm"), 1, length(@q)) <> @q)),
                        w."TargetLanguageTerm"
                    LIMIT @limit
                    """, DeviceRows.ReadVocabularyWord, cancellationToken, ("@owner", owner), ("@language", language),
                    ("@resource", resourceId), ("@q", search), ("@limit", Math.Max(0, limit))).ConfigureAwait(false);
            }, cancellationToken);

    public Task<VocabularyWord?> GetVocabularyWordForLearnerAsync(string wordId, string? userProfileId, CancellationToken ct = default) =>
        ReadAsync(userProfileId, nameof(GetVocabularyWordForLearnerAsync), (VocabularyWord?)null,
            (connection, owner) => OwnedWordAsync(connection, null, owner, wordId ?? string.Empty, ct), ct);

    public Task<string?> GetTargetLanguageAsync(string? userProfileId = null, CancellationToken cancellationToken = default) =>
        ReadAsync(userProfileId, nameof(GetTargetLanguageAsync), (string?)null,
            (connection, owner) => DeviceStoreAccess.TargetLanguageAsync(connection, owner, cancellationToken),
            cancellationToken);

    public Task<List<VocabularyWord>> GetOrphanedVocabularyWordsAsync(string? userProfileId = null) =>
        ReadAsync(userProfileId, nameof(GetOrphanedVocabularyWordsAsync), new List<VocabularyWord>(),
            (connection, owner) => connection.QueryAsync(
                """
                SELECT w.* FROM "VocabularyWord" w WHERE w."UserProfileId" = @owner
                  AND NOT EXISTS (SELECT 1 FROM "ResourceVocabularyMapping" m JOIN "LearningResource" r ON r."Id" = m."ResourceId"
                                  WHERE m."VocabularyWordId" = w."Id" AND r."UserProfileId" = @owner)
                """, DeviceRows.ReadVocabularyWord, default, ("@owner", owner)), default);

    /// <summary>
    /// Saves a word for the owner: a new one is theirs (<c>vocabulary.create</c>), an existing one
    /// is updated only when it is theirs (<c>vocabulary.update</c> of the fields that changed). A new
    /// word's <paramref name="resourceIds"/> go in the same change; without them its links are the
    /// caller's, who ends with <see cref="EnsureWordsHaveResourceAsync"/>.
    /// 1 when saved; -1, logged, for another learner's word or no owner.
    /// </summary>
    public Task<int> SaveWordAsync(VocabularyWord word, string? userProfileId = null,
        IReadOnlyCollection<string>? resourceIds = null) =>
        word is null
            ? Task.FromResult(-1)
            : WriteAsync(userProfileId, nameof(SaveWordAsync), -1, (connection, transaction, owner) =>
                SaveWordCoreAsync(connection, transaction, owner, word, resourceIds), default);

    private async Task<int> SaveWordCoreAsync(SqliteConnection connection, SqliteTransaction transaction, string owner,
        VocabularyWord word, IReadOnlyCollection<string>? resourceIds = null)
    {
        if (string.IsNullOrWhiteSpace(word.Id))
            word.Id = Guid.NewGuid().ToString();
        var storedOwner = await connection.FirstOrDefaultAsync(transaction,
            "SELECT \"UserProfileId\" FROM \"VocabularyWord\" WHERE \"Id\" = @id",
            r => (Owner: r.StrOrNull("UserProfileId"), Found: true), default, ("@id", word.Id)).ConfigureAwait(false);
        if (!storedOwner.Found)
        {
            var resources = (resourceIds ?? []).Distinct(StringComparer.Ordinal).ToList();
            foreach (var resourceId in resources)
                if (!await EditableResourceAsync(connection, transaction, owner, resourceId).ConfigureAwait(false))
                {
                    logger.LogWarning("Refused saving a new word into a resource that is not the learner's, or a smart list.");
                    return ILearningResourceAppStore.ResourceGone;
                }
            var now = DateTime.UtcNow;
            word.UserProfileId = owner;
            if (word.CreatedAt == default)
                word.CreatedAt = now;
            word.UpdatedAt = now;
            await DeviceLibraryRows.InsertWordAsync(connection, transaction, word, default).ConfigureAwait(false);
            foreach (var resourceId in resources)
                await DeviceLibraryRows.LinkAsync(connection, transaction, resourceId, word.Id, default).ConfigureAwait(false);
            await DeviceOutbox.EnqueueVocabularyCreateAsync(connection, transaction, owner, word.Id,
                DeviceLibraryRows.WordFields(word), resources, now, default).ConfigureAwait(false);
            if (resourceIds is not null)
                await DeviceMyWords.EnsureAsync(connection, transaction, owner, [word.Id], null, default).ConfigureAwait(false);
            return 1;
        }
        if (storedOwner.Owner != owner)
        {
            logger.LogWarning("Refused saving vocabulary word {WordId}: it is not the learner's.", word.Id);
            return -1;
        }
        var stored = (await OwnedWordAsync(connection, transaction, owner, word.Id, default).ConfigureAwait(false))!;
        var before = DeviceLibraryRows.WordFields(stored);
        var after = DeviceLibraryRows.WordFields(word);
        var edited = after.Zip(before, (now, then) => (now.Column, now.Value, Before: then.Value))
            .Where(field => !Equals(field.Value, field.Before)).ToList();
        if (edited.Count == 0)
            return 1;
        var at = Later(stored.UpdatedAt);
        word.UserProfileId = owner;
        word.UpdatedAt = at;
        var sets = string.Join(", ", edited.Select((field, i) => $"\"{field.Column}\" = @v{i}"));
        await connection.ExecuteAsync(transaction,
            $"UPDATE \"VocabularyWord\" SET {sets}, \"UpdatedAt\" = @now WHERE \"Id\" = @id AND \"UserProfileId\" = @owner",
            default, [.. edited.Select((field, i) => ($"@v{i}", field.Value)), ("@now", at), ("@id", word.Id),
                ("@owner", owner)]).ConfigureAwait(false);
        await DeviceOutbox.EnqueueVocabularyUpdateAsync(connection, transaction, owner, word.Id,
            edited.Select(field => (field.Column, field.Value, field.Before)).ToList(), at, default).ConfigureAwait(false);
        return 1;
    }

    public Task<VocabularyWordTermsUpdateResult> UpdateVocabularyWordTermsAsync(
        string wordId, string targetTerm, string nativeTerm, string? userProfileId = null) =>
        WriteAsync(userProfileId, nameof(UpdateVocabularyWordTermsAsync), VocabularyWordTermsUpdateResult.NotLearnersOwn,
            async (connection, transaction, owner) =>
            {
                var word = await OwnedWordAsync(connection, transaction, owner, wordId ?? string.Empty, default)
                    .ConfigureAwait(false);
                if (word is null)
                    return VocabularyWordTermsUpdateResult.NotLearnersOwn;
                word.TargetLanguageTerm = targetTerm;
                word.NativeLanguageTerm = nativeTerm;
                return await SaveWordCoreAsync(connection, transaction, owner, word).ConfigureAwait(false) > 0
                    ? VocabularyWordTermsUpdateResult.Updated
                    : VocabularyWordTermsUpdateResult.Failed;
            }, default);

    public Task<List<VocabularyWord>> GetPhraseConstituentsForLearnerAsync(
        string phraseWordId, string? userProfileId, CancellationToken ct = default) =>
        string.IsNullOrWhiteSpace(phraseWordId)
            ? Task.FromResult(new List<VocabularyWord>())
            : ReadAsync(userProfileId, nameof(GetPhraseConstituentsForLearnerAsync), new List<VocabularyWord>(),
                (connection, owner) => connection.QueryAsync(
                    """
                    SELECT w.* FROM "PhraseConstituent" p
                    JOIN "VocabularyWord" w ON w."Id" = p."ConstituentWordId"
                    WHERE p."PhraseWordId" = @phrase AND w."UserProfileId" = @owner
                    """, DeviceRows.ReadVocabularyWord, ct, ("@phrase", phraseWordId), ("@owner", owner)), ct);

    public Task<List<VocabularyWord>> SearchLearnersWordsAsync(
        string query, string? language, string? excludeWordId, int limit, string? userProfileId, CancellationToken ct = default) =>
        string.IsNullOrWhiteSpace(query) || limit < 1
            ? Task.FromResult(new List<VocabularyWord>())
            : ReadAsync(userProfileId, nameof(SearchLearnersWordsAsync), new List<VocabularyWord>(),
                (connection, owner) => connection.QueryAsync(
                    """
                    SELECT * FROM "VocabularyWord"
                    WHERE "UserProfileId" = @owner AND (@exclude IS NULL OR "Id" <> @exclude)
                        AND (@language IS NULL OR @language = '' OR "Language" = @language)
                        AND (instr(lower(coalesce("TargetLanguageTerm", '')), @query) > 0
                            OR instr(lower(coalesce("NativeLanguageTerm", '')), @query) > 0)
                    ORDER BY "TargetLanguageTerm" LIMIT @limit
                    """, DeviceRows.ReadVocabularyWord, ct, ("@owner", owner), ("@exclude", excludeWordId),
                    ("@language", language), ("@query", query.ToLowerInvariant()), ("@limit", limit)), ct);

    /// <summary>
    /// The phrase's parts that are the owner's words become <paramref name="constituentIds"/> (the
    /// owner's own among them), queued as <c>phrase.setParts</c>. A link to a part the device does
    /// not hold as the owner's stays. False, nothing changed, when the phrase is not the owner's.
    /// </summary>
    public Task<bool> SetPhraseConstituentsForLearnerAsync(
        string phraseWordId, IReadOnlyCollection<string> constituentIds, string? userProfileId, CancellationToken ct = default) =>
        string.IsNullOrWhiteSpace(phraseWordId) || constituentIds is null
            ? Task.FromResult(false)
            : WriteAsync(userProfileId, nameof(SetPhraseConstituentsForLearnerAsync), false, async (connection, transaction, owner) =>
            {
                if (await OwnedWordAsync(connection, transaction, owner, phraseWordId, ct).ConfigureAwait(false) is null)
                {
                    logger.LogWarning("SetPhraseConstituentsForLearnerAsync refused a phrase that is not the learner's.");
                    return false;
                }
                var asked = constituentIds.Where(id => !string.IsNullOrWhiteSpace(id) && id != phraseWordId)
                    .Distinct(StringComparer.Ordinal).ToArray();
                var wanted = new List<string>();
                foreach (var id in asked)
                    if (await OwnedWordAsync(connection, transaction, owner, id, ct).ConfigureAwait(false) is not null)
                        wanted.Add(id);
                var shown = await connection.QueryAsync(transaction,
                    """
                    SELECT p."Id", p."ConstituentWordId" FROM "PhraseConstituent" p
                    JOIN "VocabularyWord" w ON w."Id" = p."ConstituentWordId"
                    WHERE p."PhraseWordId" = @phrase AND w."UserProfileId" = @owner
                    """, r => (Id: r.Str("Id"), Part: r.Str("ConstituentWordId")), ct, ("@phrase", phraseWordId),
                    ("@owner", owner)).ConfigureAwait(false);
                var removed = shown.Where(link => !wanted.Contains(link.Part)).ToList();
                var linked = shown.Select(link => link.Part).ToHashSet(StringComparer.Ordinal);
                var added = wanted.Where(id => !linked.Contains(id)).ToList();
                if (removed.Count == 0 && added.Count == 0)
                    return true;
                var now = DateTime.UtcNow;
                foreach (var link in removed)
                    await connection.ExecuteAsync(transaction, "DELETE FROM \"PhraseConstituent\" WHERE \"Id\" = @id", ct,
                        ("@id", link.Id)).ConfigureAwait(false);
                foreach (var part in added)
                    await connection.ExecuteAsync(transaction,
                        """
                        INSERT INTO "PhraseConstituent" ("Id", "PhraseWordId", "ConstituentWordId", "CreatedAt")
                        VALUES (@id, @phrase, @part, @now)
                        """, ct, ("@id", SyncIds.PhrasePart(phraseWordId, part)), ("@phrase", phraseWordId),
                        ("@part", part), ("@now", now)).ConfigureAwait(false);
                await DeviceOutbox.EnqueuePhrasePartsAsync(connection, transaction, owner, phraseWordId, wanted, now, ct)
                    .ConfigureAwait(false);
                return true;
            }, ct);

    public async Task<VocabularyWordSaveResult> SaveLearnersVocabularyWordAsync(
        VocabularyWord word, string? userProfileId, CancellationToken ct = default,
        IReadOnlyCollection<string>? resourceIds = null)
    {
        if (word is null)
            return VocabularyWordSaveResult.NotLearnersOwn;
        var saved = await WriteAsync<int?>(userProfileId, nameof(SaveLearnersVocabularyWordAsync), null,
            async (connection, transaction, owner) => await SaveWordCoreAsync(connection, transaction, owner, word,
                resourceIds).ConfigureAwait(false), ct).ConfigureAwait(false);
        return saved switch
        {
            ILearningResourceAppStore.ResourceGone => VocabularyWordSaveResult.ResourceGone,
            null or < 0 => VocabularyWordSaveResult.NotLearnersOwn,
            _ => VocabularyWordSaveResult.Saved,
        };
    }

    /// <summary>
    /// Deletes the owner's word on this device and queues <c>vocabulary.delete</c>: the server hides
    /// it and keeps its answers, progress and history. Each owner has their own database, so no
    /// one else's data on the device can use the word.
    /// </summary>
    public Task<VocabularyWordDeleteResult> DeleteVocabularyWordAsync(
        string wordId, string? userProfileId = null, CancellationToken ct = default) =>
        WriteAsync(userProfileId, nameof(DeleteVocabularyWordAsync), VocabularyWordDeleteResult.NotFound,
            async (connection, transaction, owner) =>
            {
                if (string.IsNullOrWhiteSpace(wordId)
                    || await OwnedWordAsync(connection, transaction, owner, wordId, ct).ConfigureAwait(false) is null)
                    return VocabularyWordDeleteResult.NotFound;
                await HideWordAsync(connection, transaction, owner, wordId, ct).ConfigureAwait(false);
                await DeviceOutbox.EnqueueVocabularyDeleteAsync(connection, transaction, owner, wordId, DateTime.UtcNow, ct)
                    .ConfigureAwait(false);
                return VocabularyWordDeleteResult.Deleted;
            }, ct);

    public async Task<VocabularyBulkDeleteResult> BulkDeleteVocabularyWordsAsync(
        List<string> vocabularyWordIds, string? userProfileId = null, CancellationToken ct = default)
    {
        int deleted = 0, notFound = 0;
        foreach (var id in (vocabularyWordIds ?? []).Distinct(StringComparer.Ordinal))
        {
            if (await DeleteVocabularyWordAsync(id, userProfileId, ct).ConfigureAwait(false) == VocabularyWordDeleteResult.Deleted)
                deleted++;
            else
                notFound++;
        }
        return new VocabularyBulkDeleteResult(deleted, 0, 0, notFound, 0);
    }

    public Task<int> BulkUpdateLemmasAsync(Dictionary<string, string> wordIdToLemma, string? userProfileId = null) =>
        wordIdToLemma is not { Count: > 0 }
            ? Task.FromResult(0)
            : WriteAsync(userProfileId, nameof(BulkUpdateLemmasAsync), 0, (connection, transaction, owner) =>
                BulkEditWordsAsync(connection, transaction, owner, wordIdToLemma.Keys, word =>
                    wordIdToLemma.TryGetValue(word.Id, out var lemma) && !string.Equals(lemma, word.Lemma, StringComparison.Ordinal)
                        ? ("Lemma", lemma, word.Lemma) : null, default), default);

    public Task<int> BulkSetLanguageAsync(List<string> vocabularyWordIds, string language, string? userProfileId = null) =>
        vocabularyWordIds is not { Count: > 0 } || string.IsNullOrWhiteSpace(language)
            ? Task.FromResult(0)
            : WriteAsync(userProfileId, nameof(BulkSetLanguageAsync), 0, (connection, transaction, owner) =>
                BulkEditWordsAsync(connection, transaction, owner, vocabularyWordIds, word =>
                    string.Equals(word.Language, language, StringComparison.Ordinal) ? null : ("Language", language, word.Language),
                    default), default);

    public Task<int> BulkAddTagsAsync(List<string> vocabularyWordIds, IEnumerable<string> tagsToAdd, string? userProfileId = null)
    {
        var added = (tagsToAdd ?? []).Where(tag => !string.IsNullOrWhiteSpace(tag)).Select(tag => tag.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (vocabularyWordIds is not { Count: > 0 } || added.Count == 0)
            return Task.FromResult(0);
        return WriteAsync(userProfileId, nameof(BulkAddTagsAsync), 0, (connection, transaction, owner) =>
            BulkEditWordsAsync(connection, transaction, owner, vocabularyWordIds, word =>
            {
                var existing = (word.Tags ?? string.Empty)
                    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
                var fresh = added.Where(tag => !existing.Any(e => string.Equals(e, tag, StringComparison.OrdinalIgnoreCase)))
                    .ToList();
                return fresh.Count == 0 ? null : ("Tags", string.Join(", ", existing.Concat(fresh)), word.Tags);
            }, default), default);
    }
}
