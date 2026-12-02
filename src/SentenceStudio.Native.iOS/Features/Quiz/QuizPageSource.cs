using Microsoft.SwiftUI;

using SentenceStudio.Native.iOS.Styling;

namespace SentenceStudio.Native.iOS.Features.Quiz;

/// <summary>
/// What a quiz page is drawn from. The scene keeps it for the mounted page (issue 431): a new
/// page is a new answer field, so mounting one while the learner is typing takes the field
/// away and gives its focus to the new one, and the keyboard closes and opens again. An update
/// that would draw the same page (the prompt's autoplay ending, a publish from elsewhere in
/// the app) leaves the mounted page alone instead. So does a busy action (issue 443): a new
/// page for it has a disabled field, which closed the keyboard on Submit and on Play.
/// </summary>
internal sealed record QuizPageSource(
    SourceUiStyle Style,
    double ViewportWidth,
    SwiftDynamicTypeSize DynamicType,
    string Culture,
    NativeQuizState State,
    QuizViewInputs Inputs)
{
    /// <summary>
    /// True when the learner is in the mounted page's answer field and <paramref name="next"/>
    /// would draw that same page with the field still focused. What the mounted page tracks
    /// itself is read from it and not from what it was built with: the typed answer, the
    /// field's focus, and the footer that leaves while the keyboard is up
    /// (<see cref="QuizKeyboardFooter"/>). Two things in the state draw nothing on this head
    /// and so are no change: the autoplay having been asked for, which ends when the prompt
    /// was heard, and the session's elapsed time, which every state the presenter sets carries
    /// anew. A busy action starting or ending (issue 443) is no new page either: the mounted
    /// one shows it in place (<see cref="QuizQuestionView.ShowBusy"/>) and keeps its field, so
    /// the keyboard stays up through Submit's grading and the prompt's playback. A page that
    /// was mounted while busy has a disabled field and is never kept. Anything else (another
    /// turn, a graded answer, the keyboard going to Sam, a theme or a size) is a new page,
    /// but for a wrong answer's correction (<see cref="AsksForCorrectionInPlace"/>).
    /// </summary>
    internal static bool KeepsMounted(
        QuizPageSource? mounted, QuizPageSource next, SwiftView? mountedAnswer)
    {
        ArgumentNullException.ThrowIfNull(next);
        if (mounted is null || mountedAnswer is not { Kind: "textField", IsEnabled: true }
            || !mountedAnswer.FocusRequested || !next.Inputs.AnswerShouldFocus
            || !string.Equals(mountedAnswer.Text, next.Inputs.Answer, StringComparison.Ordinal))
            return false;
        var drawn = mounted.State with { Elapsed = next.State.Elapsed };
        return ReferenceEquals(mounted.Style, next.Style)
            && mounted.ViewportWidth.Equals(next.ViewportWidth)
            && mounted.DynamicType == next.DynamicType
            && string.Equals(mounted.Culture, next.Culture, StringComparison.Ordinal)
            && (drawn == next.State || drawn with { AutoPlayPending = false } == next.State)
            && mounted.Inputs with
            {
                Answer = next.Inputs.Answer,
                AnswerShouldFocus = true,
                Busy = next.Inputs.Busy,
                KeyboardVisible = next.Inputs.KeyboardVisible,
            } == next.Inputs;
    }

    /// <summary>
    /// True when the learner is in the mounted page's answer field, the keyboard's, and
    /// <paramref name="next"/> is the same turn graded wrong and asking for a correction in
    /// that field (issue 443). The mounted page is then changed into the correction's in
    /// place (<see cref="QuizView.CorrectInPlace"/>) and its field stays, so the keyboard
    /// does. Anything that would draw the rest of the page differently (a theme, a size, a
    /// culture, another turn, other counts in the footer) is a new page as before.
    /// </summary>
    internal static bool AsksForCorrectionInPlace(
        QuizPageSource? mounted, QuizPageSource next, SwiftView? mountedAnswer)
    {
        ArgumentNullException.ThrowIfNull(next);
        return mounted is not null
            && mountedAnswer is { Kind: "textField", IsEnabled: true, FocusRequested: true }
            && next.Inputs.AnswerShouldFocus
            && mounted.State is { Phase: NativePhase.Ready, Mode: "Text", Sentence: null,
                TurnId: not null }
            && next.State is { Phase: NativePhase.Feedback, Mode: "Text", Sentence: null,
                RequiresCorrection: true }
            && mounted.State.TurnId == next.State.TurnId
            && mounted.State.Overlay == next.State.Overlay
            && mounted.State.CurrentTurn == next.State.CurrentTurn
            && mounted.State.TurnsInRound == next.State.TurnsInRound
            && mounted.State.CorrectCount == next.State.CorrectCount
            && ReferenceEquals(mounted.Style, next.Style)
            && mounted.ViewportWidth.Equals(next.ViewportWidth)
            && mounted.DynamicType == next.DynamicType
            && string.Equals(mounted.Culture, next.Culture, StringComparison.Ordinal);
    }
}
