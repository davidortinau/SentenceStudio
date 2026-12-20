using SentenceStudio.Shared.Models;
using SentenceStudio.Shared.Services;

namespace SentenceStudio.Native.Adapters;

/// <summary>The stored journal of one scored quiz turn: the receipt row's state.</summary>
internal static class NativeQuizAttemptReceipts
{
    internal sealed record StoredAttemptReceipt
    {
        public StoredAttemptReceipt() { }

        public int Version { get; init; } = 1;
        public required string UserId { get; init; }
        public required string LaunchContextKey { get; init; }
        public required string TurnId { get; init; }
        public required DateOnly PlanDate { get; init; }
        public required string PlanId { get; init; }
        public required string PlanItemRowId { get; init; }
        public required string SourceSessionId { get; init; }
        public required string SourceStateJson { get; init; }
        public required VocabularyAttempt Attempt { get; init; }
        public required VocabularyProgress ScoredProgress { get; init; }
        public required string LearningContextId { get; init; }
    }
}

/// <summary>The stored journal of one graded "use it in a sentence" submission.</summary>
internal static class NativeQuizSentenceReceipts
{
    internal sealed record SentenceReceiptJournal(
        string UserId, string ContextKey, string TurnId,
        string SubmissionId, string SourceSessionId, string SourceStateJson,
        string WordId, VocabQuizSentenceGrade[] Results, string? ProgressId,
        IReadOnlyList<string> ContextIds)
    {
        public int Version { get; init; } = 1;
    }
}

internal interface INativeQuizCompletion
{
    Task<bool> CompleteQuizAsync(
        NativeQuizLaunch launch, string launchContextKey, string planItemRowId,
        int minutesSpent,
        CancellationToken cancellationToken);

    Task<bool> CompleteAllMasteredAsync(
        NativeQuizLaunch launch, string planItemRowId, int minutesSpent,
        CancellationToken cancellationToken);
}
