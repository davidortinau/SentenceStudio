namespace SentenceStudio.Shared.Models;

/// <summary>
/// A word's learning stage as the Study screen counts it: never practised, practised but not
/// Known, or Known by <see cref="Services.VocabularyKnownRule"/> in the learner's mode. Stored as
/// its name.
/// </summary>
public enum VocabularyStage
{
    New,
    Learning,
    Known,
}

/// <summary>
/// One change of a word's stage, recorded when its progress row is saved (Study dashboard
/// redesign: "words newly Known today; words moved up a stage today"). Owner-scoped,
/// synced, and never changed after it is written; the device that saved the progress writes it.
/// </summary>
public class VocabularyStageChange
{
    public string Id { get; set; } = string.Empty;

    public string UserProfileId { get; set; } = string.Empty;

    public string VocabularyWordId { get; set; } = string.Empty;

    public VocabularyStage FromStage { get; set; }

    public VocabularyStage ToStage { get; set; }

    /// <summary>
    /// UTC instant of the answer or mark that changed the stage, as the device that sent it timed it; never
    /// later than the server's clock, nor earlier than the word's change before it.
    /// </summary>
    public DateTime ChangedAt { get; set; }
}
