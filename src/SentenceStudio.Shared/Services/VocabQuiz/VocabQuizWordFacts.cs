using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Shared.Services;

/// <summary>How well the learner knows the word that is asked, and why it is asked this way.</summary>
public sealed record VocabQuizWordFacts(
    LearningStatus Status,
    int TotalAttempts, int CorrectAttempts, float Accuracy,
    float CurrentStreak, int ProductionInStreak, float EffectiveStreak,
    float MasteryScore, DateTime? NextReviewDate, int ReviewInterval,
    float EaseFactor, bool IsDueForReview, string Mode, bool DueOnly,
    string WhyModeKey, int RecognitionDemonstrations)
{
    public static VocabQuizWordFacts Of(VocabularyQuizItem word, string mode, bool dueOnly)
    {
        var progress = word.Progress;
        return new(
            VocabularyKnownRule.Status(progress, word.LearningMode),
            progress?.TotalAttempts ?? 0, progress?.CorrectAttempts ?? 0, progress?.Accuracy ?? 0f,
            progress?.CurrentStreak ?? 0f, progress?.ProductionInStreak ?? 0, progress?.EffectiveStreak ?? 0f,
            progress?.MasteryScore ?? 0f, progress?.NextReviewDate, progress?.ReviewInterval ?? 1,
            progress?.EaseFactor ?? 2.5f, progress?.IsDueForReview == true, mode, dueOnly, Why(word, mode),
            Math.Clamp(progress?.QuizRecognitionDemonstrations ?? 0, 0, 3));
    }

    private static string Why(VocabularyQuizItem word, string mode) => word.PendingRecognitionCheck
        ? "NativeVocabQuiz_ModeRecognitionCheck"
        : mode == "Text"
            ? word.RequiresFullSessionDemonstration && word.UseKnownWordShortcut
                ? "NativeVocabQuiz_ModeKnownConfirmation"
                : (word.Progress?.CurrentStreak ?? 0f) >= 3f
                    ? "NativeVocabQuiz_ModeLifetimeStreak"
                    : "NativeVocabQuiz_ModeMastery"
            : word.RequiresFullSessionDemonstration
                ? "NativeVocabQuiz_ModeFocusRecognition"
                : "NativeVocabQuiz_ModeBuildingRecognition";
}
