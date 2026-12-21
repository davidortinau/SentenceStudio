#nullable enable
using Microsoft.Extensions.Logging;
using SentenceStudio.Data;
using SentenceStudio.Services.Spaced;
using SentenceStudio.Shared.Models.Numbers;
namespace SentenceStudio.Services.Numbers;

// Request/Response DTOs
public record NumberSessionRequest(
    string? ContextCode,
    string SubModeCode,
    int ItemCount = 10,
    bool DueOnly = false,
    int? Difficulty = null
);

public record NumberSession(
    Guid SessionId,
    IReadOnlyList<NumberItem> Items,
    NumberSessionRequest Request,
    DateTime StartedAtUtc
);

public record NumberAttemptResult(
    GradeResult Grade,
    MasteryProgressSnapshot Snapshot,
    NumberAttemptReceipt? Receipt = null
);

/// <summary>SM-2 scheduling values of a mastery row.</summary>
public record NumberSm2State(
    double EaseFactor,
    int Interval,
    int Repetitions,
    DateTime DueDate
);

/// <summary>
/// What one submit stored: the attempt, its mastery row, the row's SM-2 state
/// before (<see cref="Prior"/>) and after (<see cref="After"/>) the grade, and
/// the row's post-grade review time and counts. Pass it back to
/// <see cref="NumberSessionService.OverrideAttemptAsync"/>.
/// </summary>
public record NumberAttemptReceipt(
    string AttemptId,
    string MasteryProgressId,
    NumberSm2State Prior,
    NumberSm2State After,
    DateTime? LastReviewed,
    int CorrectCount,
    int TotalCount
);

public enum NumberOverrideOutcome
{
    Applied,
    AlreadyCorrect,
    Refused
}

public record NumberOverrideResult(
    NumberOverrideOutcome Outcome,
    MasteryProgressSnapshot? Snapshot)
{
    public static NumberOverrideResult Refused { get; } = new(NumberOverrideOutcome.Refused, null);
}

public record MasteryProgressSnapshot(
    int CorrectCount,
    int TotalCount,
    int MedianLatencyMs,
    DateTime NextDueDate
);

public record NumberSessionSummary(
    Guid SessionId,
    int TotalItems,
    int CorrectCount,
    int MedianLatencyMs,
    Dictionary<string, int> ErrorClassBreakdown
);
