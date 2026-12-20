using Microsoft.Extensions.Logging;
namespace SentenceStudio.Data;

/// <summary>What the learner chose for a word (docs/known-words-plan.md).</summary>
public enum VocabularyLearnerAction
{
    /// <summary>Mark Known (Learner-led only).</summary>
    MarkKnown,
    /// <summary>Practice again: Learning at typing level, due now.</summary>
    PracticeAgain,
    /// <summary>Start over: from a score of zero.</summary>
    StartOver,
}

/// <summary>How many of the learner's words an action changed, or why none did.</summary>
/// <param name="RefusalKey">The resource key of the reason nothing changed, or null.</param>
public sealed record VocabularyMarkResult(int Changed, string? RefusalKey = null)
{
    public static VocabularyMarkResult Refused(string key) => new(0, key);
}
