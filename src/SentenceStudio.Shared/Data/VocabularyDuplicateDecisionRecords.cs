using Microsoft.Extensions.Logging;
namespace SentenceStudio.Data;

/// <summary>One group the AI resolved: what it decided, the decisions recorded (for Undo) and why.</summary>
/// <param name="Meanings">The meaning of each set, in the AI's order.</param>
public sealed record VocabularyDuplicateApplied(
    string DisplayTerm, VocabularyDuplicateAiVerdict Verdict, IReadOnlyList<string> DecisionIds,
    IReadOnlyList<string> Meanings, int RemovedCopies, string Reason);

/// <summary>
/// What an AI duplicate pass did: the groups it applied (a group that stopped partway is here
/// with what it made, and in <see cref="Refused"/> with why it stopped), the calls left for the
/// learner (not sure enough, or unusable), and the groups it could not apply.
/// </summary>
public sealed record VocabularyDuplicateApplyResult(
    IReadOnlyList<VocabularyDuplicateApplied> Applied,
    IReadOnlyList<VocabularyDuplicateAiResult> NeedsYou,
    IReadOnlyList<(string DisplayTerm, string RefusalKey)> Refused)
{
    public static VocabularyDuplicateApplyResult None { get; } = new([], [], []);

    public int MergedGroups => Applied.Count(item => item.Verdict != VocabularyDuplicateAiVerdict.DifferentWords);

    public int KeptApartGroups => Applied.Count(item => item.Verdict == VocabularyDuplicateAiVerdict.DifferentWords);

    public int RemovedCopies => Applied.Sum(item => item.RemovedCopies);
}

/// <summary>
/// A standing duplicate decision as the page lists it: the term and the meanings its copies have
/// now (the kept word's for a merge), who decided and why.
/// </summary>
public sealed record VocabularyDuplicateDecisionSummary(
    string Id, VocabularyDuplicateDecisionKind Kind, string DisplayTerm, IReadOnlyList<string> Meanings,
    VocabularyDuplicateDecider DecidedBy, string? Reason, DateTime DecidedAt);
