using System.Collections.Immutable;
using System.Globalization;
using Microsoft.SwiftUI;
using SentenceStudio.Contracts.Plans;
using SentenceStudio.Native.iOS.Platform;
using SentenceStudio.Services.Progress;
using Views = Microsoft.SwiftUI.SwiftUI;

using SentenceStudio.Native.iOS.Styling;

namespace SentenceStudio.Native.iOS.Features.Quiz;

internal static class QuizSummaryView
{
    /// <summary>
    /// At the system's accessibility text sizes, the text-scaled width from which Continue and
    /// Done share one row.
    /// </summary>
    private const double SideBySideActionsWidth = 568;

    /// <summary>
    /// Adds the summary to <paramref name="items"/> and returns the footer that holds
    /// Continue and Done, or null when there is none. On the summary of a round that left no
    /// word the footer holds <paramref name="freshWords"/> (when given) and Done.
    /// </summary>
    internal static SwiftView? Add(
        List<SwiftView> items, NativeQuizState state, bool canRetry,
        SourceUiStyle style, Func<string, string> text,
        Action continueRound, Action done, Action retry, Action? freshWords = null)
    {
        items.Add(Views.HStack(
                Views.Image("book.closed"),
                style.Text(Views.Text(text(NativeText.QuizSummary)),
                        SourceTextRole.Title1, sourceHeading: true)
                    .WithAccessibilityIdentifier("native.quiz.summary.title"))
            .WithFlexibleWidth(500, SwiftHorizontalAlignment.Center));
        var summary = new List<SwiftView>
        {
            // Issue 235: a quiz that opens with every word Known has nothing to count, so it
            // says why (the source's toast) instead of four zeros.
            state.AllWordsKnown
                ? style.Text(Views.Text(text(NativeText.QuizAllKnown)), SourceTextRole.Body1)
                    .WithAccessibilityIdentifier("native.quiz.summary.all-known")
                : Views.HStack(
                    Statistic(state.CorrectCount, text(NativeText.QuizCorrect),
                        "correct", style, success: true),
                    Statistic(state.TotalTurns, text("VocabQuiz_Total"),
                        "total", style),
                    Statistic(state.WordsMastered, text("VocabQuiz_Mastered"),
                        "mastered", style, success: true),
                    Statistic(state.RoundsCompleted, text("VocabQuiz_Rounds"),
                        "rounds", style)),
        };
        // Issue 432: the round left no word to ask. The summary says so, and Continue (which
        // could only finish the quiz) is not offered. Nothing is saved as complete until Done
        // or the fresh-words action, so the words do not say that it is (and still hold when
        // that save fails and this summary returns with the error).
        if (state.NoWordsLeft)
            summary.Add(style.Text(Views.Text(text(NativeText.QuizNoWordsLeft)), SourceTextRole.Body1)
                .WithAccessibilityIdentifier("native.quiz.summary.no-words-left"));
        var results = state.Results.IsDefault ? [] : state.Results;
        for (var index = 0; index < results.Length; index++)
        {
            var result = results[index];
            var id = $"{NativeAccess.QuizSummaryResult}.{index}";
            // Issue 245: a word the learner marked Known is not a wrong answer.
            var positive = result.MarkedKnown || result.WasCorrect;
            var status = result.MarkedKnown ? "Vocabulary_Known"
                : result.WasCorrect
                    ? result.ReadyToRotateOut
                        ? "VocabQuiz_Mastered" : NativeText.QuizCorrect
                    : NativeText.QuizIncorrect;
            var icon = Views.Image(result.MarkedKnown ? "checkmark.seal"
                    : result.WasCorrect
                        ? result.ReadyToRotateOut
                            ? "checkmark.circle.fill" : "checkmark.circle"
                        : "xmark.circle")
                .WithForegroundColor(
                    positive
                        ? style.Appearance.Success.Light
                        : style.Appearance.Danger.Light,
                    positive
                        ? style.Appearance.Success.Dark
                        : style.Appearance.Danger.Dark)
                .WithAccessibilityLabel(text(status))
                .WithAccessibilityIdentifier($"{id}.status");
            // Issue 328: the terms are drawn without the white space they were stored with
            // (a line break after one made its row a line taller), as the question draws them.
            summary.Add(Views.HStack(
                icon,
                style.Text(Views.Text(result.TargetLanguageTerm.Trim()),
                        SourceTextRole.Body1Bold, SourceTextTone.Primary)
                    .WithAccessibilityIdentifier($"{id}.word"),
                style.Text(Views.Text("→"), SourceTextRole.Body1,
                    SourceTextTone.Secondary),
                style.Text(Views.Text(result.NativeLanguageTerm.Trim()),
                        SourceTextRole.Body1)
                    .WithAccessibilityIdentifier($"{id}.meaning"))
                .WithPadding(4, 0, 4, 0)
                .WithAccessibilityIdentifier(id));
        }
        var summaryCard = Views.VStack(summary.ToArray())
            .WithPadding(SourceUiLayout.LargeCardInset);
        summaryCard.Spacing = SourceUiLayout.ItemGap;
        items.Add(style.Card(summaryCard, maxWidth: 500)
            .WithAccessibilityIdentifier(NativeAccess.QuizSummary));
        if (state.Phase == NativePhase.Summary)
        {
            // Issue 225: Continue and Done stay on screen below the
            // scrolling results, so a landscape phone reaches them without scrolling.
            var actions = new List<SwiftView>();
            if (state.TotalTurns > 0 && !state.NoWordsLeft)
                actions.Add(style.PrimaryButton(
                        text("VocabQuiz_ContinueQuiz"), continueRound)
                    .WithAccessibilityIdentifier("native.quiz.continue"));
            // Issue 432 (Captain): with no word left, the offer is fresh words or the way out.
            if (state.NoWordsLeft && freshWords is not null)
                actions.Add(style.PrimaryButton(
                        text(NativeText.QuizFreshWords), freshWords)
                    .WithAccessibilityIdentifier("native.quiz.fresh-words"));
            actions.Add(style.SecondaryButton(
                    text(NativeText.Done), done)
                .WithAccessibilityIdentifier("native.quiz.done"));
            // Issue 701 (Captain): side by side. Only at the system's accessibility text sizes
            // does the width decide, so neither label wraps on a phone (issue 467). The page is
            // not rebuilt when a window only widens, so the ordinary sizes do not ask the width.
            var sideBySide = style.DynamicType < SwiftDynamicTypeSize.Accessibility1
                || NativeAdaptiveLayout.EffectiveWidth(
                    style.ViewportWidth, style.TextScale) >= SideBySideActionsWidth;
            // Issue 467: a column sets its children at its leading edge, so stacked, Done stood
            // under the left end of the wider button. Each stacked button is centered in a row
            // of its own, as the source centers both (VocabQuiz.razor: align-items-center) and
            // as Next is on the feedback page.
            var row = (sideBySide ? Views.HStack(actions.ToArray())
                    : Views.VStack(actions.ConvertAll(action => Views.HStack(action)
                        .WithFlexibleWidth(alignment: SwiftHorizontalAlignment.Center)).ToArray()))
                .WithFlexibleWidth(alignment: SwiftHorizontalAlignment.Center);
            row.Spacing = SourceUiLayout.ItemGap;
            return Views.VStack(
                    Views.Divider().WithAccessibilityIdentifier(
                        "native.quiz.summary.footer.divider"),
                    // DockedBar sets its content's width leading; the row inside stays centered.
                    style.DockedBar(Views.VStack(row)))
                // Issue 701: painted as a whole, as the question's footer is, so the results
                // scrolling under it do not show between the divider and the buttons.
                .WithBackgroundColor(style.Appearance.BodyBackground.Light,
                    style.Appearance.BodyBackground.Dark)
                .WithAccessibilityIdentifier("native.quiz.summary.footer");
        }
        if (canRetry)
            items.Add(Views.Button(text(NativeText.Retry), retry)
                .WithAccessibilityIdentifier("native.quiz.retry"));
        return null;
    }

    private static SwiftView Statistic(
        int count, string label, string name, SourceUiStyle style,
        bool success = false) =>
        Views.VStack(
            style.Text(Views.Text(count.ToString(CultureInfo.CurrentCulture)),
                    SourceTextRole.Title2,
                    success ? SourceTextTone.Success : SourceTextTone.Body)
                .WithAccessibilityIdentifier($"native.quiz.summary.stat.{name}.value"),
            style.Text(Views.Text(label), SourceTextRole.Small,
                    SourceTextTone.Secondary)
                .WithAccessibilityIdentifier($"native.quiz.summary.stat.{name}.label"));

}
