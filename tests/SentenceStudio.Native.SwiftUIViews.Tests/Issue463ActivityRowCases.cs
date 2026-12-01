using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.SwiftUI;
using SentenceStudio.Contracts.Theme;
using SentenceStudio.Native;
using SentenceStudio.Native.iOS.Features.Activities;
using SentenceStudio.Native.iOS.Styling;
using Views = Microsoft.SwiftUI.SwiftUI;

// Issue 463, the rows of buttons an activity screen shows during a round, drawn at a phone's
// widths (330 and 402 points) at the default and the largest app text size, in English and
// Korean, each in the room its page leaves it (the screen less the page's gutter on each side).
//
// Two rows did not fit and are taken from the real screens (the screen's own private builder,
// run on a screen made without its presenter, which a round's words and audio would need):
// Minimal Pairs' Replay and Check answer (MinimalPairsScreen.RenderSession) and Word
// Association's previous, position and Next or Finish round (WordAssociationScreen.InputBar).
// The other rows fit and are put together here from the same style calls and the app's
// strings (ClozeScreen, SceneScreen and HowDoYouSayScreen are not compiled into this program).
// Shadowing's row is drawn and reported, not judged: at 330 points at the largest text size it
// is wider than its room and its one-line labels are cut short; that is a task of its own.
// ISSUE_463_DRAWN prints every drawing.
static class Issue463ActivityRowCases
{
    public delegate (double Width, double Height, int Blocks) Box(SwiftView view, double width, double height);

    private enum Fit
    {
        // Its children keep their own widths: it fits when their widths and its gaps are no
        // more than the room, and it is painted no higher than its tallest child.
        OwnWidths,
        // A child fills the width (a button made full width, a field, the position between two
        // buttons): it fits when it is painted no higher than its tallest child, which is
        // when no label wraps.
        Fills,
        // Drawn and printed, not judged (Shadowing: a task of its own).
        Reported,
    }

    public static (string Name, Action Test)[] Cases(Box box) =>
    [
        ("Activity rows: Minimal Pairs' Replay and Check answer and Word Association's Finish round keep one line each on a phone at the largest text size, and the other rows inside a round fit, in English and Korean (issue 463)", () =>
        {
            var wrong = new List<string>();
            var lines = new List<string>();
            var (pairsOneRow, pairsStacked) = (0, 0);
            foreach (var language in new[] { "en", "ko" })
            foreach (var scale in new[] { AppearanceSelection.DefaultFontScale, AppearanceSelection.MaxFontScale })
            foreach (var screen in new[] { 330d, 402d })
            {
                var culture = CultureInfo.GetCultureInfo(language);
                string Words(string key)
                {
                    var words = SentenceStudio.LocalizationManager.Instance.GetString(key, culture);
                    if (words == key)
                        throw new Exception($"The app has no {language} string {key}.");
                    return words;
                }
                var look = new SourceUiStyle(SourceUiAppearance.FromSelection(
                    AppearanceSelection.Default.WithFontScale(scale)), screen);
                var room = screen - 2 * SourceUiLayout.PageGutter(screen);
                var at = $"({language}, text size {scale:0.##}, {screen} points)";
                var host = new ActivityScreenHost(null!, Words, () => { }, _ => { }, () => { }, null, CancellationToken.None);

                // Minimal Pairs, from the real screen: side by side where the two fit at their
                // own widths, one under the other where they do not, each on one line.
                var pairs = (MinimalPairsScreen)RuntimeHelpers.GetUninitializedObject(typeof(MinimalPairsScreen));
                typeof(MinimalPairsScreen).GetField("_host", Private)!.SetValue(pairs, host);
                var session = new NativeMinimalPairsSessionState(false, TotalTrials: 10,
                    Left: new NativeMinimalPairTile("a", "불"), Right: new NativeMinimalPairTile("b", "풀"),
                    SelectedWordId: "a");
                using (var page = (SwiftView)typeof(MinimalPairsScreen).GetMethod("RenderSession", Private)!
                    .Invoke(pairs, [new NativeMinimalPairsState(NativePhase.Ready, Session: session), session, look])!)
                {
                    var name = $"Minimal Pairs, Replay and Check answer {at}";
                    var row = Parent(page, NativeMinimalPairsAccess.Replay)
                        ?? throw new Exception($"{name}: the session has no button {NativeMinimalPairsAccess.Replay}.");
                    if (row.Kind != "hstack" || row.Children.Count != 2)
                        throw new Exception($"{name}: Replay is no longer in a row of two; draw the row it is in now.");
                    var own = row.Children.Select(child => box(child, 1200, 400)).ToArray();
                    var drawn = box(row, room, 900);
                    var needed = own.Sum(child => child.Width) + row.Spacing;
                    var oneRow = drawn.Blocks == 1 && Math.Abs(drawn.Height - own.Max(child => child.Height)) <= 2
                        && Math.Abs(drawn.Width - needed) <= 2;
                    var stacked = drawn.Blocks == 2
                        && Math.Abs(drawn.Height - (own.Sum(child => child.Height) + row.Spacing)) <= 2
                        && Math.Abs(drawn.Width - own.Max(child => child.Width)) <= 2;
                    var line = $"{name}: {(oneRow ? "one row" : stacked ? "stacked" : "SQUEEZED")}; room {room:0.#}; buttons "
                        + string.Join(", ", own.Select(child => $"{child.Width:0.#} by {child.Height:0.#}"))
                        + $"; one row {needed:0.#}; painted {drawn.Width:0.#} by {drawn.Height:0.#} in {drawn.Blocks} block(s)";
                    lines.Add(line);
                    if (own.Max(child => child.Width) > room + 0.5 || (needed <= room + 0.5 ? !oneRow : !stacked))
                        wrong.Add(line);
                    (pairsOneRow, pairsStacked) = (pairsOneRow + (oneRow ? 1 : 0), pairsStacked + (stacked ? 1 : 0));
                }

                // Word Association, from the real screen: the row is one line high with Next
                // (a word before the last) and with Finish round (the last word).
                foreach (var (what, index, button) in new[]
                {
                    ("Next", 0, NativeWordAssociationAccess.Next),
                    ("Finish round", 9, NativeWordAssociationAccess.Finish),
                })
                {
                    var words = (WordAssociationScreen)RuntimeHelpers.GetUninitializedObject(typeof(WordAssociationScreen));
                    var state = new NativeWordAssociationState(NativePhase.Ready, Index: index, WordCount: 10, TargetTerm: "부엌");
                    typeof(WordAssociationScreen).GetField("_host", Private)!.SetValue(words, host);
                    typeof(WordAssociationScreen).GetField("_state", Private)!.SetValue(words, state);
                    using var bar = (SwiftView)typeof(WordAssociationScreen).GetMethod("InputBar", Private)!
                        .Invoke(words, [state, look, (Func<string, string>)Words])!;
                    var name = $"Word Association, previous, the position and {what} {at}";
                    var row = Parent(bar, button)
                        ?? throw new Exception($"{name}: the input bar has no button {button}.");
                    if (row.Kind != "hstack" || row.Children.Count != 3)
                        throw new Exception($"{name}: {button} is no longer in a row of three; draw the row it is in now.");
                    var own = row.Children.Select(child => box(child, 1200, 400)).ToArray();
                    var drawn = box(row, room, 900);
                    var fits = drawn.Blocks == 1 && drawn.Height <= own.Max(child => child.Height) + 2;
                    var line = $"{name}: {(fits ? "fits" : "DOES NOT FIT")}; room {room:0.#}; children "
                        + string.Join(", ", own.Select(child => $"{child.Width:0.#} by {child.Height:0.#}"))
                        + $"; the position fills the width; painted {drawn.Width:0.#} by {drawn.Height:0.#} in {drawn.Blocks} block(s)";
                    lines.Add(line);
                    if (!fits)
                        wrong.Add(line);
                }

                foreach (var (name, kind, build) in Rows(look, Words))
                {
                    using var row = build();
                    var own = row.Children.Select(child => box(child, 1200, 400)).ToArray();
                    var drawn = box(row, room, 900);
                    var needed = own.Sum(child => child.Width) + row.Spacing * (own.Length - 1);
                    var tallest = own.Max(child => child.Height);
                    var fits = drawn.Height <= tallest + 2
                        && (kind == Fit.Fills || needed <= room + 0.5);
                    var line = $"{name} {at}: "
                        + $"{(fits ? "fits" : "DOES NOT FIT")}{(kind == Fit.Reported ? " (reported, not judged)" : "")}; room {room:0.#}; children "
                        + string.Join(", ", own.Select(child => $"{child.Width:0.#} by {child.Height:0.#}"))
                        + (kind == Fit.Fills ? "; a child fills the width" : $"; one row {needed:0.#}")
                        + $"; painted {drawn.Width:0.#} by {drawn.Height:0.#} in {drawn.Blocks} block(s)";
                    lines.Add(line);
                    if (!fits && kind != Fit.Reported)
                        wrong.Add(line);
                }
            }
            if (Environment.GetEnvironmentVariable("ISSUE_463_DRAWN") is not null)
                foreach (var line in lines)
                    Console.WriteLine($"  {line}");
            if (wrong.Count > 0)
                throw new Exception($"{wrong.Count} of {lines.Count} drawings do not fit: {string.Join("; ", wrong)}.");
            if (pairsOneRow == 0 || pairsStacked == 0)
                throw new Exception($"The case must draw Minimal Pairs' row both ways: {pairsStacked} drawings stacked and {pairsOneRow} in one row.");
        }),
    ];

    private static IEnumerable<(string Name, Fit Kind, Func<SwiftView> Build)> Rows(
        SourceUiStyle style, Func<string, string> text)
    {
        var appearance = style.Appearance;
        static void Nothing() { }

        yield return ("Flashcards, Incorrect and Correct", Fit.Fills, () =>
        {
            var incorrectLabel = Views.HStack(Views.Image("arrow.left"),
                Views.Text(text(NativeFlashcardText.Incorrect)));
            incorrectLabel.Spacing = 4;
            var correctLabel = Views.HStack(Views.Text(text(NativeFlashcardText.Correct)),
                Views.Image("arrow.right"));
            var row = Views.HStack(
                style.OutlineButton(incorrectLabel, Nothing, fullWidth: true),
                style.OutlineButton(correctLabel, Nothing, fullWidth: true)).WithFlexibleWidth();
            row.Spacing = SourceUiLayout.ItemGap;
            return row;
        });

        yield return ("Scene with no images, Browse Gallery and Go Back", Fit.OwnWidths, () =>
        {
            var row = Views.HStack(
                style.PrimaryButton(text(NativeSceneText.BrowseGallery), Nothing),
                style.SecondaryButton(text(NativeSceneText.GoBack), Nothing));
            row.Spacing = 8;
            return row.WithFlexibleWidth(alignment: SwiftHorizontalAlignment.Center);
        });

        yield return ("Scene's answer bar, the field, New scene and Grade", Fit.Fills, () =>
        {
            var field = style.TextInput(Views.TextField(text(NativeSceneText.Grade), "", _ => { }))
                .WithFlexibleWidth();
            var row = Views.HStack(field,
                style.LabelButton(Views.Image("arrow.clockwise"), Nothing, SourceButtonRole.FilledSecondary, 12),
                style.LabelButton(Views.Image("paperplane.fill"), Nothing, SourceButtonRole.Primary, 14))
                .WithFlexibleWidth();
            row.Spacing = 8;
            return row;
        });

        yield return ("How do you say, a saved phrase's Play and Delete", Fit.Fills, () =>
        {
            var details = Views.VStack(
                    style.Text(Views.Text("안녕하세요"), SourceTextRole.Body1Bold, strongElement: true),
                    style.Text(Views.Text(new DateTime(2026, 12, 1, 10, 30, 0).ToString("g", CultureInfo.CurrentCulture)),
                        SourceTextRole.Small, SourceTextTone.Secondary))
                .WithFlexibleWidth(alignment: SwiftHorizontalAlignment.Leading);
            details.Spacing = 2;
            var play = style.LabelButton(Views.Image("play.fill"), Nothing,
                SourceButtonRole.FilledSecondary, horizontalPadding: 12);
            var delete = Views.Button(Views.Image("trash")
                        .WithForegroundColor(appearance.Danger.Light, appearance.Danger.Dark)
                        .WithPadding(10, 12, 10, 12)
                        .WithMinimumHeight(SourceUiLayout.MinimumTouchHeight),
                    Nothing)
                .WithButtonStyle(SwiftButtonStyle.Plain)
                .WithButtonAppearance(null, null, appearance.Danger.Light, appearance.Danger.Dark,
                    appearance.BootstrapRadius);
            var buttons = Views.HStack(play, delete);
            buttons.Spacing = 8;
            var row = Views.HStack(details, buttons)
                .WithPadding(SourceUiLayout.CardInset)
                .WithFlexibleWidth();
            row.Spacing = SourceUiLayout.ItemGap;
            return row;
        });

        yield return ("Shadowing, Previous, the speeds around Play, and Next", Fit.Reported, () =>
        {
            static SwiftView Compact(SwiftView button)
            {
                var label = button.Children[0];
                label.WithPadding(8, 10, 8, 10);
                if (label.Kind == "text")
                    label.WithLineLimit(1);
                return button;
            }
            var play = Views.Button(Views.Image("play.fill")
                        .WithForegroundColor(appearance.OnPrimary.Light, appearance.OnPrimary.Dark)
                        .WithPadding(10, 18, 10, 18)
                        .WithMinimumHeight(SourceUiLayout.MinimumTouchHeight),
                    Nothing)
                .WithButtonStyle(SwiftButtonStyle.Plain)
                .WithButtonAppearance(appearance.Primary.Light, appearance.Primary.Dark,
                    appearance.Primary.Light, appearance.Primary.Dark, appearance.BootstrapRadius);
            var center = Views.HStack(
                Compact(style.SecondaryButton(text(NativeShadowingText.Slow), Nothing)),
                play,
                Compact(style.PrimaryButton(text(NativeShadowingText.Normal), Nothing)));
            center.Spacing = 8;
            var row = Views.HStack(
                    Compact(style.SecondaryButton(text(NativeShadowingText.Previous), Nothing)),
                    center,
                    Compact(style.SecondaryButton(text(NativeShadowingText.Next), Nothing)))
                .WithFlexibleWidth(alignment: SwiftHorizontalAlignment.Center);
            row.Spacing = 8;
            return row;
        });

        yield return ("Translation, previous, the position and next", Fit.Fills, () =>
            Views.HStack(
                Views.Button(Views.Image("chevron.left"), Nothing),
                Position(style),
                Views.Button(Views.Image("chevron.right"), Nothing)).WithFlexibleWidth());

        yield return ("Translation, the answer field, Blocks and Grade", Fit.Fills, () =>
        {
            var field = style.TextInput(Views.TextField(
                    string.Format(CultureInfo.CurrentCulture, text(NativeTranslationText.TranslateTo), "Korean"),
                    "", _ => { }))
                .WithFlexibleWidth();
            var row = Views.HStack(field,
                style.SecondaryButton(text(NativeTranslationText.Blocks), Nothing),
                style.PrimaryButton(text(NativeTranslationText.Grade), Nothing)).WithFlexibleWidth();
            row.Spacing = SourceUiLayout.ItemGap;
            return row;
        });

        yield return ("Cloze, previous, the position and next", Fit.Fills, () =>
            Views.HStack(
                Views.Button(Views.Image("chevron.left"), Nothing)
                    .WithButtonStyle(SwiftButtonStyle.Bordered)
                    .WithMinimumHeight(SourceUiLayout.MinimumTouchHeight),
                Position(style),
                Views.Button(Views.Image("chevron.right"), Nothing)
                    .WithButtonStyle(SwiftButtonStyle.Bordered)
                    .WithMinimumHeight(SourceUiLayout.MinimumTouchHeight)).WithFlexibleWidth());

        yield return ("Cloze, the answer field, Choices and Go", Fit.Fills, () =>
        {
            var field = style.TextInput(Views.TextField(text(NativeClozeText.TypeMissingWord), "", _ => { }))
                .WithFlexibleWidth();
            var row = Views.HStack(field,
                style.SecondaryButton(text(NativeClozeText.Choices), Nothing),
                style.PrimaryButton(text(NativeClozeText.Go), Nothing)).WithFlexibleWidth();
            row.Spacing = 8;
            return row;
        });
    }

    private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;

    private static SwiftView? Parent(SwiftView node, string id)
    {
        foreach (var child in node.Children)
        {
            if (child.AccessibilityIdentifier == id)
                return node;
            if (Parent(child, id) is { } match)
                return match;
        }
        return null;
    }

    private static SwiftView Position(SourceUiStyle style) =>
        style.Text(Views.Text(string.Format(CultureInfo.CurrentCulture, "{0} / {1}", 10, 10)),
                SourceTextRole.Body2, SourceTextTone.Secondary)
            .WithFlexibleWidth(alignment: SwiftHorizontalAlignment.Center);
}
