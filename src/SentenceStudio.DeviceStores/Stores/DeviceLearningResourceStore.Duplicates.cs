using Microsoft.Extensions.Logging;
using SentenceStudio.Contracts.Sync;
using SentenceStudio.Data;
using SentenceStudio.Native.Device.Library;
using SentenceStudio.DeviceData;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;
using static SentenceStudio.Native.Device.Library.DeviceLibraryWrites;

namespace SentenceStudio.Native.Device.Stores;

// Find Duplicates on the device: the shared scan over the owner's rows; merges, copies kept apart,
// Undo and the AI's calls made here at once and queued (vocabulary.merge, vocabulary.keepApart,
// vocabulary.undoDecision): the server applies the same rules and its rows replace these on the
// next pull (DeviceDuplicateDecisions).
public sealed partial class DeviceLearningResourceStore
{
    public Task<VocabularyDuplicateScanResult> FindDuplicateVocabularyGroupsAsync(
        string? focusTerm = null, int skip = 0, int take = 20, CancellationToken ct = default, string? userProfileId = null) =>
        ReadAsync(userProfileId, nameof(FindDuplicateVocabularyGroupsAsync),
            new VocabularyDuplicateScanResult(Array.Empty<VocabularyDuplicateGroup>(), 0, 0), async (connection, owner) =>
            {
                take = Math.Clamp(take, 1, 100);
                skip = Math.Max(0, skip);
                var groups = await ScanAsync(connection, null, owner, VocabularyDuplicatePolicy.NormalizeTargetTerm(focusTerm), ct)
                    .ConfigureAwait(false);
                var parts = groups.SelectMany(group => group.MergeParts).ToList();
                return new VocabularyDuplicateScanResult(groups.Skip(skip).Take(take).ToList(), groups.Count,
                    groups.Sum(group => group.Words.Count - 1), parts.Count, parts.Sum(part => part.RemovableCount),
                    groups.Count(group => group.EffectiveRisk == VocabularyDuplicateRisk.Review),
                    groups.Count(group => group.EffectiveRisk == VocabularyDuplicateRisk.Blocked));
            }, ct);

    public Task<VocabularyMergeResult> MergeVocabularyWordsWithResultAsync(
        string keeperWordId, List<string> deleteWordIds, CancellationToken ct = default, string? userProfileId = null)
    {
        var copies = (deleteWordIds ?? []).Where(id => !string.IsNullOrWhiteSpace(id) && id != keeperWordId)
            .Distinct(StringComparer.Ordinal).ToList();
        if (string.IsNullOrWhiteSpace(keeperWordId) || copies.Count == 0)
            return Task.FromResult(VocabularyMergeResult.None);
        return WriteAsync(userProfileId, nameof(MergeVocabularyWordsWithResultAsync), VocabularyMergeResult.None,
            (connection, transaction, owner) => MergeAsync(connection, transaction, logger, owner, keeperWordId, copies, ct),
            ct);
    }

    public Task<VocabularyMergeAllResult> MergeSafeDuplicateGroupsAsync(
        CancellationToken ct = default, string? userProfileId = null, string? focusTerm = null,
        IReadOnlyCollection<string>? leaveOut = null, IReadOnlyCollection<string>? keepers = null) =>
        WriteAsync(userProfileId, nameof(MergeSafeDuplicateGroupsAsync), VocabularyMergeAllResult.None,
            async (connection, transaction, owner) =>
            {
                var safe = (await ScanAsync(connection, transaction, owner, VocabularyDuplicatePolicy.NormalizeTargetTerm(focusTerm), ct)
                        .ConfigureAwait(false))
                    .SelectMany(group => group.MergeParts
                        .Select(part => VocabularyDuplicatePolicy.ForPage(part, leaveOut ?? [], keepers ?? []))
                        .OfType<VocabularyDuplicateMergePart>().Select(part => (Group: group, Part: part)))
                    .ToList();
                int merged = 0, removed = 0;
                var refused = new List<(string DisplayTerm, string RefusalKey)>();
                foreach (var (group, part) in safe)
                {
                    ct.ThrowIfCancellationRequested();
                    var result = await MergeAsync(connection, transaction, logger, owner, part.KeeperId,
                        part.OtherIds.ToList(), ct).ConfigureAwait(false);
                    if (result.Changed)
                    {
                        merged++;
                        removed += result.Deleted;
                    }
                    else
                        refused.Add((group.DisplayTerm, result.RefusalKey ?? "Vocabulary_MergeRefusedNothingToMove"));
                }
                return merged == 0 && refused.Count == 0
                    ? VocabularyMergeAllResult.None
                    : new VocabularyMergeAllResult(merged, removed, refused);
            }, ct);

    /// <summary>The standing decisions the device pulled from the server, newest first.</summary>
    public Task<IReadOnlyList<VocabularyDuplicateDecisionSummary>> GetStandingDuplicateDecisionsAsync(
        CancellationToken ct = default, string? userProfileId = null, string? focusTerm = null) =>
        ReadAsync<IReadOnlyList<VocabularyDuplicateDecisionSummary>>(userProfileId,
            nameof(GetStandingDuplicateDecisionsAsync), [], async (connection, owner) =>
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
                    }, ct, ("@owner", owner), ("@term", termKey ?? string.Empty)).ConfigureAwait(false);
                var wordIds = decisions.SelectMany(d => d.KeeperId is { } keeper ? [keeper] : d.CopyIdList)
                    .Distinct(StringComparer.Ordinal).ToArray();
                var words = new Dictionary<string, (string? Target, string? Native)>(StringComparer.Ordinal);
                foreach (var chunk in wordIds.Chunk(500))
                {
                    var list = Sql.InList("w", chunk);
                    foreach (var row in await connection.QueryAsync(
                        $"SELECT \"Id\", \"TargetLanguageTerm\", \"NativeLanguageTerm\" FROM \"VocabularyWord\" WHERE \"UserProfileId\" = @owner AND \"Id\" IN ({list.Placeholders})",
                        r => (Id: r.Str("Id"), Target: r.StrOrNull("TargetLanguageTerm"), Native: r.StrOrNull("NativeLanguageTerm")),
                        ct, [("@owner", owner), .. list.Args]).ConfigureAwait(false))
                        words[row.Id] = (row.Target, row.Native);
                }
                return decisions.Select(decision =>
                {
                    var shown = (decision.KeeperId is { } keeper ? [keeper] : decision.CopyIdList)
                        .Where(words.ContainsKey).Select(id => words[id]).ToList();
                    var term = shown.Select(word => word.Target?.Trim()).FirstOrDefault(text => !string.IsNullOrEmpty(text));
                    return new VocabularyDuplicateDecisionSummary(decision.Id, decision.Kind, term ?? decision.TermKey,
                        shown.Select(word => word.Native?.Trim() ?? string.Empty).ToArray(), decision.DecidedBy,
                        decision.Reason, decision.DecidedAt);
                }).ToArray();
            }, ct);

    public Task<bool> KeepDuplicatesApartAsync(
        IReadOnlyCollection<string> copyIds, VocabularyDuplicateDecider decidedBy, string? reason,
        CancellationToken ct = default, string? userProfileId = null) =>
        WriteAsync(userProfileId, nameof(KeepDuplicatesApartAsync), false, (connection, transaction, owner) =>
            DeviceDuplicateDecisions.KeepApartAsync(connection, transaction, logger, owner,
                (copyIds ?? []).Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal)
                    .Select(id => new SyncDuplicateCopy(id)).ToArray(),
                decidedBy, reason, ct), ct);

    public Task<bool> UndoDuplicateDecisionAsync(string decisionId, CancellationToken ct = default, string? userProfileId = null) =>
        string.IsNullOrWhiteSpace(decisionId)
            ? Task.FromResult(false)
            : WriteAsync(userProfileId, nameof(UndoDuplicateDecisionAsync), false, (connection, transaction, owner) =>
                DeviceDuplicateDecisions.UndoAsync(connection, transaction, logger, owner, decisionId, ct), ct);

    public Task<IReadOnlyList<VocabularyDuplicateAiGroup>> GetDuplicateGroupsForAiAsync(
        CancellationToken ct = default, string? userProfileId = null) =>
        ReadAsync<IReadOnlyList<VocabularyDuplicateAiGroup>>(userProfileId, nameof(GetDuplicateGroupsForAiAsync), [],
            (connection, owner) => DeviceDuplicateDecisions.GroupsForAiAsync(connection, owner, ct), ct);

    /// <summary>
    /// The AI's sure calls applied here as the server applies them, each group in its own write
    /// (a group that fails leaves the others made), and queued for the server; calls that are not
    /// sure come back for the learner, untouched.
    /// </summary>
    public async Task<VocabularyDuplicateApplyResult> ApplyDuplicateResolutionAsync(
        IReadOnlyList<VocabularyDuplicateAiGroup> asked, IReadOnlyList<VocabularyDuplicateAiResult> results,
        CancellationToken ct = default, string? userProfileId = null, IReadOnlyCollection<string>? keepers = null)
    {
        var askedById = asked.ToDictionary(group => group.GroupId, StringComparer.Ordinal);
        var chosen = keepers?.ToHashSet(StringComparer.Ordinal) ?? [];
        var applied = new List<VocabularyDuplicateApplied>();
        var needsYou = new List<VocabularyDuplicateAiResult>();
        var refused = new List<(string DisplayTerm, string RefusalKey)>();
        foreach (var result in results)
        {
            if (ct.IsCancellationRequested)
                break;
            var call = result.Call;
            askedById.TryGetValue(call.GroupId, out var seen);
            if (!call.IsSure)
            {
                needsYou.Add(result);
                continue;
            }
            VocabularyDuplicateApplied? done;
            string? refusal;
            try
            {
                (done, refusal) = await WriteAsync<(VocabularyDuplicateApplied?, string?)>(userProfileId,
                    nameof(ApplyDuplicateResolutionAsync), (null, "Vocabulary_MergeFailed"), async (connection, transaction, owner) =>
                    {
                        var group = (await ScanAsync(connection, transaction, owner, call.GroupId, ct).ConfigureAwait(false))
                            .FirstOrDefault(found => found.NormalizedTerm == call.GroupId);
                        if (seen is null || group is null || DeviceDuplicateDecisions.Changed(group, seen))
                            return (null, "Vocabulary_DuplicatesChangedSinceAi");
                        return await DeviceDuplicateDecisions.ApplyCallAsync(connection, transaction, logger, owner, group,
                            call, chosen, ct).ConfigureAwait(false);
                    }, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                // The group's write rolled back whole; what earlier groups made is still reported.
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "AI duplicate resolution on the device: the group {Term} failed; nothing of it was made.",
                    call.GroupId);
                (done, refusal) = (null, "Vocabulary_MergeFailed");
            }
            if (done is not null)
                applied.Add(done);
            if (refusal is not null)
                refused.Add((seen?.Term ?? call.GroupId, refusal));
        }
        logger.LogInformation(
            "AI duplicate resolution on the device: {Applied} groups applied ({Removed} copies removed), {NeedsYou} for the learner, {Refused} refused.",
            applied.Count, applied.Sum(item => item.RemovedCopies), needsYou.Count, refused.Count);
        return new VocabularyDuplicateApplyResult(applied, needsYou, refused);
    }
}
