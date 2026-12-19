using System.Text.Json;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Adapters;

/// <summary>
/// The quiz turn receipt's rules, shared by the EF committer
/// (<see cref="NativeQuizAttemptCommitterAdapter"/>) and the device one: they read no database.
/// </summary>
internal static class NativeQuizReceiptRules
{
    private static readonly JsonSerializerOptions JsonOptions = NativeJson.Web;

    internal static VocabQuizSessionSnapshot ValidatePendingTurn(
        string userId, string launchContextKey, string turnId,
        VocabQuizSavedState stored, VocabularyAttempt attempt)
    {
        var snapshot = stored.Snapshot;
        if (stored.UserId != userId || stored.LaunchContextKey != launchContextKey
            || stored.TurnId != turnId || stored.SummaryVisible
            || stored.RequiresCorrection || stored.PendingAttempt is null
            || !SameAttempt(stored.PendingAttempt, attempt)
            || snapshot.PlanItemId?.StartsWith("adhoc-", StringComparison.Ordinal) == true
            || stored.IsRepractice == true && string.IsNullOrWhiteSpace(snapshot.PlanItemId)
            || snapshot.FocusVocabularyIds is null || snapshot.ResourceIds is null
            || snapshot.BatchPool is null || snapshot.RoundWordOrder is null
            || snapshot.SessionItemsWordIds is null
            || snapshot.BatchPool.Count is < 1 or > 20
            || snapshot.BatchPool.Any(item => item is null
                || string.IsNullOrWhiteSpace(item.WordId))
            || snapshot.BatchPool.Select(item => item.WordId)
                .Distinct(StringComparer.Ordinal).Count() != snapshot.BatchPool.Count
            || snapshot.RoundWordOrder.Count is < 1 or > 10
            || snapshot.RoundWordOrder.Distinct(StringComparer.Ordinal).Count()
                != snapshot.RoundWordOrder.Count
            || snapshot.SessionItemsWordIds.Distinct(StringComparer.Ordinal).Count()
                != snapshot.SessionItemsWordIds.Count
            || snapshot.ResourceIds.Count > 1
                && !string.IsNullOrWhiteSpace(snapshot.PlanItemId)
            || snapshot.CurrentTurnInRound < 0
            || snapshot.CurrentTurnInRound >= snapshot.RoundWordOrder.Count
            || snapshot.UserMode is not ("Text" or "MultipleChoice")
            || snapshot.TotalTurns < 1 || snapshot.CorrectCount < 0
            || snapshot.CorrectCount > snapshot.TotalTurns
            || VocabQuizSessionSnapshot.BuildLaunchContextKey(
                snapshot.PlanItemId, snapshot.FocusVocabularyIds,
                snapshot.ResourceIds, snapshot.DueOnly,
                snapshot.SkillId) != launchContextKey
            || snapshot.RoundWordOrder[snapshot.CurrentTurnInRound]
                != attempt.VocabularyWordId
            || stored.DisplayDirection is not ("Mixed" or "NativeToTarget" or "TargetToNative")
            || stored.DisplayDirection == "NativeToTarget"
                && !snapshot.PromptUsesNativeLanguage
            || stored.DisplayDirection == "TargetToNative"
                && snapshot.PromptUsesNativeLanguage
            || attempt.UserId != userId || attempt.Activity != "VocabularyQuiz"
            || attempt.InputMode != snapshot.UserMode
            || attempt.ContextType != "Isolated"
            || attempt.LearningResourceId is not null
            || attempt.UserConfidence is not null
            || attempt.PenaltyOverride is not null
            || attempt.ResponseTimeMs < 0
            || string.IsNullOrWhiteSpace(attempt.UserInput)
            || string.IsNullOrWhiteSpace(attempt.ExpectedAnswer)
            || attempt.DifficultyWeight !=
                (attempt.InputMode == "Text" ? 1.5f : 1.0f))
            throw new InvalidOperationException(
                "Quiz attempt does not match a durable, approved pending turn.");

        return snapshot;
    }

    internal static VocabQuizSavedState ReadStoredState(string json)
    {
        try
        {
            return VocabQuizSavedState.Deserialize(json);
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException(
                "The persisted quiz snapshot cannot be trusted.", ex);
        }
    }

    // JSON array escaping makes the pair injective even if a context contains
    // delimiters. The existing filtered unique index supplies the constraint.
    internal static string ReceiptKey(string launchContextKey, string turnId) =>
        NativeJson.Serialize(new[] { launchContextKey, turnId }, JsonOptions);

    internal static bool SameAttempt(VocabularyAttempt left, VocabularyAttempt right) =>
        string.Equals(NativeJson.Serialize(left, JsonOptions),
            NativeJson.Serialize(right, JsonOptions), StringComparison.Ordinal);

    internal static bool ContextMatches(
        VocabularyLearningContext context, VocabularyAttempt attempt) =>
        context.Activity == attempt.Activity
        && context.InputMode == attempt.InputMode
        && context.WasCorrect == attempt.WasCorrect
        && context.DifficultyScore == attempt.DifficultyWeight
        && context.ResponseTimeMs == attempt.ResponseTimeMs
        && context.UserConfidence == attempt.UserConfidence
        && context.ContextType == attempt.ContextType
        && context.LearningResourceId == attempt.LearningResourceId
        && context.UserInput == attempt.UserInput
        && context.ExpectedAnswer == attempt.ExpectedAnswer
        && context.CorrectAnswersInContext == (attempt.WasCorrect ? 1 : 0);
}
