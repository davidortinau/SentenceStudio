using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using SentenceStudio.Contracts.Sync;
using SentenceStudio.Data;
using SentenceStudio.DeviceData;
using SentenceStudio.DeviceData.Sync;
using SentenceStudio.Native.Device.Stores;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Device.Library;

/// <summary>
/// Duplicate decisions on the device (docs/duplicate-merge-ai-plan.md): copies kept apart, a merge
/// recorded as a decision (the AI's calls), Undo, and the AI's groups and calls. Each is made here
/// at once, with the decision row under the ID every client gives it
/// (<see cref="SyncIds.VocabularyDuplicateDecision"/>), and queued as its sync change
/// (<c>vocabulary.keepApart</c>, <c>vocabulary.merge</c> with its decision,
/// <c>vocabulary.undoDecision</c>); the server applies the same rules and its rows replace these on
/// the next pull. Each runs inside the caller's write, for the owner of the device database.
/// </summary>
internal static class DeviceDuplicateDecisions
{
    /// <summary>
    /// Keeps the owner's copies of one term apart, each with the meaning and language named for it
    /// (null keeps its own). False, with nothing written, unless they are two or more of the owner's
    /// words of one term.
    /// </summary>
    internal static async Task<bool> KeepApartAsync(SqliteConnection connection, SqliteTransaction transaction,
        ILogger logger, string owner, IReadOnlyList<SyncDuplicateCopy> copies, VocabularyDuplicateDecider decidedBy,
        string? reason, CancellationToken cancellationToken)
    {
        var ids = copies.Select(copy => copy.Id).Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.Ordinal).ToArray();
        if (ids.Length < 2 || ids.Length != copies.Count)
        {
            logger.LogWarning("Keeping duplicates apart needs two or more distinct copies; nothing recorded.");
            return false;
        }
        var words = await WordsAsync(connection, transaction, owner, ids, cancellationToken).ConfigureAwait(false);
        var keys = words.Values.Select(word => VocabularyDuplicatePolicy.NormalizeTargetTerm(word.TargetLanguageTerm))
            .Distinct(StringComparer.Ordinal).ToList();
        if (words.Count != ids.Length || keys.Count != 1 || keys[0].Length == 0)
        {
            logger.LogWarning(
                "Keeping duplicates apart: the {Count} copies are not all the owner's words of one term; nothing recorded.",
                ids.Length);
            return false;
        }

        var changing = copies.Where(copy => VocabularyDuplicateFields.Changes(words[copy.Id], copy.Meaning, copy.Language))
            .Select(copy => copy.Id).ToArray();
        var before = changing.Length == 0 ? null
            : await SnapshotAsync(connection, transaction, owner, changing, cancellationToken).ConfigureAwait(false);
        foreach (var copy in copies)
            await ClarifyAsync(connection, transaction, owner, words[copy.Id], copy.Meaning, copy.Language,
                cancellationToken).ConfigureAwait(false);
        var record = before is null ? null
            : new VocabularyDuplicateUndoRecord(before,
                await SnapshotAsync(connection, transaction, owner, changing, cancellationToken).ConfigureAwait(false))
                .ToJson();
        var decisionId = SyncIds.VocabularyDuplicateDecision(owner, VocabularyDuplicateDecisionKind.KeptApart, keys[0], ids);
        await RecordAsync(connection, transaction, decisionId, owner, keys[0], VocabularyDuplicateDecisionKind.KeptApart,
            ids, null, decidedBy, reason, record, cancellationToken).ConfigureAwait(false);
        await DeviceOutbox.EnqueueVocabularyKeepApartAsync(connection, transaction, owner, decisionId,
            new SyncVocabularyKeepApart(copies, decidedBy.ToString(), Trimmed(reason), keys[0]), DateTime.UtcNow,
            cancellationToken).ConfigureAwait(false);
        await DeviceMyWords.EnsureAsync(connection, transaction, owner, changing, null, cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Merges <paramref name="otherIds"/> into <paramref name="keeperId"/> (<see cref="DeviceLibraryWrites.MergeAsync"/>),
    /// gives the kept word <paramref name="meaning"/> and <paramref name="language"/>, and records
    /// the merge as a decision with what it changed, for Undo. Every copy must be one of the owner's
    /// words of <paramref name="termKey"/>.
    /// </summary>
    internal static async Task<(VocabularyMergeResult Result, string DecisionId)> MergeAndRecordAsync(
        SqliteConnection connection, SqliteTransaction transaction, ILogger logger, string owner, string keeperId,
        IReadOnlyList<string> otherIds, string termKey, string? meaning, string? language,
        VocabularyDuplicateDecider decidedBy, string? reason, CancellationToken cancellationToken)
    {
        var copyIds = otherIds.Prepend(keeperId).Distinct(StringComparer.Ordinal).ToArray();
        var decisionId = SyncIds.VocabularyDuplicateDecision(owner, VocabularyDuplicateDecisionKind.Merged, termKey, copyIds);
        var before = await SnapshotAsync(connection, transaction, owner, copyIds, cancellationToken).ConfigureAwait(false);
        if (before.Count != copyIds.Length
            || before.Any(word => VocabularyDuplicatePolicy.NormalizeTargetTerm(word.TargetLanguageTerm) != termKey))
            return (VocabularyMergeResult.Refused("Vocabulary_DuplicatesChangedSinceAi"), decisionId);

        var merged = await DeviceLibraryWrites.MergeAsync(connection, transaction, logger, owner, keeperId,
            copyIds.Skip(1).ToList(), cancellationToken,
            new SyncDuplicateRecord(termKey, decidedBy.ToString(), Trimmed(reason), Trimmed(meaning), Trimmed(language)))
            .ConfigureAwait(false);
        if (!merged.Changed)
            return (merged, decisionId);
        if (await DeviceLibraryWrites.OwnedWordAsync(connection, transaction, owner, keeperId, cancellationToken)
                .ConfigureAwait(false) is { } keeper)
        {
            await ClarifyAsync(connection, transaction, owner, keeper, meaning, language, cancellationToken)
                .ConfigureAwait(false);
            await DeviceMyWords.EnsureAsync(connection, transaction, owner, [keeperId], null, cancellationToken)
                .ConfigureAwait(false);
        }
        var after = await SnapshotAsync(connection, transaction, owner, [keeperId], cancellationToken).ConfigureAwait(false);
        await RecordAsync(connection, transaction, decisionId, owner, termKey, VocabularyDuplicateDecisionKind.Merged,
            copyIds, keeperId, decidedBy, reason, new VocabularyDuplicateUndoRecord(before, after).ToJson(),
            cancellationToken).ConfigureAwait(false);
        return (merged, decisionId);
    }

    /// <summary>
    /// Undoes one of the owner's decisions as the server does: the fields it changed go back unless
    /// edited since, a kept-apart decision stops hiding its copies, and an undone merge brings its
    /// copies back (<see cref="SyncIds.RestoredDuplicateCopy"/>) with their resources; the practice
    /// history stays on the kept word. False, with nothing written, when the decision is not the
    /// owner's, is undone already, or its kept word or undo record is gone.
    /// </summary>
    internal static async Task<bool> UndoAsync(SqliteConnection connection, SqliteTransaction transaction,
        ILogger logger, string owner, string decisionId, CancellationToken cancellationToken)
    {
        var decision = await connection.FirstOrDefaultAsync(transaction,
            """
            SELECT "Kind", "KeeperId", "Before", "UndoneAt" FROM "VocabularyDuplicateDecision"
            WHERE "Id" = @id AND "UserProfileId" = @owner
            """,
            r => (Kind: r.Str("Kind"), Keeper: r.StrOrNull("KeeperId"), Before: r.StrOrNull("Before"),
                Undone: r.StrOrNull("UndoneAt") is not null),
            cancellationToken, ("@id", decisionId), ("@owner", owner)).ConfigureAwait(false);
        if (decision.Kind is null || decision.Undone
            || !Enum.TryParse<VocabularyDuplicateDecisionKind>(decision.Kind, out var kind))
        {
            logger.LogWarning("Undo of a duplicate decision: it is not the owner's or is undone already.");
            return false;
        }
        var record = VocabularyDuplicateUndoRecord.FromJson(decision.Before);
        var words = new List<string>();
        if (kind == VocabularyDuplicateDecisionKind.Merged)
        {
            if (await UndoMergeAsync(connection, transaction, logger, owner, decisionId, decision.Keeper, record,
                    cancellationToken).ConfigureAwait(false) is not { } changed)
                return false;
            words.AddRange(changed);
        }
        if (kind == VocabularyDuplicateDecisionKind.KeptApart && record?.After is { } after)
        {
            words.AddRange(after.Select(snapshot => snapshot.Id));
            foreach (var then in after)
            {
                if (record.Words.FirstOrDefault(snapshot => snapshot.Id == then.Id) is { } snapshotBefore
                    && await DeviceLibraryWrites.OwnedWordAsync(connection, transaction, owner, then.Id, cancellationToken)
                        .ConfigureAwait(false) is { } word
                    && VocabularyDuplicateFields.RestoreUnchanged(word, snapshotBefore, then))
                    await UpdateWordAsync(connection, transaction, owner, word, cancellationToken).ConfigureAwait(false);
            }
        }
        var now = DateTime.UtcNow;
        await connection.ExecuteAsync(transaction,
            "UPDATE \"VocabularyDuplicateDecision\" SET \"UndoneAt\" = @now WHERE \"Id\" = @id AND \"UserProfileId\" = @owner",
            cancellationToken, ("@now", now), ("@id", decisionId), ("@owner", owner)).ConfigureAwait(false);
        await DeviceOutbox.EnqueueVocabularyUndoDecisionAsync(connection, transaction, owner,
            new SyncVocabularyUndoDecision(decisionId, words), now, cancellationToken).ConfigureAwait(false);
        // A copy brought back, or the kept word, can be left without a resource (one deleted since).
        await DeviceMyWords.EnsureAsync(connection, transaction, owner, words, null, cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// The groups for the AI to judge: those the rules leave for the learner to review, each copy
    /// with its sense clues (the owner's resource titles, a memory aid and an example sentence), as
    /// the server builds them.
    /// </summary>
    internal static async Task<IReadOnlyList<VocabularyDuplicateAiGroup>> GroupsForAiAsync(SqliteConnection connection,
        string owner, CancellationToken cancellationToken)
    {
        var groups = (await DeviceLibraryWrites.ScanAsync(connection, null, owner, null, cancellationToken)
                .ConfigureAwait(false))
            .Where(group => group.EffectiveRisk == VocabularyDuplicateRisk.Review).ToList();
        if (groups.Count == 0)
            return [];
        var ids = groups.SelectMany(group => group.Words.Select(info => info.Word.Id)).ToHashSet(StringComparer.Ordinal);
        var titles = (await connection.QueryAsync(
                """
                SELECT m."VocabularyWordId", r."Title" FROM "ResourceVocabularyMapping" m
                JOIN "LearningResource" r ON r."Id" = m."ResourceId"
                WHERE r."UserProfileId" = @owner AND r."Title" IS NOT NULL AND trim(r."Title") <> ''
                """, r => (Word: r.Str("VocabularyWordId"), Title: r.Str("Title").Trim()), cancellationToken,
                ("@owner", owner)).ConfigureAwait(false))
            .Where(row => ids.Contains(row.Word))
            .GroupBy(row => row.Word, StringComparer.Ordinal)
            .ToDictionary(group => group.Key,
                group => group.Select(row => row.Title).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)
                    .Take(3).ToArray(),
                StringComparer.Ordinal);
        var examples = (await connection.QueryAsync(
                """
                SELECT "VocabularyWordId", "TargetSentence", "NativeSentence", "IsCore", "CreatedAt" FROM "ExampleSentence"
                WHERE "UserProfileId" = @owner AND "IsFlagged" = 0
                """, r => (Word: r.Str("VocabularyWordId"), Target: r.StrOrNull("TargetSentence") ?? string.Empty,
                    Native: r.StrOrNull("NativeSentence"), Core: r.Bool("IsCore"), Created: r.Time("CreatedAt")),
                cancellationToken, ("@owner", owner)).ConfigureAwait(false))
            .Where(row => ids.Contains(row.Word))
            .GroupBy(row => row.Word, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group =>
                {
                    var best = group.OrderByDescending(row => row.Core).ThenBy(row => row.Created).First();
                    return string.IsNullOrWhiteSpace(best.Native)
                        ? best.Target.Trim()
                        : $"{best.Target.Trim()} ({best.Native.Trim()})";
                },
                StringComparer.Ordinal);

        return groups.Select(group => new VocabularyDuplicateAiGroup(group.NormalizedTerm, group.DisplayTerm,
                group.Words.Select(info => new VocabularyDuplicateAiCopy(
                    info.Word.Id,
                    info.Word.NativeLanguageTerm?.Trim() ?? string.Empty,
                    info.Word.Lemma,
                    info.Word.PartOfSpeech is { } partOfSpeech ? VocabularyPartOfSpeechTokens.ToToken(partOfSpeech) : null,
                    info.Word.LexicalUnitType.ToString(),
                    info.Word.Language,
                    Snippet(info.Word.MnemonicText, 160),
                    examples.GetValueOrDefault(info.Word.Id),
                    titles.GetValueOrDefault(info.Word.Id) ?? []))
                    .ToArray()))
            .ToArray();

        static string? Snippet(string? text, int length) => string.IsNullOrWhiteSpace(text) ? null
            : text.Trim().Length <= length ? text.Trim() : text.Trim()[..length];
    }

    /// <summary>
    /// One sure AI call on one group, as the server applies it: each same-meaning set merges into
    /// the copy the learner chose with Keep This, else the first in merge order, taking the AI's
    /// meaning and language; what is left is kept apart with its clarified meanings. Returns what was
    /// done (null when nothing was) and, when it stopped, why. On a device every copy is the owner's
    /// alone, so none is "used by others".
    /// </summary>
    internal static async Task<(VocabularyDuplicateApplied? Applied, string? RefusalKey)> ApplyCallAsync(
        SqliteConnection connection, SqliteTransaction transaction, ILogger logger, string owner,
        VocabularyDuplicateGroup group, VocabularyDuplicateAiCall call, IReadOnlySet<string> keepers,
        CancellationToken cancellationToken)
    {
        var decisions = new List<string>();
        var removed = 0;
        (VocabularyDuplicateApplied?, string?) Done(string? refusal) =>
            (decisions.Count == 0 ? null : new VocabularyDuplicateApplied(group.DisplayTerm, call.Verdict, decisions,
                call.Sets.Select(set => set.Meaning).ToArray(), removed, call.Reason), refusal);

        var order = group.Words.Select((info, index) => (info, index))
            .ToDictionary(item => item.info.Word.Id, item => item.index, StringComparer.Ordinal);
        var remaining = new List<SyncDuplicateCopy>();
        foreach (var set in call.Sets)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (set.CopyIds.Count < 2)
            {
                remaining.Add(new SyncDuplicateCopy(set.CopyIds[0], Trimmed(set.Meaning), Trimmed(set.Language)));
                continue;
            }
            var copies = set.CopyIds.OrderBy(id => order[id]).ToList();
            var keeper = copies.FirstOrDefault(keepers.Contains) ?? copies[0];
            var others = copies.Where(id => id != keeper).ToList();
            var (merged, decisionId) = await MergeAndRecordAsync(connection, transaction, logger, owner, keeper, others,
                group.NormalizedTerm, set.Meaning, set.Language, VocabularyDuplicateDecider.Ai, call.Reason,
                cancellationToken).ConfigureAwait(false);
            if (!merged.Changed)
                return Done(merged.RefusalKey ?? "Vocabulary_MergeRefusedNothingToMove");
            decisions.Add(decisionId);
            removed += merged.Deleted;
            remaining.Add(new SyncDuplicateCopy(keeper, Trimmed(set.Meaning), Trimmed(set.Language)));
        }
        if (remaining.Count > 1)
        {
            if (!await KeepApartAsync(connection, transaction, logger, owner, remaining, VocabularyDuplicateDecider.Ai,
                    call.Reason, cancellationToken).ConfigureAwait(false))
                return Done("Vocabulary_DuplicatesKeepApartFailed");
            decisions.Add(SyncIds.VocabularyDuplicateDecision(owner, VocabularyDuplicateDecisionKind.KeptApart,
                group.NormalizedTerm, remaining.Select(copy => copy.Id)));
        }
        return Done(null);
    }

    /// <summary>
    /// The group is not as the AI saw it: a copy came or went, or a copy's meaning or language was
    /// edited meanwhile (the server's rule).
    /// </summary>
    internal static bool Changed(VocabularyDuplicateGroup group, VocabularyDuplicateAiGroup seen)
    {
        static string Key(string id, string? meaning, string? language) =>
            $"{id}\u001f{meaning?.Trim()}\u001f{language?.Trim()}";
        return !group.Words.Select(info => Key(info.Word.Id, info.Word.NativeLanguageTerm, info.Word.Language))
            .Order(StringComparer.Ordinal)
            .SequenceEqual(seen.Copies.Select(copy => Key(copy.Id, copy.Meaning, copy.Language)).Order(StringComparer.Ordinal));
    }

    /// <summary>The merge undone here; the words it changed or brought back, or null when it could not be.</summary>
    private static async Task<IReadOnlyList<string>?> UndoMergeAsync(SqliteConnection connection, SqliteTransaction transaction,
        ILogger logger, string owner, string decisionId, string? keeperId, VocabularyDuplicateUndoRecord? record,
        CancellationToken cancellationToken)
    {
        var keeperBefore = record?.Words.FirstOrDefault(snapshot => snapshot.Id == keeperId);
        if (record is null || keeperBefore is null || keeperId is null
            || await DeviceLibraryWrites.OwnedWordAsync(connection, transaction, owner, keeperId, cancellationToken)
                .ConfigureAwait(false) is not { } keeper)
        {
            logger.LogWarning("Undo of a merge: its record or kept word is gone.");
            return null;
        }
        if (record.After?.FirstOrDefault(snapshot => snapshot.Id == keeperId) is { } keeperAfter
            && VocabularyDuplicateFields.RestoreUnchanged(keeper, keeperBefore, keeperAfter))
            await UpdateWordAsync(connection, transaction, owner, keeper, cancellationToken).ConfigureAwait(false);

        var removed = record.Words.Where(snapshot => snapshot.Id != keeperId).ToList();
        var stayed = await WordsAsync(connection, transaction, owner, removed.Select(snapshot => snapshot.Id).ToArray(),
            cancellationToken).ConfigureAwait(false);
        var ownResources = (await connection.QueryAsync(transaction,
                "SELECT \"Id\" FROM \"LearningResource\" WHERE \"UserProfileId\" = @owner",
                r => r.Str("Id"), cancellationToken, ("@owner", owner)).ConfigureAwait(false))
            .ToHashSet(StringComparer.Ordinal);
        var restored = new List<(string WordId, IReadOnlyList<string> Resources)>();
        foreach (var snapshot in removed)
        {
            if (stayed.ContainsKey(snapshot.Id))
            {
                restored.Add((snapshot.Id, snapshot.ResourceIds));
                continue;
            }
            var id = SyncIds.RestoredDuplicateCopy(decisionId, snapshot.Id);
            if (await connection.ExistsAsync(transaction, "SELECT 1 FROM \"VocabularyWord\" WHERE \"Id\" = @id",
                    cancellationToken, ("@id", id)).ConfigureAwait(false))
            {
                logger.LogWarning("Undo of a merge: a copy it would bring back is already there.");
                return null;
            }
            var now = DateTime.UtcNow;
            var word = new VocabularyWord { Id = id, UserProfileId = owner, CreatedAt = snapshot.CreatedAt };
            VocabularyDuplicateFields.Fill(word, snapshot);
            word.UpdatedAt = now;
            await DeviceLibraryRows.InsertWordAsync(connection, transaction, word, cancellationToken).ConfigureAwait(false);
            restored.Add((id, snapshot.ResourceIds));
        }

        // The owner's resources go back to the copies that held them; the kept word leaves the ones
        // it only gained in the merge.
        var keeperOwn = keeperBefore.ResourceIds.ToHashSet(StringComparer.Ordinal);
        var moved = restored.SelectMany(item => item.Resources).Where(ownResources.Contains)
            .Where(resource => !keeperOwn.Contains(resource)).Distinct(StringComparer.Ordinal).ToArray();
        if (moved.Length > 0)
        {
            var list = Sql.InList("r", moved);
            await connection.ExecuteAsync(transaction,
                $"DELETE FROM \"ResourceVocabularyMapping\" WHERE \"VocabularyWordId\" = @keeper AND \"ResourceId\" IN ({list.Placeholders})",
                cancellationToken, [("@keeper", keeperId), .. list.Args]).ConfigureAwait(false);
        }
        foreach (var (wordId, resources) in restored)
        {
            foreach (var resource in resources.Where(ownResources.Contains))
                await DeviceLibraryRows.LinkAsync(connection, transaction, resource, wordId, cancellationToken)
                    .ConfigureAwait(false);
        }
        return [keeperId, .. restored.Select(item => item.WordId)];
    }

    private static async Task<Dictionary<string, VocabularyWord>> WordsAsync(SqliteConnection connection,
        SqliteTransaction transaction, string owner, IReadOnlyCollection<string> ids, CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
            return new Dictionary<string, VocabularyWord>(StringComparer.Ordinal);
        var list = Sql.InList("w", ids);
        return (await connection.QueryAsync(transaction,
                $"SELECT * FROM \"VocabularyWord\" WHERE \"UserProfileId\" = @owner AND \"Id\" IN ({list.Placeholders})",
                DeviceRows.ReadVocabularyWord, cancellationToken, [("@owner", owner), .. list.Args]).ConfigureAwait(false))
            .ToDictionary(word => word.Id, StringComparer.Ordinal);
    }

    /// <summary>The owner's words among <paramref name="ids"/> as they are, with the owner's resources that hold them.</summary>
    private static async Task<IReadOnlyList<VocabularyDuplicateWordSnapshot>> SnapshotAsync(SqliteConnection connection,
        SqliteTransaction transaction, string owner, IReadOnlyCollection<string> ids, CancellationToken cancellationToken)
    {
        var words = await WordsAsync(connection, transaction, owner, ids, cancellationToken).ConfigureAwait(false);
        if (words.Count == 0)
            return [];
        var list = Sql.InList("w", words.Keys);
        var resources = (await connection.QueryAsync(transaction,
                $"""
                SELECT DISTINCT m."VocabularyWordId", m."ResourceId" FROM "ResourceVocabularyMapping" m
                JOIN "LearningResource" r ON r."Id" = m."ResourceId"
                WHERE r."UserProfileId" = @owner AND m."VocabularyWordId" IN ({list.Placeholders})
                """, r => (Word: r.Str("VocabularyWordId"), Resource: r.Str("ResourceId")), cancellationToken,
                [("@owner", owner), .. list.Args]).ConfigureAwait(false))
            .GroupBy(row => row.Word, StringComparer.Ordinal)
            .ToDictionary(group => group.Key,
                group => (IReadOnlyList<string>)group.Select(row => row.Resource).Order(StringComparer.Ordinal).ToArray(),
                StringComparer.Ordinal);
        return words.Values.OrderBy(word => word.Id, StringComparer.Ordinal)
            .Select(word => VocabularyDuplicateFields.Snapshot(word, resources.GetValueOrDefault(word.Id) ?? []))
            .ToArray();
    }

    private static async Task ClarifyAsync(SqliteConnection connection, SqliteTransaction transaction, string owner,
        VocabularyWord word, string? meaning, string? language, CancellationToken cancellationToken)
    {
        if (VocabularyDuplicateFields.Clarify(word, meaning, language))
            await UpdateWordAsync(connection, transaction, owner, word, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Writes the word's fields here only: the decision's own change carries them to the server,
    /// which makes the same edit.
    /// </summary>
    private static Task UpdateWordAsync(SqliteConnection connection, SqliteTransaction transaction, string owner,
        VocabularyWord word, CancellationToken cancellationToken)
    {
        word.UpdatedAt = DeviceLibraryWrites.Later(word.UpdatedAt);
        return connection.ExecuteAsync(transaction,
            """
            UPDATE "VocabularyWord" SET "TargetLanguageTerm" = @target, "NativeLanguageTerm" = @native, "Lemma" = @lemma,
                "Language" = @language, "Tags" = @tags, "MnemonicText" = @mnemonic, "MnemonicImageUri" = @image,
                "AudioPronunciationUri" = @audio, "LexicalUnitType" = @type, "PartOfSpeech" = @part, "UpdatedAt" = @updated
            WHERE "Id" = @id AND "UserProfileId" = @owner
            """, cancellationToken,
            ("@target", word.TargetLanguageTerm), ("@native", word.NativeLanguageTerm), ("@lemma", word.Lemma),
            ("@language", word.Language), ("@tags", word.Tags), ("@mnemonic", word.MnemonicText),
            ("@image", word.MnemonicImageUri), ("@audio", word.AudioPronunciationUri), ("@type", word.LexicalUnitType),
            ("@part", word.PartOfSpeech is { } part ? VocabularyPartOfSpeechTokens.ToToken(part) : null),
            ("@updated", word.UpdatedAt), ("@id", word.Id), ("@owner", owner));
    }

    /// <summary>Adds or refreshes a decision under its shared ID; its undo record is always this decision's own.</summary>
    private static Task RecordAsync(SqliteConnection connection, SqliteTransaction transaction, string id, string owner,
        string termKey, VocabularyDuplicateDecisionKind kind, IReadOnlyCollection<string> copyIds, string? keeperId,
        VocabularyDuplicateDecider decidedBy, string? reason, string? before, CancellationToken cancellationToken) =>
        connection.ExecuteAsync(transaction,
            """
            INSERT INTO "VocabularyDuplicateDecision" ("Id", "UserProfileId", "TermKey", "Kind", "CopyIds", "KeeperId",
                "DecidedBy", "Reason", "Before", "DecidedAt", "UndoneAt")
            VALUES (@id, @owner, @term, @kind, @copies, @keeper, @by, @reason, @before, @at, NULL)
            ON CONFLICT ("Id") DO UPDATE SET "KeeperId" = excluded."KeeperId", "DecidedBy" = excluded."DecidedBy",
                "Reason" = excluded."Reason", "Before" = excluded."Before", "DecidedAt" = excluded."DecidedAt",
                "UndoneAt" = NULL
            WHERE "VocabularyDuplicateDecision"."UserProfileId" = @owner
            """, cancellationToken,
            ("@id", id), ("@owner", owner), ("@term", termKey), ("@kind", kind.ToString()),
            ("@copies", SyncIds.DuplicateDecisionCopies(copyIds)), ("@keeper", keeperId), ("@by", decidedBy.ToString()),
            ("@reason", Trimmed(reason)), ("@before", before), ("@at", DateTime.UtcNow));

    private static string? Trimmed(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
