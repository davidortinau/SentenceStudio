using Microsoft.SwiftUI;

using SentenceStudio.Native.iOS.Styling;

namespace SentenceStudio.Native.iOS.Features.Quiz;

/// <summary>
/// What a quiz page is drawn from. The scene keeps it for the mounted page (issue 431): a new
/// page is a new answer field, so mounting one while the learner is typing takes the field
/// away and gives its focus to the new one, and the keyboard closes and opens again. An update
/// that would draw the same page (the prompt's autoplay ending, a publish from elsewhere in
/// the app) leaves the mounted page alone instead.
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
    /// True when the learner is in the mounted page's text input and <paramref name="next"/>
    /// would draw that same page with the input still focused. The input is the answer field
    /// of a question or, in a sentence turn, the sentence editor (issue 444): a new page is a
    /// new editor too, and that one never asks for the keyboard. What the mounted page tracks
    /// itself is read from it and not from what it was built with: the typed answer or
    /// sentences, the input's focus, and the footer that leaves while the keyboard is up
    /// (<see cref="QuizKeyboardFooter"/>). Two things in the state draw nothing on this head
    /// and so are no change: the autoplay having been asked for, which ends when the prompt
    /// was heard, and the session's elapsed time, which every state the presenter sets carries
    /// anew. Anything else (another turn, a graded answer, a busy action, the keyboard going
    /// to Sam, a theme or a size) is a new page.
    /// </summary>
    internal static bool KeepsMounted(
        QuizPageSource? mounted, QuizPageSource next, SwiftView? mountedInput)
    {
        ArgumentNullException.ThrowIfNull(next);
        if (mounted is null
            || mountedInput is not { Kind: "textField" or "textEditor", IsEnabled: true }
            || !mountedInput.FocusRequested || !next.Inputs.AnswerShouldFocus)
            return false;
        // The page that holds the editor is a sentence turn's, and the next must be one too.
        var sentence = mountedInput.Kind == "textEditor";
        if (sentence != (mounted.State.Sentence is not null)
            || !string.Equals(mountedInput.Text,
                sentence ? next.Inputs.SentenceInput : next.Inputs.Answer,
                StringComparison.Ordinal))
            return false;
        var drawn = mounted.State with { Elapsed = next.State.Elapsed };
        return ReferenceEquals(mounted.Style, next.Style)
            && mounted.ViewportWidth.Equals(next.ViewportWidth)
            && mounted.DynamicType == next.DynamicType
            && string.Equals(mounted.Culture, next.Culture, StringComparison.Ordinal)
            && (drawn == next.State || drawn with { AutoPlayPending = false } == next.State)
            && mounted.Inputs with
            {
                Answer = sentence ? mounted.Inputs.Answer : next.Inputs.Answer,
                SentenceInput = sentence
                    ? next.Inputs.SentenceInput : mounted.Inputs.SentenceInput,
                AnswerShouldFocus = true,
                KeyboardVisible = next.Inputs.KeyboardVisible,
            } == next.Inputs;
    }

    /// <summary>
    /// Issue 466: what the mounted page is drawn from once the system's text size has changed
    /// under a learner who is in a sentence turn's editor, or null when the page is to be
    /// drawn again at the new size. A question's page is drawn again: its Submit and Next
    /// choose their padding by the size when they are built, and the new answer field asks
    /// for the focus. A sentence turn's page has nothing that is chosen by the size when it is
    /// built (its text follows where it is), and a new page there is a new editor that never
    /// asks for the keyboard (issue 444): drawn again, the learner typing sentences would
    /// lose the keyboard. So that page stays, with the editor, its draft and its focus, and
    /// its source takes the new size, so that the next update that draws the same page keeps
    /// it too (<see cref="KeepsMounted"/>). An editor nobody is in (the keyboard put away, or
    /// given to Sam) or one that takes no typing has no focus to keep and is drawn again.
    /// </summary>
    internal static QuizPageSource? KeptThroughSystemTextSize(
        QuizPageSource? mounted, SwiftView? mountedInput, SwiftDynamicTypeSize dynamicType) =>
        mounted is { State.Sentence: not null }
            && mountedInput is { Kind: "textEditor", IsEnabled: true, FocusRequested: true }
                ? mounted with { DynamicType = dynamicType }
                : null;
}
