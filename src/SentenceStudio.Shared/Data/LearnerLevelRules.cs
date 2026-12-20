namespace SentenceStudio.Data;

public static class LearnerLevelRules
{
    /// <summary>
    /// The change time of a row made here. A device that has not yet downloaded the learner's
    /// rows makes one too, and a level the learner chose anywhere, at any time, must win the
    /// sync over it.
    /// </summary>
    public static readonly DateTime ChangedAt = DateTime.UnixEpoch;
}
