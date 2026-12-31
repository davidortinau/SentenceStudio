using Microsoft.SwiftUI.Elements;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Shared.Services;

namespace SentenceStudio.Native.iOS.Views.Activities;

/// <summary>"Use it in a sentence": one line to write on, then the sentence put right. Several sentences are told apart by how they end.</summary>
internal sealed partial class QuizComponent
{
    private static bool IsGraded(NativeQuizState state) =>
        !state.SentenceResults.IsDefaultOrEmpty && !state.SentenceResults.All(result => result.GradeUnavailable);

    private Element SentenceLayout(NativeQuizState state, NativeQuizSentencePrompt sentence, AppStyle style)
    {
        const string id = "native.quiz.sentence";
        var two = _screen.TwoPanes(style);
        var word = sentence.TargetLanguageTerm.Trim();
        var width = _screen.AnswerWidth(style);
        var points = (two ? 38 : 28) * Math.Min(style.TextScale, NativeAdaptiveLayout.ActivitySideBySideMaxTextScale);
        var parts = Parts(style);
        var submitting = state.IsSentenceSubmitting || controller.IsBusy;
        var tight = _screen.IsShort(style) && controller.SentenceInput.Length > 0;
        List<Element> top = [.. Notices(state, style), Progress(state, tight, style)];
        Element target = parts.Word(id + ".target-term", word, two ? 64 : tight ? 48 : 54, _screen.SubjectWidth(style), SquareTone.Plain, word);
        Element retry = Primary(id + ".retry", Text(NativeText.Retry), controller.RetryQuiz, style);

        if (!IsGraded(state))
        {
            if (!tight)
                top.Add(style.Sized(id + ".title", _text["VocabQuiz_UseTitle"], (two ? 26 : 21) * style.TextScale, 600));
            List<Element> about = [target];
            if (!tight)
                about.Add(parts.Small(id + ".any-form", _text["VocabQuiz_AnyForm"]));
            List<Element> explained = state.SentenceResults.IsDefaultOrEmpty ? []
                : parts.Verdict(id + ".ungraded", null, _text["DailyReview_NotGraded"], Text(NativeText.SentenceGradeUnavailable), (two ? 20 : 18) * style.TextScale);
            List<Element> answer =
            [
                parts.Small(id + ".label", _text.Answers.Format("DailyReview_YourSentence", LanguageName)),
                _sentence.Draw(_text.Answers.Format("DailyReview_YourSentence", LanguageName), Speech, wraps: true, enabled: !state.IsSentenceSubmitting, two ? 38 : 28, width, style),
            ];
            if (CanRetry(state))
                return _screen.Practice(top, about, answer, explained, [retry], style);
            var cancel = style.Button(id + ".cancel", Text("Common_Cancel"), controller.CancelSentence, AppButtonRole.Secondary, !state.IsSentenceSubmitting, fullWidth: true);
            Element check = submitting ? ActivityParts.BusyButton(id + ".grade", _text["DailyReview_Grading"], style)
                : Primary(id + ".grade", Text(state.SentenceGradeButtonIsRetry ? NativeText.Retry : "DailyReview_Check"), controller.SubmitSentence, style, !string.IsNullOrWhiteSpace(controller.SentenceInput));
            return _screen.Practice(top, about, answer, explained, [_screen.Pair(style, cancel, check)], style);
        }

        var said = state.SentenceResults.Select(result => _text.Sentence(result, word)).ToArray();
        var one = said.Length == 1 ? said[0] : null;
        var size = (two ? 20 : 18) * style.TextScale;
        var title = one?.Title ?? _text.Answers.Format("NativeVocabQuiz_SentenceResults", state.SentenceSuccessCount, said.Length, word);
        top.AddRange(parts.Verdict(id + ".result", one is null ? state.SentenceSuccessCount > 0 : one.IsRight, title, one?.Counts, (two ? 24 : 21) * style.TextScale));
        var rows = new List<Element>();
        for (var i = 0; i < said.Length; i++)
        {
            var row = $"{id}.result.{i}";
            if (i > 0)
                rows.Add(new Divider(row + ".divider"));
            if (one is null)
                rows.AddRange(parts.Verdict(row + ".verdict", said[i].IsRight, said[i].Title, said[i].Why, LabelSize * style.TextScale));
            rows.AddRange(Written(row, state.SentenceResults[i].Sentence, said[i], points, width, style));
        }
        List<Element> why = [];
        if (one?.Why is { Length: > 0 } reason)
            why.Add(style.Sized(id + ".result.usage", reason, size));
        if (one?.Scores is { } scores)
            why.Add(parts.Small(id + ".result.scores", scores));
        if (two)
            why.Add(target);
        return _screen.Practice(top, [], rows, why, CanRetry(state) ? [retry]
            : [Primary(id + ".continue", _text["VocabQuiz_BackToQuiz"], controller.ContinueAfterSentence, style, announcement: $"{title}. {one?.Counts} {one?.Why}")], style);
    }

    /// <summary>The sentence over the corrected one; without a correction, over a sentence to learn from.</summary>
    private List<Element> Written(string id, string wrote, VocabQuizSentenceText said, double points, double width, AppStyle style)
    {
        var parts = Parts(style);
        var correction = said.Correction;
        if (correction is { NeedsChange: true, Compared: { } compared, Corrected: { } corrected })
            return parts.Corrected(id, wrote, corrected, compared, points, width);
        List<Element> lines = [parts.Small(id + ".wrote", _text["DailyReview_YouWrote"]), style.Sized(id + ".sentence", wrote, points, 600, speechLanguage: Speech)];
        var (caption, other) = correction.Suggested is { } suggested ? (Text("Common_Suggested").TrimEnd(':'), suggested) : (_text["VocabQuiz_AnotherWay"], correction.AnotherWay);
        if (other is not null)
            lines.AddRange([new Divider(id + ".line"), parts.Small(id + ".other", caption), style.Sized(id + ".suggested", other, points * 0.8, 600, speechLanguage: Speech)]);
        return lines;
    }
}
