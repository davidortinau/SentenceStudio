using static SentenceStudio.Native.Device.Library.DeviceLibraryWrites;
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
            var groups = await ScanAsync(connection, null, owner, VocabularyDuplicatePolicy.NormalizeTargetTerm(focusTerm),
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
            var merge = await MergeAsync(connection, transaction, logger, owner, keeperWordId, copies, cancellationToken)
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
            var safe = (await ScanAsync(connection, transaction, owner, VocabularyDuplicatePolicy.NormalizeTargetTerm(focusTerm),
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
                var result = await MergeAsync(connection, transaction, logger, owner, part.KeeperId, part.OtherIds.ToList(),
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





}
