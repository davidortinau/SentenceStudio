namespace SentenceStudio.Native.iOS.Features.Quiz;

internal sealed record QuizActions(
    Action<string> AnswerChanged,
    Action<bool> AnswerFocusChanged,
    Action<string> SelectChoice,
    Action PlayPrompt,
    Action<int> PlayChoiceAudio,
    Action SubmitText,
    Action SubmitCorrection,
    Action OverrideAsCorrect,
    Action Next,
    Action Resume,
    Action StartFresh,
    Action ContinueRound,
    Action Done,
    Action Retry,
    Action OpenDetails,
    Action ToggleSentenceHints,
    Action<string> PhotoRendered,
    Action<string, string> PhotoFailed,
    Action OpenPhoto,
    Action TogglePhotoVisible,
    Action<string> SentenceChanged,
    Action SubmitSentence,
    Action CancelSentence,
    Action ContinueAfterSentence,
    Action<string> PromptAppeared,
    Action<bool> KeyboardVisibleChanged)
{
    /// <summary>Issue 432: the summary's offer of fresh words when the round left no word.</summary>
    public Action? FreshWords { get; init; }

    /// <summary>
    /// Issue 444: the sentence editor gained or lost the keyboard. The controller keeps it so
    /// that Sam opening can take the keyboard (<c>YieldInputFocusToSam</c>).
    /// </summary>
    public Action<bool>? SentenceFocusChanged { get; init; }
}
