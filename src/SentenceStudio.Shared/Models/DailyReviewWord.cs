namespace SentenceStudio.Shared.Models;

/// <summary>
/// A word Daily Review is bringing back (docs/daily-review-plan.md): one row per word and pick.
/// Synced; its ID comes from owner, word and the day it was picked
/// (<see cref="Services.SyncIds.DailyReviewWord"/>), so two devices that pick it offline make one
/// row. Days are the learner's local days as <c>yyyy-MM-dd</c>. It never changes the word's score.
/// </summary>
public class DailyReviewWord
{
    public string Id { get; set; } = string.Empty;
    public string UserProfileId { get; set; } = string.Empty;
    public string VocabularyWordId { get; set; } = string.Empty;
    public string Language { get; set; } = string.Empty;

    /// <summary>The plan day the word was missed on.</summary>
    public string SourceDay { get; set; } = string.Empty;
    public string PickedOn { get; set; } = string.Empty;

    /// <summary>Planned visits answered right (a missed one does not count).</summary>
    public int VisitsDone { get; set; }

    /// <summary>The day it is due back; kept as it was once <see cref="CompletedAt"/> is set.</summary>
    public string NextVisitOn { get; set; } = string.Empty;

    /// <summary>The steps missed at the last visit, comma-separated: the next visit repeats only these.</summary>
    public string? MissedStep { get; set; }
    public DateTime? CompletedAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

/// <summary>
/// One answer given in Daily Review. Add-only history with a table of its own: a score rebuild
/// replays every <see cref="VocabularyLearningContext"/>, so an unscored answer there would score.
/// </summary>
public class DailyReviewAnswer
{
    public string Id { get; set; } = string.Empty;
    public string UserProfileId { get; set; } = string.Empty;
    public string VocabularyWordId { get; set; } = string.Empty;

    /// <summary>The word's pick; null in a quick pass.</summary>
    public string? DailyReviewWordId { get; set; }
    public string SessionDay { get; set; } = string.Empty;

    /// <summary>visit, new, mix or quick.</summary>
    public string Kind { get; set; } = string.Empty;
    public string Step { get; set; } = string.Empty;
    public string Prompt { get; set; } = string.Empty;
    public string ExpectedAnswer { get; set; } = string.Empty;
    public string? UserInput { get; set; }

    /// <summary>Null when nothing judged the answer (a recording, a sentence no grader read).</summary>
    public bool? WasCorrect { get; set; }
    public int ResponseTimeMs { get; set; }
    public DateTime AnsweredAt { get; set; }
}
