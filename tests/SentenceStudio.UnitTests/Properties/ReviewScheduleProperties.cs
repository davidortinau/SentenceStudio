using CsCheck;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.UnitTests.Properties;

/// <summary>
/// Properties of spaced-repetition scheduling (VocabularyMasteryCalculator.ApplyAttempt) over any
/// sequence of answers: the schedule stays within its bounds and always points to the future.
/// </summary>
public class ReviewScheduleProperties
{
    private static readonly DateTime T0 = new(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly string[] Modes = ["MultipleChoice", "Text", "Voice"];

    private static readonly Gen<(bool Correct, string Mode, float Weight, int GapMinutes)> Answer =
        Gen.Select(Gen.Bool, Gen.Int[0, 2].Select(i => Modes[i]), Gen.Float[0f, 3f], Gen.Int[1, 60 * 24 * 90]);

    [Fact]
    public void Any_sequence_of_answers_keeps_the_schedule_within_its_bounds() =>
        Answer.Array[1, 40].Sample(answers =>
        {
            var progress = new VocabularyProgress { Id = "p", UserId = "u", VocabularyWordId = "w" };
            var at = T0;
            foreach (var (correct, mode, weight, gap) in answers)
            {
                at = at.AddMinutes(gap);
                VocabularyMasteryCalculator.ApplyAttempt(progress, new VocabularyAttempt
                {
                    VocabularyWordId = "w", UserId = "u", Activity = "VocabularyQuiz", InputMode = mode,
                    WasCorrect = correct, DifficultyWeight = weight,
                }, at);

                var ok = progress.ReviewInterval is >= 1 and <= 365
                    && progress.EaseFactor is >= 1.3f and <= 2.5f
                    && progress.NextReviewDate > at
                    && progress.NextReviewDate == at.AddDays(progress.ReviewInterval)
                    && progress.MasteryScore is >= 0f and <= 1f
                    && progress.CorrectAttempts <= progress.TotalAttempts;
                if (!ok)
                    return false;
            }
            return progress.TotalAttempts == answers.Length;
        }, iter: 500);
}
