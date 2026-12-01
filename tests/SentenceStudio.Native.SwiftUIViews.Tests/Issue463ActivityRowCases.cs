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
// Three rows did not fit and are taken from the real screens (the screen's own private builder,
// run on a screen made without its presenter, which a round's words and audio would need):
// Minimal Pairs' Replay and Check answer (MinimalPairsScreen.RenderSession), Shadowing's
// Previous, the speeds around Play, and Next (ShadowingScreen.Footer), and Word Association's
// previous, position and Next or Finish round (WordAssociationScreen.InputBar). The first two
// are measured rows: one row where the children fit at their own widths, one under another
// where they do not, nothing squeezed. Word Association's bar is also drawn at the system's
// accessibility text sizes, where Finish round on one line is wider than the bar: nothing may
// be painted outside the bar. The other rows fit and are put together here from the same
// style calls and the app's strings (ClozeScreen, SceneScreen and HowDoYouSayScreen are not
// compiled into this program).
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
    }

    public const string Name = "Activity rows: Minimal Pairs' Replay and Check answer and Word Association's Finish round keep one line each on a phone at the largest text size, and the other rows inside a round fit, in English and Korean (issue 463)";

    public static (string Name, Action Test)[] Cases(Box box) =>
    [
        (Name, () =>
        {
            var wrong = new List<string>();
            var lines = new List<string>();
            var (pairsOneRow, pairsStacked, shadowingOneRow, shadowingStacked, widerThanTheBar) = (0, 0, 0, 0, 0);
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
                    var (oneRow, stacked, right, line) = Measured(box, row, room, name);
                    lines.Add(line);
                    if (!right)
                        wrong.Add(line);
                    (pairsOneRow, pairsStacked) = (pairsOneRow + (oneRow ? 1 : 0), pairsStacked + (stacked ? 1 : 0));
                }

                // Shadowing, from the real screen (the second of three sentences, so Previous
                // and Next are both available): the same measured row, of Previous, the group
                // of Slow, Play and Normal, and Next.
                var shadowing = (ShadowingScreen)RuntimeHelpers.GetUninitializedObject(typeof(ShadowingScreen));
                typeof(ShadowingScreen).GetField("_host", Private)!.SetValue(shadowing, host);
                var sentences = new NativeShadowingState(NativePhase.Ready, Index: 1, Sentences:
                [
                    new NativeShadowingSentence("하나", null, null),
                    new NativeShadowingSentence("둘", null, null),
                    new NativeShadowingSentence("셋", null, null),
                ]);
                using (var footer = (SwiftView)typeof(ShadowingScreen).GetMethod("Footer", Private)!
                    .Invoke(shadowing, [sentences, look, (Func<string, string>)Words])!)
                {
                    var name = $"Shadowing, Previous, the speeds around Play, and Next {at}";
                    var row = Parent(footer, NativeShadowingAccess.Previous)
                        ?? throw new Exception($"{name}: the footer has no button {NativeShadowingAccess.Previous}.");
                    if (row.Kind != "hstack" || row.Children.Count != 3)
                        throw new Exception($"{name}: Previous is no longer in a row of three; draw the row it is in now.");
                    var (oneRow, stacked, right, line) = Measured(box, row, room, name);
                    lines.Add(line);
                    if (!right)
                        wrong.Add(line);
                    (shadowingOneRow, shadowingStacked) = (shadowingOneRow + (oneRow ? 1 : 0), shadowingStacked + (stacked ? 1 : 0));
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

                // Word Association at the system's accessibility text sizes (the review of the
                // first pass): the style is told the size, as the scene tells it on a phone,
                // and the drawing is made at it (WithDynamicTypeSize, as the issue 365 case).
                // The whole bar is held to the screen's width inside a wider host; the bar
                // paints its background across that width, so anything painted wider than the
                // screen is a control that runs out of the bar.
                foreach (var size in new[] { SwiftDynamicTypeSize.Accessibility1, SwiftDynamicTypeSize.Accessibility5 })
                foreach (var (what, index, button) in new[]
                {
                    ("Next", 0, NativeWordAssociationAccess.Next),
                    ("Finish round", 9, NativeWordAssociationAccess.Finish),
                })
                {
                    var told = new SourceUiStyle(SourceUiAppearance.FromSelection(
                        AppearanceSelection.Default.WithFontScale(scale)), screen) { DynamicType = size };
                    var words = (WordAssociationScreen)RuntimeHelpers.GetUninitializedObject(typeof(WordAssociationScreen));
                    var state = new NativeWordAssociationState(NativePhase.Ready, Index: index, WordCount: 10, TargetTerm: "부엌");
                    typeof(WordAssociationScreen).GetField("_host", Private)!.SetValue(words, host);
                    typeof(WordAssociationScreen).GetField("_state", Private)!.SetValue(words, state);
                    var bar = (SwiftView)typeof(WordAssociationScreen).GetMethod("InputBar", Private)!
                        .Invoke(words, [state, told, (Func<string, string>)Words])!;
                    var name = $"Word Association's bar with {what} at {size} {at}";
                    var advance = Find(bar, button)
                        ?? throw new Exception($"{name}: the input bar has no button {button}.");
                    // The button on one line, by itself with room: what it would need.
                    var oneLine = box(advance.WithDynamicTypeSize(size), 3000, 1400);
                    using var held = Views.VStack(bar).WithFixedWidth(screen).WithDynamicTypeSize(size);
                    var drawn = box(held, screen + 600, 2400);
                    var inside = drawn.Width <= screen + 1;
                    if (oneLine.Width > room)
                        widerThanTheBar++;
                    var line = $"{name}: {(inside ? "inside the bar" : "RUNS OUT OF THE BAR")}; the bar is {screen} wide with {room:0.#} of room; "
                        + $"{what} on one line needs {oneLine.Width:0.#} by {oneLine.Height:0.#}; painted {drawn.Width:0.#} by {drawn.Height:0.#}";
                    lines.Add(line);
                    if (!inside || drawn.Blocks == 0 || oneLine.Blocks == 0)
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
                        + $"{(fits ? "fits" : "DOES NOT FIT")}; room {room:0.#}; children "
                        + string.Join(", ", own.Select(child => $"{child.Width:0.#} by {child.Height:0.#}"))
                        + (kind == Fit.Fills ? "; a child fills the width" : $"; one row {needed:0.#}")
                        + $"; painted {drawn.Width:0.#} by {drawn.Height:0.#} in {drawn.Blocks} block(s)";
                    lines.Add(line);
                    if (!fits)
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
            if (shadowingOneRow == 0 || shadowingStacked == 0)
                throw new Exception($"The case must draw Shadowing's row both ways: {shadowingStacked} drawings stacked and {shadowingOneRow} in one row.");
            if (widerThanTheBar == 0)
                throw new Exception("The case must draw Word Association's bar where its button on one line is wider than the bar's room: no drawing did.");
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

    // A measured row (WithStackingWhenTooWide), drawn in the room it has. Each child is drawn
    // by itself with room first (its own size). Right is: one row where the children and the
    // gaps fit the room (one block of paint, as high as the tallest child and exactly as wide
    // as they need), one under another where they do not (a block a child, as high as the
    // children and the gaps, as wide as the widest), and no child wider than the room. A row
    // that squeezes its children is neither.
    private static (bool OneRow, bool Stacked, bool Right, string Line) Measured(
        Box box, SwiftView row, double room, string name)
    {
        var own = row.Children.Select(child => box(child, 1200, 400)).ToArray();
        var drawn = box(row, room, 900);
        var gaps = row.Spacing * (own.Length - 1);
        var needed = own.Sum(child => child.Width) + gaps;
        var oneRow = drawn.Blocks == 1 && Math.Abs(drawn.Height - own.Max(child => child.Height)) <= 2
            && Math.Abs(drawn.Width - needed) <= 2;
        var stacked = drawn.Blocks == own.Length
            && Math.Abs(drawn.Height - (own.Sum(child => child.Height) + gaps)) <= 2
            && Math.Abs(drawn.Width - own.Max(child => child.Width)) <= 2;
        var line = $"{name}: {(oneRow ? "one row" : stacked ? "stacked" : "SQUEEZED")}; room {room:0.#}; children "
            + string.Join(", ", own.Select(child => $"{child.Width:0.#} by {child.Height:0.#}"))
            + $"; one row {needed:0.#}; painted {drawn.Width:0.#} by {drawn.Height:0.#} in {drawn.Blocks} block(s)";
        var right = own.Max(child => child.Width) <= room + 0.5 && (needed <= room + 0.5 ? oneRow : stacked);
        return (oneRow, stacked, right, line);
    }

    private static SwiftView? Find(SwiftView node, string id)
    {
        if (node.AccessibilityIdentifier == id)
            return node;
        foreach (var child in node.Children)
            if (Find(child, id) is { } match)
                return match;
        return null;
    }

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
