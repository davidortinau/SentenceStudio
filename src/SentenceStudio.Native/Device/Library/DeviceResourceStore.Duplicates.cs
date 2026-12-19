using Microsoft.Extensions.Logging;
using SentenceStudio.Native.Device.Stores;
using Microsoft.Data.Sqlite;
using SentenceStudio.Data;
using SentenceStudio.DeviceData;
using SentenceStudio.DeviceData.Sync;
using SentenceStudio.Native.Device.Quiz;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Device.Library;

public sealed partial class DeviceResourceStore
{
    // Find Duplicates and the merge. The scan reads the owner's words (three queries however many
    // there are). A merge is made here at once so the list is right, and queued as one
    // vocabulary.merge: the server runs the real merge (progress folded from the history, the decision
    // recorded) and the device's pull brings its rows back over these. Each owner has their own
    // database, so no copy is ever "used by others".

    public Task<NativeVocabularyDuplicateScan> FindOwnedVocabularyDuplicatesAsync(
        string owner, string? focusTerm, int skip, int take, CancellationToken cancellationToken) =>
        ReadAsync(owner, new NativeVocabularyDuplicateScan(false, [], 0, 0), async connection =>
        {
            take = Math.Clamp(take, 1, 100);
            skip = Math.Max(0, skip);
            var groups = await ScanAsync(connection, owner, VocabularyDuplicatePolicy.NormalizeTargetTerm(focusTerm),
                cancellationToken).ConfigureAwait(false);
            var parts = groups.SelectMany(group => group.MergeParts).ToList();
            var shown = groups.Skip(skip).Take(take).Select(group =>
            {
                var title = group.Words.FirstOrDefault()?.Word.TargetLanguageTerm?.Trim();
                return new NativeVocabularyDuplicateGroup(group.NormalizedTerm,
                    string.IsNullOrEmpty(title) ? group.DisplayTerm : title,
                    group.Words.Select(DuplicateWord).ToArray(), group.CanMergeAutomatically, group.MergeBlockedReason,
                    group.RecommendedKeeperId, group.EffectiveRisk, group.Differences, group.MergeParts);
            }).ToArray();
            return new NativeVocabularyDuplicateScan(true, shown, groups.Count, groups.Sum(g => g.Words.Count - 1),
                parts.Count, parts.Sum(part => part.RemovableCount),
                groups.Count(g => g.EffectiveRisk == VocabularyDuplicateRisk.Review),
                groups.Count(g => g.EffectiveRisk == VocabularyDuplicateRisk.Blocked));
        }, cancellationToken);

    private static NativeVocabularyDuplicateWord DuplicateWord(VocabularyDuplicateWordInfo info)
    {
        var word = info.Word;
        return new NativeVocabularyDuplicateWord(word.Id, NativeShownTerm.Of(word.TargetLanguageTerm),
            NativeShownTerm.Of(word.NativeLanguageTerm), word.Language, word.LexicalUnitType, info.ResourceCount,
            info.EncodingScore, EncodingScoreHelper.GetLabel(info.EncodingScore),
            string.IsNullOrWhiteSpace(word.MnemonicText) ? null : word.MnemonicText,
            !string.IsNullOrWhiteSpace(word.MnemonicImageUri), !string.IsNullOrWhiteSpace(word.AudioPronunciationUri),
            string.IsNullOrWhiteSpace(word.Lemma) ? null : word.Lemma.Trim(), info.UsedByOthers, info.Mastery,
            info.Attempts);
    }

    /// <summary>The shared scan (<c>LearningResourceRepository.ScanDuplicateGroupsAsync</c>) over the owner's device rows.</summary>
    private static async Task<List<VocabularyDuplicateGroup>> ScanAsync(SqliteConnection connection, string owner,
        string? focusKey, CancellationToken cancellationToken)
    {
        var words = await connection.QueryAsync(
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
        var keptApart = (await connection.QueryAsync(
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
        var resourceCounts = (await connection.QueryAsync(
            """
            SELECT m."VocabularyWordId", COUNT(DISTINCT m."ResourceId") AS "N" FROM "ResourceVocabularyMapping" m
            JOIN "LearningResource" r ON r."Id" = m."ResourceId" WHERE r."UserProfileId" = @owner
            GROUP BY m."VocabularyWordId"
            """, r => (Id: r.Str("VocabularyWordId"), N: r.Int("N")), cancellationToken, ("@owner", owner))
            .ConfigureAwait(false)).Where(row => ids.Contains(row.Id)).ToDictionary(row => row.Id, row => row.N, StringComparer.Ordinal);
        var history = (await connection.QueryAsync(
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

    public Task<NativeVocabularyMergeResult> MergeOwnedVocabularyDuplicatesAsync(
        string owner, string keeperWordId, IReadOnlyList<string> duplicateWordIds, CancellationToken cancellationToken) =>
        WriteAsync(owner, NativeVocabularyMergeResult.None, async (connection, transaction) =>
        {
            if (string.IsNullOrWhiteSpace(keeperWordId) || duplicateWordIds is null)
                return NativeVocabularyMergeResult.None;
            var copies = duplicateWordIds.Where(id => !string.IsNullOrWhiteSpace(id) && id != keeperWordId)
                .Distinct(StringComparer.Ordinal).ToList();
            if (copies.Count == 0)
                return NativeVocabularyMergeResult.None;
            var merge = await MergeAsync(connection, transaction, owner, keeperWordId, copies, cancellationToken)
                .ConfigureAwait(false);
            return merge.Changed
                ? new NativeVocabularyMergeResult(merge.Deleted, true, false)
                : new NativeVocabularyMergeResult(merge.Deleted, false, false, merge.RefusalKey);
        }, cancellationToken);

    public Task<NativeVocabularyMergeAllResult> MergeSafeOwnedVocabularyDuplicatesAsync(
        string owner, string? focusTerm, IReadOnlyCollection<string> leaveOut, IReadOnlyCollection<string> keepers,
        CancellationToken cancellationToken) =>
        WriteAsync(owner, NativeVocabularyMergeAllResult.None, async (connection, transaction) =>
        {
            var safe = (await ScanAsync(connection, owner, VocabularyDuplicatePolicy.NormalizeTargetTerm(focusTerm),
                    cancellationToken).ConfigureAwait(false))
                .SelectMany(group => group.MergeParts
                    .Select(part => VocabularyDuplicatePolicy.ForPage(part, leaveOut, keepers))
                    .OfType<VocabularyDuplicateMergePart>().Select(part => (Group: group, Part: part)))
                .ToList();
            int merged = 0, removed = 0;
            var refused = new List<NativeVocabularyMergeRefusal>();
            foreach (var (group, part) in safe)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var result = await MergeAsync(connection, transaction, owner, part.KeeperId, part.OtherIds.ToList(),
                    cancellationToken).ConfigureAwait(false);
                if (result.Changed)
                {
                    merged++;
                    removed += result.Deleted;
                }
                else
                    refused.Add(new NativeVocabularyMergeRefusal(group.DisplayTerm,
                        result.RefusalKey ?? "Vocabulary_MergeRefusedNothingToMove"));
            }
            return merged == 0 && refused.Count == 0
                ? NativeVocabularyMergeAllResult.None
                : new NativeVocabularyMergeAllResult(merged, removed, refused, false);
        }, cancellationToken);

    public Task<IReadOnlyList<NativeVocabularyDuplicateDecision>> GetOwnedVocabularyDuplicateDecisionsAsync(
        string owner, string? focusTerm, CancellationToken cancellationToken) =>
        ReadAsync<IReadOnlyList<NativeVocabularyDuplicateDecision>>(owner, [], async connection =>
        {
            var termKey = VocabularyDuplicatePolicy.NormalizeTargetTerm(focusTerm);
            var decisions = await connection.QueryAsync(
                """
                SELECT * FROM "VocabularyDuplicateDecision" WHERE "UserProfileId" = @owner AND "UndoneAt" IS NULL
                  AND (@term = '' OR "TermKey" = @term) ORDER BY "DecidedAt" DESC LIMIT 50
                """, r => new VocabularyDuplicateDecision
                {
                    Id = r.Str("Id"), TermKey = r.Str("TermKey"),
                    Kind = Enum.TryParse<VocabularyDuplicateDecisionKind>(r.Str("Kind"), true, out var kind) ? kind : default,
                    CopyIds = r.Str("CopyIds"), KeeperId = r.StrOrNull("KeeperId"),
                    DecidedBy = Enum.TryParse<VocabularyDuplicateDecider>(r.Str("DecidedBy"), true, out var by) ? by : default,
                    Reason = r.StrOrNull("Reason"), DecidedAt = r.Time("DecidedAt"),
                }, cancellationToken, ("@owner", owner), ("@term", termKey ?? string.Empty)).ConfigureAwait(false);
            var wordIds = decisions.SelectMany(d => d.KeeperId is { } keeper ? [keeper] : d.CopyIdList)
                .Distinct(StringComparer.Ordinal).ToArray();
            var words = new Dictionary<string, (string? Target, string? Native)>(StringComparer.Ordinal);
            if (wordIds.Length > 0)
            {
                var list = Sql.InList("w", wordIds);
                foreach (var row in await connection.QueryAsync(
                    $"SELECT \"Id\", \"TargetLanguageTerm\", \"NativeLanguageTerm\" FROM \"VocabularyWord\" WHERE \"UserProfileId\" = @owner AND \"Id\" IN ({list.Placeholders})",
                    r => (Id: r.Str("Id"), Target: r.StrOrNull("TargetLanguageTerm"), Native: r.StrOrNull("NativeLanguageTerm")),
                    cancellationToken, [("@owner", owner), .. list.Args]).ConfigureAwait(false))
                    words[row.Id] = (row.Target, row.Native);
            }
            return decisions.Select(decision =>
            {
                var shown = (decision.KeeperId is { } keeper ? [keeper] : decision.CopyIdList)
                    .Where(words.ContainsKey).Select(id => words[id]).ToList();
                var term = shown.Select(word => word.Target?.Trim()).FirstOrDefault(text => !string.IsNullOrEmpty(text));
                return new NativeVocabularyDuplicateDecision(decision.Id, decision.Kind, term ?? decision.TermKey,
                    shown.Select(word => word.Native?.Trim() ?? string.Empty).ToArray(), decision.DecidedBy, decision.Reason);
            }).ToArray();
        }, cancellationToken);

    // The server records, undoes and applies duplicate decisions; the sync contract has no change for a
    // device to ask for them yet (docs/native-review-backlog.md), so these say so rather than pretend.

    public Task<NativeVocabularyMergeResult> UndoOwnedVocabularyDuplicateDecisionAsync(
        string owner, string decisionId, CancellationToken cancellationToken)
    {
        logger.LogWarning("Undoing a duplicate decision is not available on the device data layer yet.");
        return Task.FromResult(NativeVocabularyMergeResult.None with { RefusalKey = "Vocabulary_DuplicatesKeepApartFailed" });
    }

    public Task<NativeVocabularyMergeResult> KeepOwnedVocabularyDuplicatesApartAsync(
        string owner, IReadOnlyCollection<string> wordIds, CancellationToken cancellationToken)
    {
        logger.LogWarning("Keeping duplicates apart is not available on the device data layer yet.");
        return Task.FromResult(NativeVocabularyMergeResult.None with { RefusalKey = "Vocabulary_DuplicatesKeepApartFailed" });
    }

    public Task<NativeVocabularyDuplicateAiResult> ResolveOwnedVocabularyDuplicatesWithAiAsync(
        string owner, IReadOnlyCollection<string> leaveOut, IReadOnlyCollection<string> keepers,
        CancellationToken cancellationToken)
    {
        logger.LogWarning("Resolving duplicates with AI is not available on the device data layer yet.");
        return Task.FromResult(NativeVocabularyDuplicateAiResult.None with { AiUnavailable = true });
    }

    /// <summary>
    /// The merge's effect on this device (the shared merge's rules, without folding progress: that is the
    /// server's, replayed from the history), queued as <c>vocabulary.merge</c> under the keeper.
    /// </summary>
    private async Task<VocabularyMergeResult> MergeAsync(SqliteConnection connection, SqliteTransaction transaction,
        string owner, string keeperId, IReadOnlyList<string> copyIds, CancellationToken cancellationToken)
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

        await MoveMinimalPairsAsync(connection, transaction, owner, keeperId, copyIds, copyList, now, cancellationToken)
            .ConfigureAwait(false);
        await MovePhrasePartsAsync(connection, transaction, keeperId, copyIds, copyList, cancellationToken).ConfigureAwait(false);
        await MoveProgressAsync(connection, transaction, owner, keeperId, copyList, now, cancellationToken)
            .ConfigureAwait(false);

        await connection.ExecuteAsync(transaction,
            $"DELETE FROM \"VocabularyWord\" WHERE \"UserProfileId\" = @owner AND \"Id\" IN ({copyList.Placeholders})",
            cancellationToken, [("@owner", owner), .. copyArgs]).ConfigureAwait(false);
        await DeviceOutbox.EnqueueVocabularyMergeAsync(connection, transaction, owner, keeperId, copyIds, now,
            cancellationToken).ConfigureAwait(false);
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
}
