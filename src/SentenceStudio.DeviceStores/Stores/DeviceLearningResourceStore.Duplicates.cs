using Microsoft.Extensions.Logging;
using SentenceStudio.Data;
using SentenceStudio.DeviceData;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;
using static SentenceStudio.Native.Device.Library.DeviceLibraryWrites;

namespace SentenceStudio.Native.Device.Stores;

// Find Duplicates on the device: the shared scan over the owner's rows, and merges made here at
// once and queued as vocabulary.merge (the server runs the real merge and records the decision).
// Keeping copies apart, undoing a decision and the AI's judgement are the server's: the sync
// contract has no change for a device to ask for them yet (docs/native-review-backlog.md), so
// they say so rather than pretend.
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
        CancellationToken ct = default, string? userProfileId = null)
    {
        logger.LogWarning("Keeping duplicates apart is not available on the device data layer yet.");
        return Task.FromResult(false);
    }

    public Task<bool> UndoDuplicateDecisionAsync(string decisionId, CancellationToken ct = default, string? userProfileId = null)
    {
        logger.LogWarning("Undoing a duplicate decision is not available on the device data layer yet.");
        return Task.FromResult(false);
    }

    // Thrown, not an empty list: an empty list would read as "nothing for the AI to judge". The
    // page reports the error after the rules' merges, which are already made.
    public Task<IReadOnlyList<VocabularyDuplicateAiGroup>> GetDuplicateGroupsForAiAsync(
        CancellationToken ct = default, string? userProfileId = null) =>
        throw new NotSupportedException("Resolving duplicates with AI is not available on this device yet.");

    public Task<VocabularyDuplicateApplyResult> ApplyDuplicateResolutionAsync(
        IReadOnlyList<VocabularyDuplicateAiGroup> asked, IReadOnlyList<VocabularyDuplicateAiResult> results,
        CancellationToken ct = default, string? userProfileId = null, IReadOnlyCollection<string>? keepers = null) =>
        throw new NotSupportedException("Resolving duplicates with AI is not available on this device yet.");
}
