using Microsoft.SwiftUI.Elements;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Services.DailyReview;

namespace SentenceStudio.Native.iOS.Views.Activities;

/// <summary>
/// The steps whose answer is typed, a word or a sentence: what is asked on one side, the answer large
/// on the other. A missed word stands over the right one, and the right one is typed under them. Each
/// group is spread over the room it has above the keyboard.
/// </summary>
internal sealed partial class DailyReviewComponent
{
    private Element TypedLayout(NativeDailyReviewState state, DailyReviewStep step, AppStyle style)
    {
        var two = _screen.TwoPanes(style);
        var buttons = Buttons(state, step, _text.Feedback(step, state.Answer), style);
        // One column over the keyboard: the rows, the line, the reason and Check all have to stay in view,
        // and a sentence needs the lines once it is begun.
        var tight = _screen.IsShort(style) && (state.Answer.MustRetype || step.Kind == DailyReviewStepKind.Sentence && state.Types && state.Answer.Draft.Length > 0
            || ActivityScreen.Stacks(style) && state.Types);
        List<Element> top = [Progress(state, style, bare: tight)];
        top.InsertRange(0, Notices(state, style));
        var asked = Asked(state, step, two, tight, style);
        var explained = Explained(state, step, two, tight, style);
        var wanted = two ? 84 : style.ViewportWidth >= NativeAdaptiveLayout.ActivityColumnWidth ? 104 : 58;
        return _screen.Practice(top, asked, Answered(state, step, two, wanted, style), explained, buttons, style);
    }

    // ---- What is asked ------------------------------------------------------------------------

    private List<Element> Asked(NativeDailyReviewState state, DailyReviewStep step, bool two, bool tight, AppStyle style)
    {
        var form = step.Kind is DailyReviewStepKind.TypeForm or DailyReviewStepKind.Sentence;
        var asked = form ? step.Word : step.Prompt;
        // As large as its longest word allows, and smaller in one column, where the answer is under it.
        var longest = asked.Split(' ').Max(word => word.Length);
        double size = tight ? 22 : two ? form ? 48 : longest > 9 || asked.Length > 24 ? 36 : 56 : asked.Length > 24 ? 24 : 34;
        // Short of room, the question is one line: the word and its ending, or the meaning alone.
        List<Element> lines =
        [
            style.Sized(NativeDailyReviewAccess.Prompt, asked, size * style.TextScale, 700, speechLanguage: form ? Speech : string.Empty),
            style.Sized(NativeDailyReviewAccess.Instruction, step.Kind == DailyReviewStepKind.TypeForm ? _text.Format("DailyReview_WithEnding", step.Ending ?? string.Empty) : _text.Instruction(step, LanguageName),
                (two ? 22 : 18) * style.TextScale),
        ];
        var sentence = step.Kind == DailyReviewStepKind.Sentence;
        if (tight && (!form || sentence))
            lines.RemoveAt(1);
        if ((!tight || sentence) && form && (sentence ? step.Meaning : _text.Hint(step)) is { Length: > 0 } hint)
            lines.Add(style.Sized(NativeDailyReviewAccess.Hint, hint, LabelSize * style.TextScale, color: AppColors.Secondary));
        Element text = tight && !ActivityScreen.Stacks(style) ? new HStack(NativeDailyReviewAccess.Prompt + ".lines") { Spacing = 8, Children = [.. lines] }
            : new VStack(NativeDailyReviewAccess.Prompt + ".lines") { Spacing = 4, Alignment = HorizontalAlignment.Leading, Children = [.. lines] };
        if (state.Audible is not { } audible)
            return [text];
        return [new HStack(NativeDailyReviewAccess.Prompt + ".row")
        {
            Spacing = LayoutMetrics.ItemGap,
            Children = [text.Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading), AnswerParts.Circle(NativeDailyReviewAccess.Hear, state.Sound switch
            {
                NativeDailyReviewSound.Example => "stop.fill", NativeDailyReviewSound.Loading => "ellipsis", _ => "speaker.wave.2.fill",
            }, _text.Format("DailyReview_Hear", audible), () => Fire(_presenter.HearAsync))],
        }];
    }

    /// <summary>What the learner can take from the answer: where it differs, the rule when that is the reason, or that it is right.</summary>
    private List<Element> Explained(NativeDailyReviewState state, DailyReviewStep step, bool two, bool tight, AppStyle style)
    {
        var size = (two ? 20 : 18) * style.TextScale;
        if (step.Kind == DailyReviewStepKind.Sentence)
            return SentenceFeedback(state, step, size, style);
        if (!state.IsAnswered)
            return step.Kind == DailyReviewStepKind.Recall && _text.Hint(step) is { Length: > 0 } hint
                ? [style.Sized(NativeDailyReviewAccess.Hint, hint, LabelSize * style.TextScale, color: AppColors.Secondary)] : [];
        var lines = new List<Element>();
        if (state.Answer.Verdict == DailyReviewVerdict.Right)
        {
            var feedback = _text.Feedback(step, state.Answer)!;
            lines.Add(new HStack(NativeDailyReviewAccess.Feedback + ".right")
            {
                Spacing = 6,
                Children =
                [
                    AppStyle.Glyph(NativeDailyReviewAccess.Feedback + ".mark", "checkmark.circle.fill", AppColors.Success, size: size),
                    style.Sized(NativeDailyReviewAccess.Feedback + ".title", feedback.Title, size * 1.2, 600, AppColors.Success),
                ],
            });
            if (feedback.Body is { Length: > 0 } body)
                lines.Add(style.Sized(NativeDailyReviewAccess.Feedback + ".body", body, size));
            return lines;
        }
        var compared = DailyReviewText.Compare(step, state.Answer);
        var why = _text.Reason(step, compared);
        // Short of room the rule goes before what the marked squares show already.
        if (_text.Difference(compared) is { } difference && (!tight || why is null))
            lines.Add(style.Sized(NativeDailyReviewAccess.Feedback + ".title", difference, size, 600));
        if (why is { } reason)
            lines.Add(style.Sized(NativeDailyReviewAccess.Feedback + ".body", reason, size));
        return lines;
    }

    private List<Element> SentenceFeedback(NativeDailyReviewState state, DailyReviewStep step, double size, AppStyle style)
    {
        if (state.NotInThere)
            return [Panel(_text.Format("DailyReview_NotInThere", step.Word), _text["DailyReview_NotInThereBody"], NativeMessageKind.Warning, style)];
        if (_text.Feedback(step, state.Answer) is not { } feedback)
            return [];
        bool? isRight = state.Answer.Verdict switch { DailyReviewVerdict.Right => true, DailyReviewVerdict.Wrong => false, _ => null };
        return Parts(style).Verdict(NativeDailyReviewAccess.Feedback, isRight, feedback.Title, feedback.Body, size);
    }

    // ---- The answer ---------------------------------------------------------------------------

    private List<Element> Answered(NativeDailyReviewState state, DailyReviewStep step, bool two, double wanted, AppStyle style)
    {
        const string id = NativeDailyReviewAccess.Input;
        var width = _screen.AnswerWidth(style);
        var answer = state.Answer;
        var parts = Parts(style);
        if (step.Kind == DailyReviewStepKind.Sentence)
        {
            var size = two ? 40 : 30;
            var points = size * Math.Min(style.TextScale, NativeAdaptiveLayout.ActivitySideBySideMaxTextScale);
            if (DailyReviewText.Corrected(step, answer) is { } corrected)
                return parts.Corrected(id, answer.Input, answer.Model!, corrected, points, width);
            return state.Types ? [Line(size, width)]
                : parts.Sentence(id, answer.Input, answer.Verdict == DailyReviewVerdict.Wrong ? answer.Model : null, points);
        }
        return answer.Verdict switch
        {
            DailyReviewVerdict.None => [Line(56, width)],
            DailyReviewVerdict.Right => [parts.Right(id, answer.Input, wanted * 1.4, width)],
            _ => parts.Missed(id, new(answer.Input, DailyReviewText.Nearest(step, answer.Input), DailyReviewText.Compare(step, answer)), wanted, width,
                _screen.AnswerHeight(style), two, answer.MustRetype ? Line : null),
        };

        Element Line(double size, double width) => _line.Draw(_text.Format(step.Kind == DailyReviewStepKind.Sentence ? "DailyReview_YourSentence" : "DailyReview_YourAnswer", LanguageName),
            Speech, wraps: step.Kind == DailyReviewStepKind.Sentence, enabled: !state.IsGrading, size, width, style);
    }

    /// <summary>Takes what was typed. True when a message about the last text has to go.</summary>
    private bool Typed(string text)
    {
        var sentBack = _state.NotInThere;
        _presenter.SetDraft(text);
        _state = _presenter.State;
        return sentBack;
    }

    /// <summary>The comparison for VoiceOver, which reads it once when the answer is marked.</summary>
    private string? SpokenComparison(DailyReviewStep step, DailyReviewAnswerState answer)
    {
        if (DailyReviewText.Compare(step, answer) is not { } compared)
            return null;
        string?[] parts = [_text.Format("DailyReview_YouWroteSpoken", answer.Input), _text.Format("DailyReview_CorrectAnswerSpoken", DailyReviewText.Nearest(step, answer.Input)),
            _text.Difference(compared), _text.Reason(step, compared)];
        return string.Join(" ", parts.Where(part => part is not null));
    }
}
