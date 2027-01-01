using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using SentenceStudio.Data;
using SentenceStudio.DeviceData;
using SentenceStudio.DeviceData.Sync;
using SentenceStudio.Native.Device.Quiz;
using SentenceStudio.Native.Device.Stores;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Device.Library;

/// <summary>
/// The Library's writes and reads that the native Library (<c>DeviceResourceStore</c>) and the
/// shared pages' device store (<c>DeviceLearningResourceStore</c>) both make on the owner's device
/// database: hiding a word, a word's duplicate check, linking a new or reused word, the duplicate
/// scan and the merge. Each runs inside the caller's write and queues its own sync change.
/// </summary>
internal static class DeviceLibraryWrites
{
    /// <summary>Now, or just after <paramref name="stored"/> when the clock is behind it, so an edit always moves the time on.</summary>
    internal static DateTime Later(DateTime stored)
    {
        var now = DateTime.UtcNow;
        return now <= stored ? stored.AddTicks(10) : now;
    }

    /// <summary>
    /// Takes a word the owner deleted off this device, as the server hides it: the word, its links,
    /// phrase parts, minimal pairs, progress and sentences go from here (the server keeps them, hidden,
    /// and a pull never sends them again); its answers stay as history.
    /// </summary>
    internal static async Task HideWordAsync(SqliteConnection connection, SqliteTransaction transaction, string owner,
        string wordId, CancellationToken cancellationToken)
    {
        await connection.ExecuteAsync(transaction,
            """
            DELETE FROM "ResourceVocabularyMapping" WHERE "VocabularyWordId" = @id
              AND "ResourceId" IN (SELECT "Id" FROM "LearningResource" WHERE "UserProfileId" = @owner);
            DELETE FROM "PhraseConstituent" WHERE "PhraseWordId" = @id OR "ConstituentWordId" = @id;
            DELETE FROM "MinimalPair" WHERE "UserId" = @owner AND (@id IN ("VocabularyWordAId", "VocabularyWordBId"));
            DELETE FROM "ExampleSentence" WHERE "VocabularyWordId" = @id AND "UserProfileId" = @owner;
            DELETE FROM "DailyReviewWord" WHERE "VocabularyWordId" = @id AND "UserProfileId" = @owner;
            DELETE FROM "DailyReviewAnswer" WHERE "VocabularyWordId" = @id AND "UserProfileId" = @owner;
            DELETE FROM "VocabularyProgress" WHERE "VocabularyWordId" = @id AND "UserId" = @owner;
            DELETE FROM "_sync_provisional" WHERE "TableName" = 'VocabularyProgress'
              AND "Id" NOT IN (SELECT "Id" FROM "VocabularyProgress");
            DELETE FROM "VocabularyWord" WHERE "Id" = @id AND "UserProfileId" = @owner;
            """, cancellationToken, ("@id", wordId), ("@owner", owner)).ConfigureAwait(false);
    }

    internal static async Task<VocabularyWord?> OwnedWordAsync(SqliteConnection connection, SqliteTransaction? transaction,
        string owner, string wordId, CancellationToken cancellationToken) =>
        await connection.FirstOrDefaultAsync(transaction,
            "SELECT * FROM \"VocabularyWord\" WHERE \"Id\" = @id AND \"UserProfileId\" = @owner",
            DeviceRows.ReadVocabularyWord, cancellationToken, ("@id", wordId), ("@owner", owner)).ConfigureAwait(false);

    internal static async Task<List<(string Id, bool Smart)>> ResourcesByIdAsync(SqliteConnection connection,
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

    /// <summary>One of the owner's words other than <paramref name="exceptId"/> has these terms (the shared duplicate rule on normalized terms).</summary>
    internal static async Task<bool> HasOwnedDuplicateAsync(SqliteConnection connection, SqliteTransaction? transaction,
        string owner, string? exceptId, string? targetTerm, string? nativeTerm, CancellationToken cancellationToken)
    {
        var targetKey = VocabularyDuplicatePolicy.NormalizeTargetTerm(targetTerm);
        var nativeKey = VocabularyDuplicatePolicy.NormalizeKeyPart(nativeTerm);
        var candidates = await connection.QueryAsync(transaction,
            "SELECT \"TargetLanguageTerm\", \"NativeLanguageTerm\" FROM \"VocabularyWord\" WHERE \"UserProfileId\" = @owner AND \"Id\" <> @id",
            r => (Target: r.StrOrNull("TargetLanguageTerm"), Native: r.StrOrNull("NativeLanguageTerm")),
            cancellationToken, ("@owner", owner), ("@id", exceptId ?? string.Empty)).ConfigureAwait(false);
        return candidates.Any(candidate =>
            VocabularyDuplicatePolicy.NormalizeTargetTerm(candidate.Target) == targetKey
            && VocabularyDuplicatePolicy.NormalizeKeyPart(candidate.Native) == nativeKey);
    }

    /// <summary>
    /// Links the learner's word with these terms and language to the resource, or makes it. A reused
    /// word's ID is added to <paramref name="linkedExisting"/> (the caller queues one link change; null
    /// for a single add, which queues its own); a new word is queued with
    /// its own <c>vocabulary.create</c> naming the resource. True when the word is new.
    /// </summary>
    internal static async Task<bool> AttachNewOrReusedAsync(SqliteConnection connection, SqliteTransaction transaction,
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
                word.LexicalUnitType = VocabularyClassificationRules.ClassifyHeuristic(target, word.Tags);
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

    /// <summary>The shared scan (<c>LearningResourceRepository.ScanDuplicateGroupsAsync</c>) over the owner's device rows.</summary>
    internal static async Task<List<VocabularyDuplicateGroup>> ScanAsync(SqliteConnection connection, SqliteTransaction? transaction, string owner,
        string? focusKey, CancellationToken cancellationToken)
    {
        var words = await connection.QueryAsync(transaction,
            "SELECT * FROM \"VocabularyWord\" WHERE \"UserProfileId\" = @owner AND \"TargetLanguageTerm\" IS NOT NULL",
            DeviceRows.ReadVocabularyWord, cancellationToken, ("@owner", owner)).ConfigureAwait(false);
        var candidates = words
            .Select(word => (Word: word, Key: VocabularyDuplicatePolicy.BuildTargetKey(word)))
            .Where(item => !string.IsNullOrWhiteSpace(item.Key))
            .Where(item => string.IsNullOrWhiteSpace(focusKey) || item.Key == focusKey)
            .GroupBy(item => item.Key, StringComparer.Ordinal).Where(group => group.Count() > 1).ToList();
        if (candidates.Count == 0)
            return [];
        // Copies kept apart stay hidden until a new copy of the term arrives; an undone decision no longer hides them.
        var keptApart = (await connection.QueryAsync(transaction,
            "SELECT \"TermKey\", \"CopyIds\" FROM \"VocabularyDuplicateDecision\" WHERE \"UserProfileId\" = @owner AND \"Kind\" = @kind AND \"UndoneAt\" IS NULL",
            r => (Key: r.Str("TermKey"), Copies: r.Str("CopyIds")), cancellationToken, ("@owner", owner),
            ("@kind", VocabularyDuplicateDecisionKind.KeptApart.ToString())).ConfigureAwait(false))
            .ToLookup(row => row.Key, row => row.Copies
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToHashSet(StringComparer.Ordinal), StringComparer.Ordinal);
        candidates = candidates.Where(group => !keptApart[group.Key].Any(copies => group.All(item => copies.Contains(item.Word.Id))))
            .ToList();
        if (candidates.Count == 0)
            return [];

        var ids = candidates.SelectMany(group => group.Select(item => item.Word.Id)).ToHashSet(StringComparer.Ordinal);
        // Counts for the whole owner in one query each, then read from memory: no per-word queries.
        var resourceCounts = (await connection.QueryAsync(transaction,
            """
            SELECT m."VocabularyWordId", COUNT(DISTINCT m."ResourceId") AS "N" FROM "ResourceVocabularyMapping" m
            JOIN "LearningResource" r ON r."Id" = m."ResourceId" WHERE r."UserProfileId" = @owner
            GROUP BY m."VocabularyWordId"
            """, r => (Id: r.Str("VocabularyWordId"), N: r.Int("N")), cancellationToken, ("@owner", owner))
            .ConfigureAwait(false)).Where(row => ids.Contains(row.Id)).ToDictionary(row => row.Id, row => row.N, StringComparer.Ordinal);
        var history = (await connection.QueryAsync(transaction,
            """
            SELECT "VocabularyWordId", MAX("MasteryScore") AS "Mastery", SUM("TotalAttempts") AS "Attempts"
            FROM "VocabularyProgress" WHERE "UserId" = @owner GROUP BY "VocabularyWordId"
            """, r => (Id: r.Str("VocabularyWordId"), Mastery: r.Double("Mastery"), Attempts: r.Int("Attempts")),
            cancellationToken, ("@owner", owner)).ConfigureAwait(false))
            .Where(row => ids.Contains(row.Id)).ToDictionary(row => row.Id, row => (row.Mastery, row.Attempts), StringComparer.Ordinal);

        var groups = new List<VocabularyDuplicateGroup>();
        foreach (var candidate in candidates)
        {
            var copies = VocabularyDuplicateGroup.OrderWordsByMergePreference(candidate.Select(item =>
                new VocabularyDuplicateWordInfo(item.Word, resourceCounts.GetValueOrDefault(item.Word.Id),
                    EncodingScoreHelper.CalculateWithLabel(item.Word, 0).Score, false,
                    history.GetValueOrDefault(item.Word.Id).Mastery, history.GetValueOrDefault(item.Word.Id).Attempts)));
            var keeper = copies.First();
            var removable = copies.Where(info => info != keeper).Select(info => info.Word.Id).ToArray();
            var differences = VocabularyDuplicatePolicy.Differences(copies.Select(info => info.Word).ToArray());
            var risk = differences.Count > 0 ? VocabularyDuplicateRisk.Review : VocabularyDuplicateRisk.Safe;
            var parts = VocabularyDuplicatePolicy.SameWordSets(copies, info => info.Word)
                .Select(set => (Keeper: set.First(), Set: set))
                .Where(part => part.Set.Count > 1)
                .Select(part => new VocabularyDuplicateMergePart(part.Keeper.Word.Id,
                    part.Set.Where(info => info != part.Keeper).Select(info => info.Word.Id).ToArray(),
                    part.Set.Where(info => info != part.Keeper).Select(info => info.Word.Id).ToArray()))
                .ToArray();
            groups.Add(new VocabularyDuplicateGroup(candidate.Key,
                copies.First().Word.TargetLanguageTerm?.Trim() ?? candidate.Key, copies,
                risk == VocabularyDuplicateRisk.Safe, null, risk, keeper.Word.Id, removable, differences, parts));
        }
        return groups.OrderBy(group => group.EffectiveRisk switch
            {
                VocabularyDuplicateRisk.Review => 0,
                VocabularyDuplicateRisk.Blocked => 1,
                _ => 2,
            })
            .ThenByDescending(group => group.Words.Count)
            .ThenBy(group => group.DisplayTerm, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// The merge's effect on this device (the shared merge's rules, without folding progress: that is the
    /// server's, replayed from the history), queued as <c>vocabulary.merge</c> under the keeper, with
    /// <paramref name="decision"/> when the merge is recorded as a duplicate decision.
    /// </summary>
    internal static async Task<VocabularyMergeResult> MergeAsync(SqliteConnection connection, SqliteTransaction transaction, ILogger logger,
        string owner, string keeperId, IReadOnlyList<string> copyIds, CancellationToken cancellationToken,
        SentenceStudio.Contracts.Sync.SyncDuplicateRecord? decision = null)
    {
        string[] requested = [keeperId, .. copyIds];
        var list = Sql.InList("w", requested);
        var found = await connection.QueryAsync(transaction,
            $"SELECT * FROM \"VocabularyWord\" WHERE \"UserProfileId\" = @owner AND \"Id\" IN ({list.Placeholders})",
            DeviceRows.ReadVocabularyWord, cancellationToken, [("@owner", owner), .. list.Args]).ConfigureAwait(false);
        var byId = found.ToDictionary(word => word.Id, StringComparer.Ordinal);
        if (!byId.TryGetValue(keeperId, out var keeper) || copyIds.Any(id => !byId.ContainsKey(id)))
        {
            logger.LogWarning("A duplicate merge refused words the owner does not hold.");
            return VocabularyMergeResult.Refused("Vocabulary_MergeRefusedNotYours");
        }
        var now = DateTime.UtcNow;
        var copies = copyIds.Select(id => byId[id]).ToList();

        // The keeper takes what it lacks from each copy (memory aids, tags, meaning, language, type).
        var changedKeeper = FillKeeper(keeper, copies);
        if (changedKeeper)
        {
            keeper.UpdatedAt = Later(keeper.UpdatedAt);
            await connection.ExecuteAsync(transaction,
                """
                UPDATE "VocabularyWord" SET "NativeLanguageTerm" = @native, "Lemma" = @lemma, "PartOfSpeech" = @part,
                    "Tags" = @tags, "MnemonicText" = @mnemonic, "MnemonicImageUri" = @image,
                    "AudioPronunciationUri" = @audio, "LexicalUnitType" = @type, "Language" = @language, "UpdatedAt" = @now
                WHERE "Id" = @id AND "UserProfileId" = @owner
                """, cancellationToken, ("@native", keeper.NativeLanguageTerm), ("@lemma", keeper.Lemma),
                ("@part", keeper.PartOfSpeech is { } p ? VocabularyPartOfSpeechTokens.ToToken(p) : null),
                ("@tags", keeper.Tags), ("@mnemonic", keeper.MnemonicText), ("@image", keeper.MnemonicImageUri),
                ("@audio", keeper.AudioPronunciationUri), ("@type", keeper.LexicalUnitType),
                ("@language", keeper.Language), ("@now", keeper.UpdatedAt), ("@id", keeperId), ("@owner", owner))
                .ConfigureAwait(false);
        }

        var copyList = Sql.InList("c", copyIds);
        var copyArgs = copyList.Args;
        // Links move to the keeper, once each. A smart list is the server's: its link is not moved here (the
        // server's merge decides it). Each new link is queued ahead of the merge under the same ID the device
        // gives it, so the server holds that row, not a second one it would make for the same pair.
        var links = await connection.QueryAsync(transaction,
            $"""
            SELECT DISTINCT m."ResourceId" FROM "ResourceVocabularyMapping" m
            JOIN "LearningResource" r ON r."Id" = m."ResourceId"
            WHERE r."UserProfileId" = @owner AND r."IsSmartResource" = 0
              AND m."VocabularyWordId" IN ({copyList.Placeholders})
              AND NOT EXISTS (SELECT 1 FROM "ResourceVocabularyMapping" k
                              WHERE k."ResourceId" = m."ResourceId" AND k."VocabularyWordId" = @keeper)
            ORDER BY m."ResourceId"
            """, r => r.Str("ResourceId"), cancellationToken, [("@owner", owner), ("@keeper", keeperId), .. copyArgs])
            .ConfigureAwait(false);
        var linkedAt = DateTime.UtcNow;
        foreach (var resourceId in links)
        {
            await DeviceLibraryRows.LinkAsync(connection, transaction, resourceId, keeperId, cancellationToken)
                .ConfigureAwait(false);
            await DeviceOutbox.EnqueueResourceLinksAsync(connection, transaction, owner, resourceId, [keeperId], true,
                linkedAt, cancellationToken).ConfigureAwait(false);
        }
        await connection.ExecuteAsync(transaction,
            $"DELETE FROM \"ResourceVocabularyMapping\" WHERE \"VocabularyWordId\" IN ({copyList.Placeholders})",
            cancellationToken, copyArgs).ConfigureAwait(false);

        await connection.ExecuteAsync(transaction,
            $"UPDATE \"ExampleSentence\" SET \"VocabularyWordId\" = @keeper, \"UpdatedAt\" = @now WHERE \"UserProfileId\" = @owner AND \"VocabularyWordId\" IN ({copyList.Placeholders})",
            cancellationToken, [("@keeper", keeperId), ("@now", now), ("@owner", owner), .. copyArgs]).ConfigureAwait(false);

        // The server's merge moves these too, so nothing is queued.
        await connection.ExecuteAsync(transaction,
            $"UPDATE \"DailyReviewWord\" SET \"VocabularyWordId\" = @keeper WHERE \"UserProfileId\" = @owner AND \"VocabularyWordId\" IN ({copyList.Placeholders})",
            cancellationToken, [("@keeper", keeperId), ("@owner", owner), .. copyArgs]).ConfigureAwait(false);
        await connection.ExecuteAsync(transaction,
            $"UPDATE \"DailyReviewAnswer\" SET \"VocabularyWordId\" = @keeper WHERE \"UserProfileId\" = @owner AND \"VocabularyWordId\" IN ({copyList.Placeholders})",
            cancellationToken, [("@keeper", keeperId), ("@owner", owner), .. copyArgs]).ConfigureAwait(false);

        await MoveMinimalPairsAsync(connection, transaction, owner, keeperId, copyIds, copyList, now, cancellationToken)
            .ConfigureAwait(false);
        await MovePhrasePartsAsync(connection, transaction, keeperId, copyIds, copyList, cancellationToken).ConfigureAwait(false);
        await MoveProgressAsync(connection, transaction, owner, keeperId, copyList, now, cancellationToken)
            .ConfigureAwait(false);

        await connection.ExecuteAsync(transaction,
            $"DELETE FROM \"VocabularyWord\" WHERE \"UserProfileId\" = @owner AND \"Id\" IN ({copyList.Placeholders})",
            cancellationToken, [("@owner", owner), .. copyArgs]).ConfigureAwait(false);
        await DeviceOutbox.EnqueueVocabularyMergeAsync(connection, transaction, owner, keeperId, copyIds, now,
            cancellationToken, decision).ConfigureAwait(false);
        await DeviceMyWords.EnsureAsync(connection, transaction, owner, [keeperId], null, cancellationToken).ConfigureAwait(false);
        return new VocabularyMergeResult(copyIds.Count, true);
    }

    private static bool FillKeeper(VocabularyWord keeper, IReadOnlyList<VocabularyWord> copies)
    {
        var changed = false;
        bool Fill(string? current, string? candidate, Action<string?> set)
        {
            if (!string.IsNullOrWhiteSpace(current) || string.IsNullOrWhiteSpace(candidate))
                return false;
            set(candidate);
            return true;
        }
        foreach (var copy in copies)
        {
            changed |= Fill(keeper.NativeLanguageTerm, copy.NativeLanguageTerm, v => keeper.NativeLanguageTerm = v);
            changed |= Fill(keeper.Lemma, copy.Lemma, v => keeper.Lemma = v);
            if (keeper.PartOfSpeech is null or VocabularyPartOfSpeech.Unknown
                && copy.PartOfSpeech is not (null or VocabularyPartOfSpeech.Unknown))
            {
                keeper.PartOfSpeech = copy.PartOfSpeech;
                changed = true;
            }
            var tags = (keeper.Tags ?? string.Empty)
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
            var added = (copy.Tags ?? string.Empty)
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(tag => !tags.Contains(tag, StringComparer.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (added.Count > 0)
            {
                keeper.Tags = string.Join(", ", tags.Concat(added));
                changed = true;
            }
            changed |= Fill(keeper.MnemonicText, copy.MnemonicText, v => keeper.MnemonicText = v);
            changed |= Fill(keeper.MnemonicImageUri, copy.MnemonicImageUri, v => keeper.MnemonicImageUri = v);
            changed |= Fill(keeper.AudioPronunciationUri, copy.AudioPronunciationUri, v => keeper.AudioPronunciationUri = v);
            if (keeper.LexicalUnitType == LexicalUnitType.Unknown && copy.LexicalUnitType != LexicalUnitType.Unknown)
            {
                keeper.LexicalUnitType = copy.LexicalUnitType;
                changed = true;
            }
            if (VocabularyDuplicatePolicy.IsUnknownLanguage(keeper.Language)
                && !VocabularyDuplicatePolicy.IsUnknownLanguage(copy.Language))
            {
                keeper.Language = copy.Language;
                changed = true;
            }
        }
        return changed;
    }

    private static async Task MoveMinimalPairsAsync(SqliteConnection connection, SqliteTransaction transaction,
        string owner, string keeperId, IReadOnlyList<string> copyIds, (string Placeholders, (string Name, object? Value)[] Args) copyList,
        DateTime now, CancellationToken cancellationToken)
    {
        await connection.ExecuteAsync(transaction,
            $"UPDATE \"MinimalPairAttempt\" SET \"PromptWordId\" = @keeper WHERE \"UserId\" = @owner AND \"PromptWordId\" IN ({copyList.Placeholders})",
            cancellationToken, [("@keeper", keeperId), ("@owner", owner), .. copyList.Args]).ConfigureAwait(false);
        await connection.ExecuteAsync(transaction,
            $"UPDATE \"MinimalPairAttempt\" SET \"SelectedWordId\" = @keeper WHERE \"UserId\" = @owner AND \"SelectedWordId\" IN ({copyList.Placeholders})",
            cancellationToken, [("@keeper", keeperId), ("@owner", owner), .. copyList.Args]).ConfigureAwait(false);
        var pairs = await connection.QueryAsync(transaction,
            $"SELECT \"Id\", \"VocabularyWordAId\", \"VocabularyWordBId\" FROM \"MinimalPair\" WHERE \"UserId\" = @owner AND (\"VocabularyWordAId\" IN ({copyList.Placeholders}) OR \"VocabularyWordBId\" IN ({copyList.Placeholders}))",
            r => (Id: r.Str("Id"), A: r.Str("VocabularyWordAId"), B: r.Str("VocabularyWordBId")), cancellationToken,
            [("@owner", owner), .. copyList.Args]).ConfigureAwait(false);
        foreach (var pair in pairs)
        {
            var a = copyIds.Contains(pair.A) ? keeperId : pair.A;
            var b = copyIds.Contains(pair.B) ? keeperId : pair.B;
            if (StringComparer.Ordinal.Compare(a, b) > 0)
                (a, b) = (b, a);
            if (a == b)
            {
                await connection.ExecuteAsync(transaction,
                    "DELETE FROM \"MinimalPairAttempt\" WHERE \"PairId\" = @id; DELETE FROM \"MinimalPair\" WHERE \"Id\" = @id",
                    cancellationToken, ("@id", pair.Id)).ConfigureAwait(false);
                continue;
            }
            var existing = await connection.FirstOrDefaultAsync(transaction,
                "SELECT \"Id\" FROM \"MinimalPair\" WHERE \"UserId\" = @owner AND \"VocabularyWordAId\" = @a AND \"VocabularyWordBId\" = @b AND \"Id\" <> @id",
                r => r.Str("Id"), cancellationToken, ("@owner", owner), ("@a", a), ("@b", b), ("@id", pair.Id))
                .ConfigureAwait(false);
            if (existing is not null)
                await connection.ExecuteAsync(transaction,
                    "UPDATE \"MinimalPairAttempt\" SET \"PairId\" = @existing WHERE \"PairId\" = @id; DELETE FROM \"MinimalPair\" WHERE \"Id\" = @id",
                    cancellationToken, ("@existing", existing), ("@id", pair.Id)).ConfigureAwait(false);
            else
                await connection.ExecuteAsync(transaction,
                    "UPDATE \"MinimalPair\" SET \"VocabularyWordAId\" = @a, \"VocabularyWordBId\" = @b, \"UpdatedAt\" = @now WHERE \"Id\" = @id",
                    cancellationToken, ("@a", a), ("@b", b), ("@now", now), ("@id", pair.Id)).ConfigureAwait(false);
        }
    }

    private static async Task MovePhrasePartsAsync(SqliteConnection connection, SqliteTransaction transaction,
        string keeperId, IReadOnlyList<string> copyIds, (string Placeholders, (string Name, object? Value)[] Args) copyList,
        CancellationToken cancellationToken)
    {
        var links = await connection.QueryAsync(transaction,
            $"SELECT \"Id\", \"PhraseWordId\", \"ConstituentWordId\" FROM \"PhraseConstituent\" WHERE \"PhraseWordId\" IN ({copyList.Placeholders}) OR \"ConstituentWordId\" IN ({copyList.Placeholders})",
            r => (Id: r.Str("Id"), Phrase: r.Str("PhraseWordId"), Part: r.StrOrNull("ConstituentWordId")),
            cancellationToken, copyList.Args).ConfigureAwait(false);
        foreach (var link in links)
        {
            var phrase = copyIds.Contains(link.Phrase) ? keeperId : link.Phrase;
            var part = link.Part is not null && copyIds.Contains(link.Part) ? keeperId : link.Part;
            var clash = phrase == part || await connection.ExistsAsync(transaction,
                "SELECT 1 FROM \"PhraseConstituent\" WHERE \"PhraseWordId\" = @p AND \"ConstituentWordId\" IS @c AND \"Id\" <> @id",
                cancellationToken, ("@p", phrase), ("@c", part), ("@id", link.Id)).ConfigureAwait(false);
            if (clash)
                await connection.ExecuteAsync(transaction, "DELETE FROM \"PhraseConstituent\" WHERE \"Id\" = @id",
                    cancellationToken, ("@id", link.Id)).ConfigureAwait(false);
            else
                await connection.ExecuteAsync(transaction,
                    "UPDATE \"PhraseConstituent\" SET \"PhraseWordId\" = @p, \"ConstituentWordId\" = @c WHERE \"Id\" = @id",
                    cancellationToken, ("@p", phrase), ("@c", part), ("@id", link.Id)).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// The copies' progress goes to the keeper, with every answer kept (re-pointed, never deleted). The
    /// keeper's own progress row stands; a keeper with none takes the first copy's. The score the server
    /// folds replaces this one on the next pull, so the row stays marked provisional.
    /// </summary>
    private static async Task MoveProgressAsync(SqliteConnection connection, SqliteTransaction transaction,
        string owner, string keeperId, (string Placeholders, (string Name, object? Value)[] Args) copyList, DateTime now,
        CancellationToken cancellationToken)
    {
        var copyProgress = await connection.QueryAsync(transaction,
            $"SELECT \"Id\" FROM \"VocabularyProgress\" WHERE \"UserId\" = @owner AND \"VocabularyWordId\" IN ({copyList.Placeholders}) ORDER BY \"TotalAttempts\" DESC, \"Id\"",
            r => r.Str("Id"), cancellationToken, [("@owner", owner), .. copyList.Args]).ConfigureAwait(false);
        if (copyProgress.Count == 0)
            return;
        var keeperProgress = await connection.FirstOrDefaultAsync(transaction,
            "SELECT \"Id\" FROM \"VocabularyProgress\" WHERE \"UserId\" = @owner AND \"VocabularyWordId\" = @keeper",
            r => r.Str("Id"), cancellationToken, ("@owner", owner), ("@keeper", keeperId)).ConfigureAwait(false);
        var target = keeperProgress;
        var moved = copyProgress.AsEnumerable();
        if (target is null)
        {
            target = copyProgress[0];
            await connection.ExecuteAsync(transaction,
                "UPDATE \"VocabularyProgress\" SET \"VocabularyWordId\" = @keeper, \"UpdatedAt\" = @now WHERE \"Id\" = @id",
                cancellationToken, ("@keeper", keeperId), ("@now", now), ("@id", target)).ConfigureAwait(false);
            moved = copyProgress.Skip(1);
        }
        foreach (var progressId in moved)
        {
            await connection.ExecuteAsync(transaction,
                "UPDATE \"VocabularyLearningContext\" SET \"VocabularyProgressId\" = @target WHERE \"VocabularyProgressId\" = @id",
                cancellationToken, ("@target", target), ("@id", progressId)).ConfigureAwait(false);
            await connection.ExecuteAsync(transaction, "DELETE FROM \"VocabularyProgress\" WHERE \"Id\" = @id",
                cancellationToken, ("@id", progressId)).ConfigureAwait(false);
        }
        await DeviceQuizRows.MarkProvisionalAsync(connection, transaction, "VocabularyProgress", target, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// One column changed on each of the owner's named words, queued as one field-by-field update per
    /// word; the count changed. A changed language can move a word to another My Words list.
    /// </summary>
    internal static async Task<int> BulkEditWordsAsync(SqliteConnection connection, SqliteTransaction transaction,
        string owner, IEnumerable<string> wordIds, Func<VocabularyWord, (string Column, object? Value, object? Before)?> change,
        CancellationToken cancellationToken)
    {
        var changed = 0;
        var otherLanguage = new List<string>();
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
                if (edit.Column == "Language")
                    otherLanguage.Add(word.Id);
                changed++;
            }
        }
        await DeviceMyWords.EnsureAsync(connection, transaction, owner, otherLanguage, null, cancellationToken).ConfigureAwait(false);
        return changed;
    }

    /// <summary>
    /// Inserts the owner's new resource with its new words (each linked to it) and links
    /// <paramref name="linkWordIds"/> (the owner's existing words), queued as one <c>resource.create</c>.
    /// Invalid for a blank or repeated word ID or term; AlreadyExists for a resource or word ID the
    /// device holds, or a second starter resource in the language.
    /// </summary>
    internal static async Task<ResourceCreationStatus> InsertResourceAsync(SqliteConnection connection,
        SqliteTransaction transaction, string owner, LearningResource resource, IReadOnlyList<VocabularyWord> words,
        IReadOnlyList<string>? linkWordIds, CancellationToken cancellationToken, bool besideAnotherStarter = false)
    {
        if (words.Any(word => string.IsNullOrWhiteSpace(word.Id) || string.IsNullOrWhiteSpace(word.TargetLanguageTerm))
            || words.Select(word => word.Id).Distinct(StringComparer.Ordinal).Count() != words.Count
            || words.Select(word => word.TargetLanguageTerm!.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase).Count() != words.Count)
            return ResourceCreationStatus.Invalid;
        if (!await connection.ExistsAsync(transaction, "SELECT 1 FROM \"UserProfile\" WHERE \"Id\" = @owner",
                cancellationToken, ("@owner", owner)).ConfigureAwait(false))
            return ResourceCreationStatus.NotFoundOrForbidden;
        if (await connection.ExistsAsync(transaction, "SELECT 1 FROM \"LearningResource\" WHERE \"Id\" = @id",
                cancellationToken, ("@id", resource.Id)).ConfigureAwait(false))
            return ResourceCreationStatus.AlreadyExists;
        foreach (var word in words)
            if (await connection.ExistsAsync(transaction, "SELECT 1 FROM \"VocabularyWord\" WHERE \"Id\" = @id",
                    cancellationToken, ("@id", word.Id)).ConfigureAwait(false))
                return ResourceCreationStatus.AlreadyExists;
        if (!besideAnotherStarter && resource.Tags?.Contains("starter", StringComparison.OrdinalIgnoreCase) == true
            && await connection.ExistsAsync(transaction,
                """
                SELECT 1 FROM "LearningResource" WHERE "UserProfileId" = @owner AND "Language" IS @language
                  AND "Tags" LIKE '%starter%'
                """, cancellationToken, ("@owner", owner), ("@language", resource.Language)).ConfigureAwait(false))
            return ResourceCreationStatus.AlreadyExists;

        resource.UserProfileId = owner;
        await DeviceLibraryRows.InsertResourceAsync(connection, transaction, resource, cancellationToken).ConfigureAwait(false);
        foreach (var word in words)
        {
            await DeviceLibraryRows.InsertWordAsync(connection, transaction, word, cancellationToken)
                .ConfigureAwait(false);
            await DeviceLibraryRows.LinkAsync(connection, transaction, resource.Id, word.Id, cancellationToken)
                .ConfigureAwait(false);
        }
        foreach (var wordId in linkWordIds ?? [])
            await DeviceLibraryRows.LinkAsync(connection, transaction, resource.Id, wordId, cancellationToken)
                .ConfigureAwait(false);
        await DeviceOutbox.EnqueueResourceCreateAsync(connection, transaction, owner, resource.Id,
            DeviceLibraryRows.NewResourceFields(resource),
            words.Select(word => (word.Id, DeviceLibraryRows.WordFields(word))).ToList(),
            linkWordIds is { Count: > 0 } ? linkWordIds : null, resource.CreatedAt, cancellationToken).ConfigureAwait(false);
        return ResourceCreationStatus.Success;
    }

    /// <summary>
    /// Deletes the owner's resource and its links (its words stay, with their progress and history),
    /// queued as <c>resource.delete</c>; a word that was in no other resource goes into My Words. A
    /// smart list is the server's: SmartReadOnly, nothing changed. My Words with such a word:
    /// LastResource, nothing changed.
    /// </summary>
    internal static async Task<ResourceVocabularyWriteStatus> DeleteOwnedResourceAsync(SqliteConnection connection,
        SqliteTransaction transaction, string owner, string resourceId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(resourceId))
            return ResourceVocabularyWriteStatus.NotFoundOrForbidden;
        var stored = await connection.FirstOrDefaultAsync(transaction,
            "SELECT \"IsSmartResource\", \"Language\" FROM \"LearningResource\" WHERE \"Id\" = @id AND \"UserProfileId\" = @owner",
            r => (Smart: r.Bool("IsSmartResource"), Language: r.StrOrNull("Language"), Found: true), cancellationToken,
            ("@id", resourceId), ("@owner", owner)).ConfigureAwait(false);
        if (!stored.Found)
            return ResourceVocabularyWriteStatus.NotFoundOrForbidden;
        if (stored.Smart)
            return ResourceVocabularyWriteStatus.SmartReadOnly;
        if (MyWords.Is(resourceId)
            && await DeviceMyWords.CountOnlyInAsync(connection, transaction, owner, resourceId, null, cancellationToken)
                .ConfigureAwait(false) > 0)
            return ResourceVocabularyWriteStatus.LastResource;
        var words = await connection.QueryAsync(transaction,
            "SELECT \"VocabularyWordId\" FROM \"ResourceVocabularyMapping\" WHERE \"ResourceId\" = @id",
            r => r.Str("VocabularyWordId"), cancellationToken, ("@id", resourceId)).ConfigureAwait(false);
        await connection.ExecuteAsync(transaction,
            "DELETE FROM \"ResourceVocabularyMapping\" WHERE \"ResourceId\" = @id", cancellationToken,
            ("@id", resourceId)).ConfigureAwait(false);
        await connection.ExecuteAsync(transaction,
            "DELETE FROM \"LearningResource\" WHERE \"Id\" = @id AND \"UserProfileId\" = @owner", cancellationToken,
            ("@id", resourceId), ("@owner", owner)).ConfigureAwait(false);
        await DeviceOutbox.EnqueueResourceDeleteAsync(connection, transaction, owner, resourceId, DateTime.UtcNow,
            cancellationToken).ConfigureAwait(false);
        await DeviceMyWords.EnsureAsync(connection, transaction, owner, words, stored.Language, cancellationToken)
            .ConfigureAwait(false);
        return ResourceVocabularyWriteStatus.Success;
    }
}
