using Microsoft.SwiftUI;
using SentenceStudio.Contracts.Theme;
using SentenceStudio.Native;
using SentenceStudio.Native.iOS.Features.Quiz;
using SentenceStudio.Native.iOS.Styling;
using Block = (double Left, double Top, double Right, double Bottom, double Width, double Height);

// Issue 701: the quiz summary's footer, as QuizSummaryView.Add returns it after a played round.
// At the system's ordinary text sizes Continue quiz and Done sit side by side, at any width and
// app text size (the Captain's screenshots: an iPad window at the app's larger text, stacked).
// The footer is painted from its divider to its buttons, so the results scrolling under it do
// not show between the two. The system's accessibility sizes are issue 467's case.
static class Issue701QuizSummaryCases
{
    public static (string Name, Action Test)[] Cases(
        Func<SwiftView, double, double, List<Block>> paintedAlone) =>
    [
        ("Quiz summary: at the system's ordinary text sizes Continue quiz and Done are side by side, on a phone and an iPad, at the app's default and largest text, in English and Korean (issue 701)", () =>
        {
            var wrong = new List<string>();
            foreach (var language in new[] { "en", "ko" })
            foreach (var scale in new[] { AppearanceSelection.DefaultFontScale, AppearanceSelection.MaxFontScale })
            foreach (var size in new[] { SwiftDynamicTypeSize.Large, SwiftDynamicTypeSize.XXXLarge })
            foreach (var screen in new[] { 375d, 402d, 700d, 1024d })
            {
                var at = $"{language}, text size {scale:0.##}, {size}, a {screen}-point screen";
                var width = screen - 2 * SourceUiLayout.PageGutter(screen);
                InFooter(language, scale, size, screen, footer =>
                {
                    var row = Holder(footer, "native.quiz.continue", "native.quiz.done");
                    if (row is null)
                        throw new Exception($"{at}: the footer does not hold native.quiz.continue and native.quiz.done.");
                    if (row.Kind != "hstack")
                    {
                        wrong.Add($"{at}: the two are built as a {row.Kind}, not a row");
                        return;
                    }
                    var drawn = paintedAlone(row.WithDynamicTypeSize(size), width, 1200);
                    if (drawn.Count != 1)
                        wrong.Add($"{at}: the row is painted as {drawn.Count} blocks, one under the other");
                });
            }
            if (wrong.Count > 0)
                throw new Exception($"{wrong.Count} drawings are wrong: {string.Join("; ", wrong)}.");
        }),
        ("Quiz summary: the footer is painted from its divider to its buttons, with no gap the results show through (issue 701)", () =>
        {
            foreach (var screen in new[] { 402d, 1024d })
                InFooter("en", AppearanceSelection.DefaultFontScale, SwiftDynamicTypeSize.Large, screen, footer =>
                {
                    var drawn = paintedAlone(footer, screen, 400);
                    if (drawn.Count != 1)
                        throw new Exception($"On a {screen}-point screen the footer is painted as {drawn.Count} blocks ({string.Join(", ", drawn.Select(block => $"{block.Top:0.#} to {block.Bottom:0.#}"))}): a strip between them is unpainted, so the scrolling results show there.");
                });
        }),
    ];

    // A view is drawn once: every drawing builds the footer again.
    static void InFooter(string language, double scale, SwiftDynamicTypeSize size, double screen, Action<SwiftView> draw)
    {
        var culture = System.Globalization.CultureInfo.GetCultureInfo(language);
        string Words(string key) => SentenceStudio.LocalizationManager.Instance.GetString(key, culture);
        if ((language == "ko") != Words("VocabQuiz_ContinueQuiz").Any(letter => letter >= '가'))
            throw new Exception($"The app's {language} strings were not read.");
        var look = new SourceUiStyle(SourceUiAppearance.FromSelection(
            AppearanceSelection.Default.WithFontScale(scale)), screen) { DynamicType = size };
        var items = new List<SwiftView>();
        var state = new NativeQuizState(NativePhase.Summary, NativeDestination.VocabularyQuiz,
            TotalTurns: 9, CorrectCount: 9, RoundsCompleted: 1);
        using var footer = QuizSummaryView.Add(items, state, false, look, Words,
                () => { }, () => { }, () => { })
            ?? throw new Exception("The summary has no footer.");
        try
        {
            draw(footer);
        }
        finally
        {
            foreach (var item in items)
                item.Dispose();
        }
    }

    static SwiftView? Holder(SwiftView node, string first, string second) =>
        Find(node, first) is null || Find(node, second) is null ? null
            : node.Children.Select(child => Holder(child, first, second)).FirstOrDefault(found => found is not null) ?? node;

    static SwiftView? Find(SwiftView node, string id) =>
        node.AccessibilityIdentifier == id ? node
            : node.Children.Select(child => Find(child, id)).FirstOrDefault(found => found is not null);
}
