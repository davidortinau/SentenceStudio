namespace SentenceStudio.Native.iOS.Features.Quiz;

/// <summary>
/// <paramref name="AnswerShouldFocus"/> is about the page's one text input: the answer field
/// of a question, and in a sentence turn the sentence editor (issue 444), where it says only
/// that the learner is in the editor and Sam has not taken the keyboard since.
/// </summary>
internal sealed record QuizViewInputs(
    string Answer,
    bool CorrectionCompleted,
    bool Busy,
    bool CanRetry,
    bool AnswerShouldFocus,
    string SentenceInput,
    bool KeyboardVisible = false);
