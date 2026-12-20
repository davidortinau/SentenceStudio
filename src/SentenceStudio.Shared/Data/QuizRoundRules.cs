namespace SentenceStudio.Data;

public static class QuizRoundRules
{
    /// <summary>Clients stamp learning records with their own clocks; allow for drift against the run's start.</summary>
    public static readonly TimeSpan ClientClockDrift = TimeSpan.FromMinutes(5);

    public static DateTime AsUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Local => value.ToUniversalTime(),
        DateTimeKind.Unspecified => DateTime.SpecifyKind(value, DateTimeKind.Utc),
        _ => value
    };

    public const string Activity = "VocabularyQuiz";
}
