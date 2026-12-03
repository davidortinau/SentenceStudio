using Microsoft.SwiftUI;
using SentenceStudio.Contracts.Theme;
using SentenceStudio.Native;
using SentenceStudio.Native.iOS.Features.Quiz;
using SentenceStudio.Native.iOS.Styling;
using Block = (double Left, double Top, double Right, double Bottom, double Width, double Height);

// Issue 467: the two neighbours of the quiz's correction row that the issue 365 case did not
// draw at the system's accessibility text sizes. Next on the feedback page is built by the
// same SourceUiStyle.QuizPrimaryButton as Submit, and the summary's actions (Continue quiz or
// Start a new round with fresh words, and Done) go side by side by a rule on the width and the
// text scale (QuizSummaryView.SideBySideActionsWidth), not by a measure.
//
// Both are taken from what the app builds (QuizFeedbackView.Add, QuizSummaryView.Add) and
// drawn in a real SwiftUI host in the way of the issue 365 case: the style is told the size,
// as the scene tells it on a phone (ApplicationScene.ViewportChanged), and the drawing is made
// at that size (WithDynamicTypeSize: on this macOS host the bridge multiplies the text by
// Apple's Body size over 17, which is what the app's fonts get on iOS). It is a drawing, not a
// phone. ISSUE_467_DRAWN prints every drawing.
static class Issue467QuizButtonCases
{
    static readonly SwiftDynamicTypeSize[] Sizes =
        [SwiftDynamicTypeSize.Accessibility1, SwiftDynamicTypeSize.Accessibility3, SwiftDynamicTypeSize.Accessibility5];

    static readonly double[] Scales = [AppearanceSelection.DefaultFontScale, AppearanceSelection.MaxFontScale];

    public static (string Name, Action Test)[] Cases(
        Func<SwiftView, double, double, List<Block>> paintedAlone) =>
    [
        // Next has 48 points beside its label at the ordinary sizes. Its width less that
        // padding, drawn through a style that is not told the size, is what the label itself
        // needs. Held: at these sizes Next keeps an ordinary button's padding (16 points on a
        // phone), its label is on one line wherever it fits the row with that padding, and the
        // button is centered in the row. The row's width: 330 and 402 points, and the row of a
        // 375-point and of a 402-point phone (the screen less the quiz page's 16 points each
        // side).
        ("Quiz feedback: at the system's accessibility text sizes Next keeps an ordinary button's padding and its label on one line on a phone, in English and Korean (issue 467)", () =>
        {
            const double room = 1600, ownPadding = 48;
            var print = Environment.GetEnvironmentVariable("ISSUE_467_DRAWN") is not null;
            var wrong = new List<string>();
            var (drawings, widest, wouldNotFit) = (0, 0d, 0);
            foreach (var language in new[] { "en", "ko" })
            foreach (var scale in Scales)
            foreach (var size in Sizes)
            foreach (var (page, width) in new[] { (330d, 330d), (402d, 402d), (375d, 343d), (402d, 370d) })
            {
                var words = Words(language, NativeText.QuizNext);
                var padding = SourceUiAppearance.BootstrapCustomButtonHorizontalPadding(page);
                (double Width, double Height, double Center, int Blocks) Next(bool toldTheSize, double offered, double height)
                {
                    var items = new List<SwiftView>();
                    QuizFeedbackView.Add(items, new NativeQuizState(NativePhase.Feedback, NativeDestination.VocabularyQuiz),
                        Look(scale, page, toldTheSize ? size : SwiftDynamicTypeSize.Large), words, () => { }, () => { });
                    using var row = items.Single();
                    if (Find(row, "native.quiz.next") is null)
                        throw new Exception("The feedback page's one item is no longer the row that holds native.quiz.next.");
                    return Box(paintedAlone(row.WithDynamicTypeSize(size), offered, height));
                }
                var label = Next(false, room, 600).Width - 2 * ownPadding;
                var own = Next(true, room, 600);
                var here = Next(true, width, 1400);
                var at = $"{language}, text size {scale:0.##}, {size}, {width} points{(page == width ? "" : $" on a {page}-point screen")}";
                var drawn = $"\"{words(NativeText.QuizNext)}\" needs {label:0.#} for its label and is {own.Width:0.#} by {own.Height:0.#} by itself; here it is {here.Width:0.#} by {here.Height:0.#} in {here.Blocks} block(s), centered at {here.Center:0.#}";
                var fits = label + 2 * padding <= width;
                var wraps = here.Height - own.Height > 2;
                if (print)
                    Console.WriteLine($"     Next, {at}: {(wraps ? "wraps" : "on one line")}; {drawn}");
                drawings++;
                widest = Math.Max(widest, own.Width);
                if (label + 2 * ownPadding > width)
                    wouldNotFit++;
                if (own.Blocks != 1 || here.Blocks != 1)
                    wrong.Add($"{at}: Next is not painted as one block ({drawn})");
                else if (Math.Abs(own.Width - (label + 2 * padding)) > 2)
                    wrong.Add($"{at}: Next keeps {(own.Width - label) / 2:0.#} points beside its label, not an ordinary button's {padding} ({drawn})");
                else if (fits && wraps)
                    wrong.Add($"{at}: Next's label fits the width with {padding} points each side and is wrapped ({drawn})");
                else if (fits && Math.Abs(here.Center - width / 2) > 2)
                    wrong.Add($"{at}: Next is off the center of its row ({drawn})");
                else if (!fits)
                    wrong.Add($"{at}: Next's label does not fit the width even with {padding} points each side; this case does not cover that ({drawn})");
            }
            Console.WriteLine($"     Next: {drawings} drawings; the button is at most {widest:0.#} points wide by itself; with 48 points beside the label it would be wider than its row in {wouldNotFit} of them.");
            if (wrong.Count > 0)
                throw new Exception($"{wrong.Count} drawings are wrong: {string.Join("; ", wrong)}.");
        }),
        // The summary's footer, as QuizSummaryView.Add returns it for a played round (Continue
        // quiz and Done) and for a round that left no word (fresh words and Done). Its row of
        // buttons is drawn at the width it has in the docked bar (the screen less the page
        // gutter each side), and each button by itself, with room and at that width. Held: the
        // row is either the two side by side, as high as one line, or one under the other, each
        // as high as it is by itself at that width; a button that fits the width by itself
        // keeps its label on one line; a stacked button is centered, as the web page centers both
        // (VocabQuiz.razor: align-items-center). The screens: a 375-point
        // and a 402-point phone, a phone turned (874), and an iPad at 1024 and 1366, where the
        // rule puts the two side by side at some of these sizes.
        ("Quiz summary: at the system's accessibility text sizes no button's label wraps where it fits the width by itself, and the two are side by side on one line or one under the other, in English and Korean (issue 467)", () =>
        {
            const double room = 2400;
            var print = Environment.GetEnvironmentVariable("ISSUE_467_DRAWN") is not null;
            var wrong = new List<string>();
            var (sideBySide, stacked, stackedWithRoom, wrapsByItself) = (0, 0, 0, 0);
            foreach (var language in new[] { "en", "ko" })
            foreach (var scale in Scales)
            foreach (var size in Sizes)
            foreach (var screen in new[] { 375d, 402d, 874d, 1024d, 1366d })
            foreach (var noWordsLeft in new[] { false, true })
            {
                var first = noWordsLeft ? "native.quiz.fresh-words" : "native.quiz.continue";
                var words = Words(language, noWordsLeft ? NativeText.QuizFreshWords : "VocabQuiz_ContinueQuiz");
                var look = Look(scale, screen, size);
                var width = screen - 2 * SourceUiLayout.PageGutter(screen);
                // A view is drawn once: every drawing builds the footer again.
                T InFooter<T>(Func<SwiftView, T> draw)
                {
                    var items = new List<SwiftView>();
                    var state = new NativeQuizState(NativePhase.Summary, NativeDestination.VocabularyQuiz,
                        TotalTurns: 10, CorrectCount: 8, RoundsCompleted: 1) { NoWordsLeft = noWordsLeft };
                    using var footer = QuizSummaryView.Add(items, state, false, look, words,
                            () => { }, () => { }, () => { }, () => { })
                        ?? throw new Exception("The summary has no footer.");
                    try
                    {
                        // The row or column of the two: the innermost view that holds both.
                        var row = Holder(footer, first, "native.quiz.done")
                            ?? throw new Exception($"The summary's footer does not hold {first} and native.quiz.done.");
                        if (row.Children.Count != 2 || row.Kind is not ("hstack" or "vstack"))
                            throw new Exception($"The summary's footer is no longer a row or a column of {first} and native.quiz.done ({row.Kind} of {row.Children.Count}); draw what it is now.");
                        return draw(row);
                    }
                    finally
                    {
                        foreach (var item in items)
                            item.Dispose();
                    }
                }
                (double Width, double Height, double Center, int Blocks) Button(int index, double offered, double height) =>
                    InFooter(row => Box(paintedAlone(
                        Find(row, index == 0 ? first : "native.quiz.done")!.WithDynamicTypeSize(size), offered, height)));
                var own = new[] { Button(0, room, 600), Button(1, room, 600) };
                var here = new[] { Button(0, width, 1800), Button(1, width, 1800) };
                var (kind, drawn) = InFooter(row => (row.Kind, paintedAlone(row.WithDynamicTypeSize(size), width, 3000)));
                var high = drawn[^1].Bottom - drawn[0].Top;
                var needed = own[0].Width + SourceUiLayout.ItemGap + own[1].Width;
                var at = $"{language}, text size {scale:0.##}, {size}, {(noWordsLeft ? "fresh words" : "Continue quiz")} and Done, {width} points on a {screen}-point screen";
                var detail = $"built as {(kind == "hstack" ? "a row" : "a column")}, painted {string.Join(" and ", drawn.Select(block => $"{block.Width:0.#} by {block.Height:0.#}"))}, {high:0.#} high; by themselves the buttons need {own[0].Width:0.#} by {own[0].Height:0.#} and {own[1].Width:0.#} by {own[1].Height:0.#}, one row {needed:0.#}, and at this width they are {here[0].Height:0.#} and {here[1].Height:0.#} high";
                if (own.Any(button => button.Blocks != 1) || here.Any(button => button.Blocks != 1))
                    throw new Exception($"{at}: a button by itself is not painted as one block ({detail}).");
                var oneRow = drawn.Count == 1 && Math.Abs(high - own.Max(button => button.Height)) <= 2
                    && Math.Abs(drawn[0].Width - needed) <= 2;
                var column = drawn.Count == 2
                    && Math.Abs(drawn[0].Height - here[0].Height) <= 2 && Math.Abs(drawn[1].Height - here[1].Height) <= 2
                    && Math.Abs(high - (here[0].Height + SourceUiLayout.ItemGap + here[1].Height)) <= 2;
                if (print)
                    Console.WriteLine($"     Summary, {at}: {(oneRow ? "one row" : column ? "one under the other" : "neither")}; {detail}");
                for (var index = 0; index < 2; index++)
                {
                    var fits = own[index].Width <= width + 0.5;
                    wrapsByItself += fits ? 0 : 1;
                    if (fits && here[index].Height - own[index].Height > 2)
                        wrong.Add($"{at}: button {index + 1} fits the width by itself and its label is wrapped there ({detail})");
                    else if (fits && column && Math.Abs(drawn[index].Width - own[index].Width) > 2)
                        wrong.Add($"{at}: button {index + 1} fits the width by itself and is not drawn at its own width ({detail})");
                    else if (column && Math.Abs((drawn[index].Left + drawn[index].Right) / 2 - width / 2) > 2)
                        wrong.Add($"{at}: button {index + 1} is off the center ({detail})");
                }
                if (kind == "hstack" && !oneRow)
                    wrong.Add($"{at}: the two are put side by side and are not one row at their own sizes, so a label is squeezed ({detail})");
                else if (kind == "vstack" && !column)
                    wrong.Add($"{at}: the two are put one under the other and are not drawn so, each at the height it has by itself ({detail})");
                sideBySide += oneRow ? 1 : 0;
                stacked += column ? 1 : 0;
                stackedWithRoom += column && needed <= width - 2 ? 1 : 0;
            }
            Console.WriteLine($"     Summary: {sideBySide} drawings side by side and {stacked} one under the other, {stackedWithRoom} of those where one row would have fitted; a button was wider than its row by itself {wrapsByItself} times (its label wraps there).");
            if (wrong.Count > 0)
                throw new Exception($"{wrong.Count} drawings are wrong: {string.Join("; ", wrong)}.");
            if (sideBySide == 0 || stacked == 0)
                throw new Exception($"The case must draw both: {sideBySide} drawings side by side and {stacked} one under the other.");
        }),
    ];

    // The app's own strings in a language, having checked that they were read.
    static Func<string, string> Words(string language, string probe)
    {
        var culture = System.Globalization.CultureInfo.GetCultureInfo(language);
        string Words(string key) => SentenceStudio.LocalizationManager.Instance.GetString(key, culture);
        var title = Words(probe);
        if (title == probe || (language == "ko") != title.Any(letter => letter >= '가'))
            throw new Exception($"The app's {language} strings were not read: {probe} is \"{title}\".");
        return Words;
    }

    static SourceUiStyle Look(double scale, double screen, SwiftDynamicTypeSize size) =>
        new(SourceUiAppearance.FromSelection(AppearanceSelection.Default.WithFontScale(scale)), screen)
            { DynamicType = size };

    static (double Width, double Height, double Center, int Blocks) Box(List<Block> blocks)
    {
        var (left, right) = (blocks.Min(block => block.Left), blocks.Max(block => block.Right));
        return (right - left, blocks[^1].Bottom - blocks[0].Top, (left + right) / 2, blocks.Count);
    }

    static SwiftView? Holder(SwiftView node, string first, string second) =>
        Find(node, first) is null || Find(node, second) is null ? null
            : node.Children.Select(child => Holder(child, first, second)).FirstOrDefault(found => found is not null) ?? node;

    static SwiftView? Find(SwiftView node, string id) =>
        node.AccessibilityIdentifier == id ? node
            : node.Children.Select(child => Find(child, id)).FirstOrDefault(found => found is not null);
}
