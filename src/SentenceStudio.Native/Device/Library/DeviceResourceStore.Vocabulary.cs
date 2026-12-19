using Microsoft.Data.Sqlite;
using SentenceStudio.Data;
using SentenceStudio.DeviceData;
using SentenceStudio.DeviceData.Sync;
using SentenceStudio.Native.Device.Progress;
using SentenceStudio.Native.Device.Quiz;
using SentenceStudio.Native.Device.Stores;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Device.Library;

public sealed partial class DeviceResourceStore
{
    // The Vocabulary list and word editor. Only the owner's own words are shown or changed. The
    // list is five queries however many words there are (the Captain has about 3,000).

    public Task<NativeVocabularyCatalog> ListOwnedVocabularyAsync(string owner, CancellationToken cancellationToken) =>
        ReadAsync(owner, new NativeVocabularyCatalog(false, [], []), async connection =>
        {
            var words = await connection.QueryAsync("SELECT * FROM \"VocabularyWord\" WHERE \"UserProfileId\" = @owner",
                DeviceRows.ReadVocabularyWord, cancellationToken, ("@owner", owner)).ConfigureAwait(false);
            var progress = (await connection.QueryAsync(
                "SELECT * FROM \"VocabularyProgress\" WHERE \"UserId\" = @owner",
                DeviceRows.ReadVocabularyProgress, cancellationToken, ("@owner", owner)).ConfigureAwait(false))
                .GroupBy(row => row.VocabularyWordId, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.OrderByDescending(row => row.UpdatedAt).First(),
                    StringComparer.Ordinal);
            var exampleCounts = (await connection.QueryAsync(
                "SELECT \"VocabularyWordId\", COUNT(*) AS \"N\" FROM \"ExampleSentence\" WHERE \"UserProfileId\" = @owner GROUP BY \"VocabularyWordId\"",
                r => (Id: r.Str("VocabularyWordId"), Count: r.Int("N")), cancellationToken, ("@owner", owner))
                .ConfigureAwait(false)).ToDictionary(row => row.Id, row => row.Count, StringComparer.Ordinal);
            var resources = await OwnedResourcesAsync(connection, null, owner, cancellationToken).ConfigureAwait(false);
            var byId = resources.ToDictionary(resource => resource.Id, StringComparer.Ordinal);
            var links = (await connection.QueryAsync(
                """
                SELECT m."VocabularyWordId", m."ResourceId" FROM "ResourceVocabularyMapping" m
                JOIN "LearningResource" r ON r."Id" = m."ResourceId" WHERE r."UserProfileId" = @owner
                """, r => (Word: r.Str("VocabularyWordId"), Resource: r.Str("ResourceId")), cancellationToken,
                ("@owner", owner)).ConfigureAwait(false))
                .GroupBy(link => link.Word, StringComparer.Ordinal)
                .ToDictionary(group => group.Key,
                    group => group.Select(link => link.Resource).Distinct(StringComparer.Ordinal)
                        .Where(byId.ContainsKey).Select(id => byId[id]).ToArray(), StringComparer.Ordinal);
            var mode = await DeviceQuizRows.LearningModeAsync(connection, null, owner, cancellationToken)
                .ConfigureAwait(false);
            var entries = words.Select(word =>
            {
                progress.TryGetValue(word.Id, out var own);
                return VocabularyEntry(word, links.GetValueOrDefault(word.Id) ?? [], own,
                    exampleCounts.GetValueOrDefault(word.Id), mode);
            }).OrderByDescending(entry => entry.CreatedAt).ThenBy(entry => entry.Id, StringComparer.Ordinal).ToArray();
            return new NativeVocabularyCatalog(true, entries, resources) { Mode = mode };
        }, cancellationToken);

    public Task<NativeVocabularyDetail?> GetOwnedVocabularyAsync(
        string owner, string wordId, CancellationToken cancellationToken) =>
        ReadAsync<NativeVocabularyDetail?>(owner, null, async connection =>
        {
            if (string.IsNullOrWhiteSpace(wordId))
                return null;
            var word = await OwnedWordAsync(connection, null, owner, wordId, cancellationToken).ConfigureAwait(false);
            if (word is null)
                return null;
            var available = await OwnedResourcesAsync(connection, null, owner, cancellationToken).ConfigureAwait(false);
            var associated = await connection.QueryAsync(
                """
                SELECT DISTINCT m."ResourceId" FROM "ResourceVocabularyMapping" m
                JOIN "LearningResource" r ON r."Id" = m."ResourceId"
                WHERE m."VocabularyWordId" = @word AND r."UserProfileId" = @owner
                """, r => r.Str("ResourceId"), cancellationToken, ("@word", wordId), ("@owner", owner))
                .ConfigureAwait(false);
            var associatedIds = associated.ToHashSet(StringComparer.Ordinal);
            var ownProgress = await DeviceQuizRows.FindProgressAsync(connection, null, owner, wordId, cancellationToken)
                .ConfigureAwait(false);
            var examples = await ExampleRowsAsync(connection, null, owner, wordId, cancellationToken).ConfigureAwait(false);
            var hasConstituentLinks = await connection.ExistsAsync(
                "SELECT 1 FROM \"PhraseConstituent\" WHERE \"PhraseWordId\" = @word", cancellationToken,
                ("@word", wordId)).ConfigureAwait(false);
            // A part another learner owns, or no one owns, is not shown.
            var constituents = (await connection.QueryAsync(
                """
                SELECT w."Id", w."TargetLanguageTerm", w."NativeLanguageTerm" FROM "PhraseConstituent" p
                JOIN "VocabularyWord" w ON w."Id" = p."ConstituentWordId"
                WHERE p."PhraseWordId" = @word AND w."UserProfileId" = @owner
                """, r => new NativeVocabularyConstituent(r.Str("Id"),
                    NativeShownTerm.Of(r.StrOrNull("TargetLanguageTerm")),
                    NativeShownTerm.Of(r.StrOrNull("NativeLanguageTerm"))),
                cancellationToken, ("@word", wordId), ("@owner", owner)).ConfigureAwait(false));
            var history = ownProgress is null
                ? new List<NativeVocabularyHistory>()
                : await connection.QueryAsync(
                    """
                    SELECT c."Id", c."Activity", c."LearnedAt", c."WasCorrect", c."InputMode", c."ContextType",
                        (SELECT r."Title" FROM "LearningResource" r
                         WHERE r."Id" = c."LearningResourceId" AND r."UserProfileId" = @owner) AS "ResourceTitle"
                    FROM "VocabularyLearningContext" c WHERE c."VocabularyProgressId" = @progress
                    ORDER BY c."LearnedAt" DESC
                    """, r => new NativeVocabularyHistory(r.Str("Id"), r.Str("Activity"), r.Time("LearnedAt"),
                        r.Bool("WasCorrect"), r.Str("InputMode") == "Passive" || r.StrOrNull("ContextType") == "Exposure",
                        r.StrOrNull("ResourceTitle")), cancellationToken,
                    ("@progress", ownProgress.Id), ("@owner", owner)).ConfigureAwait(false);
            var mode = await DeviceQuizRows.LearningModeAsync(connection, null, owner, cancellationToken)
                .ConfigureAwait(false);
            var entry = VocabularyEntry(word, available.Where(resource => associatedIds.Contains(resource.Id)).ToArray(),
                ownProgress, examples.Count, mode);
            var draft = new NativeVocabularyEditDraft(word.Id, word.UpdatedAt,
                NativeShownTerm.Of(word.TargetLanguageTerm), NativeShownTerm.Of(word.NativeLanguageTerm),
                word.Lemma, word.Language, word.Tags, word.MnemonicText, word.MnemonicImageUri, word.LexicalUnitType,
                associated);
            var progressSnapshot = ownProgress is null ? null
                : new NativeVocabularyProgress(VocabularyKnownRule.Status(ownProgress, mode),
                    VocabularyKnownRule.IsKnown(ownProgress, mode), ownProgress.MasteryScore, ownProgress.CurrentStreak,
                    ownProgress.ProductionInStreak, ownProgress.NextReviewDate, ownProgress.TotalAttempts);
            // Rows another learner holds do not exist in an owner's own database, so nothing blocks a delete:
            // the server hides the word and keeps its history.
            return new NativeVocabularyDetail(entry, draft, available, progressSnapshot, history, examples,
                constituents, hasConstituentLinks, NativeVocabularyDeleteBlock.None)
            {
                Mode = mode, KnownSource = VocabularyKnownRule.Source(ownProgress, mode),
                StoredTargetTerm = word.TargetLanguageTerm,
            };
        }, cancellationToken);

    public Task<bool> OwnsVocabularyAsync(string owner, string wordId, CancellationToken cancellationToken) =>
        ReadAsync(owner, false, connection => connection.ExistsAsync(
            "SELECT 1 FROM \"VocabularyWord\" WHERE \"Id\" = @id AND \"UserProfileId\" = @owner", cancellationToken,
            ("@id", wordId ?? string.Empty), ("@owner", owner)), cancellationToken);

    public Task<NativeVocabularyMarkResult> ApplyLearnerActionAsync(
        string owner, IReadOnlyCollection<string> wordIds, VocabularyLearnerAction action,
        CancellationToken cancellationToken) =>
        WriteAsync(owner, new NativeVocabularyMarkResult(0, RefusalKey: "Vocabulary_MarkRefusedNotYours"),
            async (connection, transaction) =>
            {
                if (wordIds is null || wordIds.Count == 0)
                    return new NativeVocabularyMarkResult(0, RefusalKey: "Vocabulary_MarkRefusedNotYours");
                var marked = await DeviceLearnerMarks.ApplyAsync(connection, transaction, owner, wordIds, action, logger,
                    cancellationToken).ConfigureAwait(false);
                return marked.Changed == 0
                    ? new NativeVocabularyMarkResult(0, RefusalKey: marked.RefusalKey ?? "Vocabulary_MarkRefusedNotYours")
                    : new NativeVocabularyMarkResult(marked.Changed);
            }, cancellationToken);

    public Task<NativeVocabularyMarkResult> SetOwnedVocabularyLanguageAsync(
        string owner, IReadOnlyCollection<string> wordIds, string language, CancellationToken cancellationToken) =>
        !SentenceStudio.Common.Constants.Languages.Contains(language, StringComparer.Ordinal)
            ? Task.FromResult(new NativeVocabularyMarkResult(0))
            : BulkEditAsync(owner, wordIds, word => string.Equals(word.Language, language, StringComparison.Ordinal)
                ? null : ("Language", language, word.Language), cancellationToken);

    public Task<NativeVocabularyMarkResult> AddOwnedVocabularyTagsAsync(
        string owner, IReadOnlyCollection<string> wordIds, IReadOnlyCollection<string> tags,
        CancellationToken cancellationToken)
    {
        var added = (tags ?? []).Where(tag => !string.IsNullOrWhiteSpace(tag)).Select(tag => tag.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (added.Count == 0)
            return Task.FromResult(new NativeVocabularyMarkResult(0));
        return BulkEditAsync(owner, wordIds, word =>
        {
            var existing = (word.Tags ?? string.Empty)
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
            var fresh = added.Where(tag => !existing.Any(e => string.Equals(e, tag, StringComparison.OrdinalIgnoreCase)))
                .ToList();
            return fresh.Count == 0 ? null : ("Tags", string.Join(", ", existing.Concat(fresh)), word.Tags);
        }, cancellationToken);
    }

    /// <summary>One column changed on each of the owner's named words, queued as one field-by-field update per word.</summary>
    private Task<NativeVocabularyMarkResult> BulkEditAsync(string owner, IReadOnlyCollection<string> wordIds,
        Func<VocabularyWord, (string Column, object? Value, object? Before)?> change, CancellationToken cancellationToken) =>
        WriteAsync(owner, new NativeVocabularyMarkResult(0), async (connection, transaction) =>
        {
            if (wordIds is null || wordIds.Count == 0)
                return new NativeVocabularyMarkResult(0);
            var changed = 0;
            foreach (var chunk in wordIds.Distinct(StringComparer.Ordinal).Chunk(500))
            {
                var ids = Sql.InList("w", chunk);
                var words = await connection.QueryAsync(transaction,
                    $"SELECT * FROM \"VocabularyWord\" WHERE \"UserProfileId\" = @owner AND \"Id\" IN ({ids.Placeholders})",
                    DeviceRows.ReadVocabularyWord, cancellationToken, [("@owner", owner), .. ids.Args]).ConfigureAwait(false);
                foreach (var word in words)
                {
                    if (change(word) is not { } edit)
                        continue;
                    var now = Later(word.UpdatedAt);
                    await connection.ExecuteAsync(transaction,
                        $"UPDATE \"VocabularyWord\" SET \"{edit.Column}\" = @value, \"UpdatedAt\" = @now WHERE \"Id\" = @id AND \"UserProfileId\" = @owner",
                        cancellationToken, ("@value", edit.Value), ("@now", now), ("@id", word.Id), ("@owner", owner))
                        .ConfigureAwait(false);
                    await DeviceOutbox.EnqueueVocabularyUpdateAsync(connection, transaction, owner, word.Id,
                        [(edit.Column, edit.Value, edit.Before)], now, cancellationToken).ConfigureAwait(false);
                    changed++;
                }
            }
            return new NativeVocabularyMarkResult(changed);
        }, cancellationToken);

    /// <summary>Now, or just after <paramref name="stored"/> when the clock is behind it, so an edit always moves the time on.</summary>
    private static DateTime Later(DateTime stored)
    {
        var now = DateTime.UtcNow;
        return now <= stored ? stored.AddTicks(10) : now;
    }

    public Task<NativeVocabularySaveStatus> SaveOwnedVocabularyAsync(
        string owner, NativeVocabularyEditDraft draft, CancellationToken cancellationToken) =>
        WriteAsync(owner, NativeVocabularySaveStatus.NotFoundOrForbidden, async (connection, transaction) =>
        {
            if (draft is null || string.IsNullOrWhiteSpace(draft.Id))
                return NativeVocabularySaveStatus.NotFoundOrForbidden;
            if (string.IsNullOrWhiteSpace(draft.TargetTerm) || string.IsNullOrWhiteSpace(draft.NativeTerm)
                || !Enum.IsDefined(draft.LexicalUnitType) || draft.ResourceIds is null)
                return NativeVocabularySaveStatus.Invalid;
            var word = await OwnedWordAsync(connection, transaction, owner, draft.Id, cancellationToken)
                .ConfigureAwait(false);
            if (word is null)
                return NativeVocabularySaveStatus.NotFoundOrForbidden;
            if (word.UpdatedAt != draft.OriginalUpdatedAt)
                return NativeVocabularySaveStatus.Conflict;
            if (draft.LexicalUnitType is LexicalUnitType.Unknown or LexicalUnitType.Idiom
                && word.LexicalUnitType != draft.LexicalUnitType)
                return NativeVocabularySaveStatus.Invalid;
            if (word.LexicalUnitType != draft.LexicalUnitType && await connection.ExistsAsync(transaction,
                    "SELECT 1 FROM \"PhraseConstituent\" WHERE \"PhraseWordId\" = @id", cancellationToken,
                    ("@id", draft.Id)).ConfigureAwait(false))
                return NativeVocabularySaveStatus.Invalid;

            var selectedIds = draft.ResourceIds.ToHashSet(StringComparer.Ordinal);
            var selected = await ResourcesByIdAsync(connection, transaction, owner, selectedIds, cancellationToken)
                .ConfigureAwait(false);
            if (selected.Count != selectedIds.Count)
                return NativeVocabularySaveStatus.NotFoundOrForbidden;
            var current = await connection.QueryAsync(transaction,
                """
                SELECT DISTINCT m."ResourceId", r."IsSmartResource" FROM "ResourceVocabularyMapping" m
                JOIN "LearningResource" r ON r."Id" = m."ResourceId"
                WHERE m."VocabularyWordId" = @word AND r."UserProfileId" = @owner
                """, r => (Id: r.Str("ResourceId"), Smart: r.Bool("IsSmartResource")), cancellationToken,
                ("@word", draft.Id), ("@owner", owner)).ConfigureAwait(false);
            var currentIds = current.Select(row => row.Id).ToHashSet(StringComparer.Ordinal);
            // A smart list fills itself: its links are never added or removed here.
            if (selected.Any(resource => resource.Smart && !currentIds.Contains(resource.Id))
                || current.Any(row => row.Smart && !selectedIds.Contains(row.Id)))
                return NativeVocabularySaveStatus.Invalid;
            if (await HasOwnedDuplicateAsync(connection, transaction, owner, draft, cancellationToken).ConfigureAwait(false))
                return NativeVocabularySaveStatus.Duplicate;

            var edited = new List<(string Column, object? Value, object? Before)>();
            void Set(string column, string? value, string? before)
            {
                if (!string.Equals(value, before, StringComparison.Ordinal))
                    edited.Add((column, value, before));
            }
            var target = draft.TargetTerm.Trim();
            var native = draft.NativeTerm.Trim();
            var language = string.IsNullOrWhiteSpace(draft.Language) ? null : draft.Language.Trim();
            Set("TargetLanguageTerm", target, word.TargetLanguageTerm);
            Set("NativeLanguageTerm", native, word.NativeLanguageTerm);
            Set("Lemma", draft.Lemma?.Trim(), word.Lemma);
            Set("Language", language, word.Language);
            Set("Tags", draft.Tags?.Trim(), word.Tags);
            Set("MnemonicText", draft.MnemonicText?.Trim(), word.MnemonicText);
            Set("MnemonicImageUri", draft.MnemonicImageUri?.Trim(), word.MnemonicImageUri);
            if (word.LexicalUnitType != draft.LexicalUnitType)
                edited.Add(("LexicalUnitType", draft.LexicalUnitType, word.LexicalUnitType));

            var now = Later(word.UpdatedAt);
            await connection.ExecuteAsync(transaction,
                """
                UPDATE "VocabularyWord" SET "TargetLanguageTerm" = @target, "NativeLanguageTerm" = @native,
                    "Lemma" = @lemma, "Language" = @language, "Tags" = @tags, "MnemonicText" = @mnemonic,
                    "MnemonicImageUri" = @image, "LexicalUnitType" = @type, "UpdatedAt" = @now
                WHERE "Id" = @id AND "UserProfileId" = @owner
                """, cancellationToken, ("@target", target), ("@native", native), ("@lemma", draft.Lemma?.Trim()),
                ("@language", language), ("@tags", draft.Tags?.Trim()), ("@mnemonic", draft.MnemonicText?.Trim()),
                ("@image", draft.MnemonicImageUri?.Trim()), ("@type", draft.LexicalUnitType), ("@now", now),
                ("@id", draft.Id), ("@owner", owner)).ConfigureAwait(false);
            if (edited.Count > 0)
                await DeviceOutbox.EnqueueVocabularyUpdateAsync(connection, transaction, owner, draft.Id, edited, now,
                    cancellationToken).ConfigureAwait(false);

            var removed = currentIds.Where(id => !selectedIds.Contains(id)).ToList();
            var added = selectedIds.Where(id => !currentIds.Contains(id)).ToList();
            foreach (var resourceId in removed)
            {
                await connection.ExecuteAsync(transaction,
                    "DELETE FROM \"ResourceVocabularyMapping\" WHERE \"ResourceId\" = @r AND \"VocabularyWordId\" = @w",
                    cancellationToken, ("@r", resourceId), ("@w", draft.Id)).ConfigureAwait(false);
                await DeviceOutbox.EnqueueResourceLinksAsync(connection, transaction, owner, resourceId, [draft.Id], false,
                    now, cancellationToken).ConfigureAwait(false);
            }
            foreach (var resourceId in added)
            {
                await DeviceLibraryRows.LinkAsync(connection, transaction, resourceId, draft.Id, cancellationToken)
                    .ConfigureAwait(false);
                await DeviceOutbox.EnqueueResourceLinksAsync(connection, transaction, owner, resourceId, [draft.Id], true,
                    now, cancellationToken).ConfigureAwait(false);
            }
            return NativeVocabularySaveStatus.Saved;
        }, cancellationToken);

    public Task<NativeVocabularyCreateResult> CreateOwnedVocabularyAsync(
        string owner, NativeVocabularyEditDraft draft, CancellationToken cancellationToken) =>
        WriteAsync(owner, new NativeVocabularyCreateResult(NativeVocabularySaveStatus.NotFoundOrForbidden),
            async (connection, transaction) =>
            {
                if (draft is null)
                    return new NativeVocabularyCreateResult(NativeVocabularySaveStatus.NotFoundOrForbidden);
                if (string.IsNullOrWhiteSpace(draft.TargetTerm) || string.IsNullOrWhiteSpace(draft.NativeTerm)
                    || draft.LexicalUnitType is not (LexicalUnitType.Word or LexicalUnitType.Phrase or LexicalUnitType.Sentence)
                    || draft.ResourceIds is null)
                    return new NativeVocabularyCreateResult(NativeVocabularySaveStatus.Invalid);
                var selectedIds = draft.ResourceIds.ToHashSet(StringComparer.Ordinal);
                var selected = await ResourcesByIdAsync(connection, transaction, owner, selectedIds, cancellationToken)
                    .ConfigureAwait(false);
                if (selected.Count != selectedIds.Count)
                    return new NativeVocabularyCreateResult(NativeVocabularySaveStatus.NotFoundOrForbidden);
                if (selected.Any(resource => resource.Smart))
                    return new NativeVocabularyCreateResult(NativeVocabularySaveStatus.Invalid);
                if (await HasOwnedDuplicateAsync(connection, transaction, owner, draft, cancellationToken).ConfigureAwait(false))
                    return new NativeVocabularyCreateResult(NativeVocabularySaveStatus.Duplicate);
                var now = DateTime.UtcNow;
                var word = new VocabularyWord
                {
                    Id = Guid.NewGuid().ToString(), UserProfileId = owner,
                    TargetLanguageTerm = draft.TargetTerm.Trim(), NativeLanguageTerm = draft.NativeTerm.Trim(),
                    Lemma = Clean(draft.Lemma), Language = Clean(draft.Language), Tags = Clean(draft.Tags),
                    MnemonicText = Clean(draft.MnemonicText), MnemonicImageUri = Clean(draft.MnemonicImageUri),
                    LexicalUnitType = draft.LexicalUnitType, CreatedAt = now, UpdatedAt = now,
                };
                await DeviceLibraryRows.InsertWordAsync(connection, transaction, word, cancellationToken).ConfigureAwait(false);
                foreach (var resourceId in selectedIds)
                    await DeviceLibraryRows.LinkAsync(connection, transaction, resourceId, word.Id, cancellationToken)
                        .ConfigureAwait(false);
                await DeviceOutbox.EnqueueVocabularyCreateAsync(connection, transaction, owner, word.Id,
                    DeviceLibraryRows.WordFields(word), selectedIds.ToList(), now, cancellationToken).ConfigureAwait(false);
                return new NativeVocabularyCreateResult(NativeVocabularySaveStatus.Saved, word.Id);
            }, cancellationToken);

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    /// <summary>
    /// Deletes the owner's word on this device and queues <c>vocabulary.delete</c>: the server hides
    /// it and keeps its answers, progress and history. Its links, phrase parts and minimal pairs go
    /// here as they do there; its progress and answers stay.
    /// </summary>
    public Task<NativeVocabularyDeleteStatus> DeleteOwnedVocabularyAsync(
        string owner, string wordId, CancellationToken cancellationToken) =>
        WriteAsync(owner, NativeVocabularyDeleteStatus.NotFoundOrForbidden, async (connection, transaction) =>
        {
            if (string.IsNullOrWhiteSpace(wordId)
                || await OwnedWordAsync(connection, transaction, owner, wordId, cancellationToken).ConfigureAwait(false) is null)
                return NativeVocabularyDeleteStatus.NotFoundOrForbidden;
            await HideWordAsync(connection, transaction, owner, wordId, cancellationToken).ConfigureAwait(false);
            await DeviceOutbox.EnqueueVocabularyDeleteAsync(connection, transaction, owner, wordId, DateTime.UtcNow,
                cancellationToken).ConfigureAwait(false);
            return NativeVocabularyDeleteStatus.Deleted;
        }, cancellationToken);

    /// <summary>Removes the word's row, links, phrase parts and minimal pairs; answers and progress stay (history is kept).</summary>
    private static async Task HideWordAsync(SqliteConnection connection, SqliteTransaction transaction, string owner,
        string wordId, CancellationToken cancellationToken)
    {
        await connection.ExecuteAsync(transaction,
            """
            DELETE FROM "ResourceVocabularyMapping" WHERE "VocabularyWordId" = @id
              AND "ResourceId" IN (SELECT "Id" FROM "LearningResource" WHERE "UserProfileId" = @owner);
            DELETE FROM "PhraseConstituent" WHERE "PhraseWordId" = @id OR "ConstituentWordId" = @id;
            DELETE FROM "MinimalPair" WHERE "UserId" = @owner AND (@id IN ("VocabularyWordAId", "VocabularyWordBId"));
            DELETE FROM "VocabularyWord" WHERE "Id" = @id AND "UserProfileId" = @owner;
            """, cancellationToken, ("@id", wordId), ("@owner", owner)).ConfigureAwait(false);
    }

    // Reads shared by the browser, the examples and the duplicates.

    internal static async Task<VocabularyWord?> OwnedWordAsync(SqliteConnection connection, SqliteTransaction? transaction,
        string owner, string wordId, CancellationToken cancellationToken) =>
        await connection.FirstOrDefaultAsync(transaction,
            "SELECT * FROM \"VocabularyWord\" WHERE \"Id\" = @id AND \"UserProfileId\" = @owner",
            DeviceRows.ReadVocabularyWord, cancellationToken, ("@id", wordId), ("@owner", owner)).ConfigureAwait(false);

    private static Task<List<NativeVocabularyResource>> OwnedResourcesAsync(SqliteConnection connection,
        SqliteTransaction? transaction, string owner, CancellationToken cancellationToken) =>
        connection.QueryAsync(transaction,
            """
            SELECT "Id", "Title", "Language", "IsSmartResource" FROM "LearningResource"
            WHERE "UserProfileId" = @owner ORDER BY "Title", "Id"
            """, r => new NativeVocabularyResource(r.Str("Id"), r.StrOrNull("Title") ?? string.Empty,
                r.StrOrNull("Language"), r.Bool("IsSmartResource")), cancellationToken, ("@owner", owner));

    private static async Task<List<(string Id, bool Smart)>> ResourcesByIdAsync(SqliteConnection connection,
        SqliteTransaction? transaction, string owner, IReadOnlyCollection<string> ids, CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
            return [];
        var list = Sql.InList("r", ids);
        return await connection.QueryAsync(transaction,
            $"SELECT \"Id\", \"IsSmartResource\" FROM \"LearningResource\" WHERE \"UserProfileId\" = @owner AND \"Id\" IN ({list.Placeholders})",
            r => (r.Str("Id"), r.Bool("IsSmartResource")), cancellationToken, [("@owner", owner), .. list.Args])
            .ConfigureAwait(false);
    }

    /// <summary>One of the owner's other words has the draft's terms (the shared duplicate rule on normalized terms).</summary>
    private static async Task<bool> HasOwnedDuplicateAsync(SqliteConnection connection, SqliteTransaction transaction,
        string owner, NativeVocabularyEditDraft draft, CancellationToken cancellationToken)
    {
        var targetKey = VocabularyDuplicatePolicy.NormalizeTargetTerm(draft.TargetTerm);
        var nativeKey = VocabularyDuplicatePolicy.NormalizeKeyPart(draft.NativeTerm);
        var candidates = await connection.QueryAsync(transaction,
            "SELECT \"TargetLanguageTerm\", \"NativeLanguageTerm\" FROM \"VocabularyWord\" WHERE \"UserProfileId\" = @owner AND \"Id\" <> @id",
            r => (Target: r.StrOrNull("TargetLanguageTerm"), Native: r.StrOrNull("NativeLanguageTerm")),
            cancellationToken, ("@owner", owner), ("@id", draft.Id ?? string.Empty)).ConfigureAwait(false);
        return candidates.Any(candidate =>
            VocabularyDuplicatePolicy.NormalizeTargetTerm(candidate.Target) == targetKey
            && VocabularyDuplicatePolicy.NormalizeKeyPart(candidate.Native) == nativeKey);
    }

    private static NativeVocabularyEntry VocabularyEntry(VocabularyWord word,
        IReadOnlyList<NativeVocabularyResource> resources, VocabularyProgress? progress, int exampleCount, LearningMode mode)
    {
        var (_, encodingLabel) = EncodingScoreHelper.CalculateWithLabel(word, exampleCount);
        return new NativeVocabularyEntry(word.Id, NativeShownTerm.Of(word.TargetLanguageTerm),
            NativeShownTerm.Of(word.NativeLanguageTerm), word.LexicalUnitType, word.Tags, word.Lemma, word.Language,
            word.CreatedAt, word.UpdatedAt, encodingLabel, VocabularyKnownRule.Status(progress, mode),
            VocabularyKnownRule.IsKnown(progress, mode), resources);
    }
}
