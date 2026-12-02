using Microsoft.SwiftUI;
using SentenceStudio.Contracts.Theme;
using SentenceStudio.Native.iOS.Styling;
using Views = Microsoft.SwiftUI.SwiftUI;

// Issue 478: the buttons whose label is a glyph beside a title. Issue 394 found that a bare
// Views.Image beside a title is drawn in the large image scale of the label's font, and that a
// tall glyph was then higher than the title's line: Sam's Copy link was 6 points higher than
// its neighbour at text size 1.5. SourceUiStyle.TextLinkButton was mended there. The same bare
// image is in SourceUiStyle.QuizPrimaryButton and in the labels the features build and hand to
// LabelButton, OutlineButton and SuccessOutlineSmallButton, and those had not been measured.
//
// Each such button is drawn here as the feature builds it (the same label, spacing, role and
// padding), with every glyph the app gives it, the way the issue 394 case measures a link:
// under a line of text in a card, the card's growth is the button's height. A button with a
// glyph is to be as high as the same button with its title alone, at text sizes 1 and 1.5, in
// the default theme, brite and sketchy.
static class Issue478GlyphButtonCases
{
    public const string Name = "Glyph buttons: a button with a glyph beside its title is as high as with its title alone, whatever the glyph, at text sizes 1 and 1.5, in the default theme, brite and sketchy (issue 478)";

    /// <param name="paintedHeight">Main.cs's PaintedHeight: the height of what a view paints.</param>
    public static (string Name, Action Test)[] Cases(Func<SwiftView, double, double, double> paintedHeight) =>
    [
        (Name, () =>
        {
            static void Nothing() { }
            // A label as the features build it: the glyph before or after the title, with the
            // spacing the feature sets (null: the row's own), or the title alone.
            static SwiftView Label(string? glyph, string title, double? spacing = 4, bool glyphFirst = true)
            {
                if (glyph is null)
                    return Views.Text(title);
                var row = glyphFirst
                    ? Views.HStack(Views.Image(glyph), Views.Text(title))
                    : Views.HStack(Views.Text(title), Views.Image(glyph));
                if (spacing is { } points)
                    row.Spacing = points;
                return row;
            }
            // The buttons, each with the glyphs the app gives it and how it is built from a
            // glyph (null: the same button with its title alone).
            (string Button, string[] Glyphs, Func<SourceUiStyle, string?, SwiftView> Build)[] buttons =
            [
                // QuizQuestionView: Submit, its checkmark first.
                ("the quiz's Submit", ["checkmark"], (look, glyph) => glyph is null
                    ? look.LabelButton(Views.Text("Submit"), Nothing, SourceButtonRole.Primary, 48)
                    : look.QuizPrimaryButton("Submit", glyph, Nothing, leadingSymbol: true)),
                // QuizFeedbackView: Next, its chevron after the title.
                ("the quiz's Next", ["chevron.right"], (look, glyph) => glyph is null
                    ? look.LabelButton(Views.Text("Next"), Nothing, SourceButtonRole.Primary, 48)
                    : look.QuizPrimaryButton("Next", glyph, Nothing)),
                // QuizFeedbackView.Override.
                ("the quiz's I was correct", ["checkmark"], (look, glyph) =>
                    look.SuccessOutlineSmallButton(Label(glyph, "I was correct"), Nothing)),
                // HowDoYouSayScreen (Speak) and WordAssociationScreen (Grade clues).
                ("a primary button", ["speaker.wave.2", "checkmark.circle"], (look, glyph) =>
                    look.LabelButton(Label(glyph, "Grade clues"), Nothing, SourceButtonRole.Primary)),
                // SceneScreen (Add image) and DiaryScreen (Save, from 768 points).
                ("a primary button with 12 points beside its label", ["plus", "square.and.arrow.down"], (look, glyph) =>
                    look.LabelButton(Label(glyph, "Add image", spacing: null), Nothing, SourceButtonRole.Primary, 12)),
                // SceneScreen (Choose photo), ConversationScreen (End, Stop) and DiaryScreen
                // (New prompt from 768 points, Get feedback).
                ("a secondary button with 12 points beside its label", ["photo.badge.plus", "stop.fill", "arrow.clockwise"], (look, glyph) =>
                    look.LabelButton(Label(glyph, "Choose photo", spacing: null), Nothing, SourceButtonRole.FilledSecondary, 12)),
                // MinimalPairsScreen: Replay.
                ("a secondary button", ["speaker.wave.2"], (look, glyph) =>
                    look.LabelButton(Label(glyph, "Replay"), Nothing, SourceButtonRole.FilledSecondary)),
                // FlashcardScreen (Incorrect), NumberDrillScreen (Replay and the context chips)
                // and PlanInsightView (Preview vocabulary).
                ("an outline button", ["arrow.left", "arrow.clockwise", "square.stack", "cup.and.saucer", "clock",
                    "birthday.cake", "dollarsign.circle", "calendar", "trophy", "number", "asterisk"], (look, glyph) =>
                    look.OutlineButton(Label(glyph, "Preview vocabulary"), Nothing)),
                // FlashcardScreen: Correct, its arrow after the title, filling its half of the row.
                ("an outline button filling its row, the glyph last", ["arrow.right"], (look, glyph) =>
                    look.OutlineButton(Label(glyph, "Correct", spacing: null, glyphFirst: false), Nothing, fullWidth: true)),
                // NumberDrillScreen.PlayButton: the label's own padding replaces the button's.
                ("the number drill's Play", ["speaker.wave.2", "speaker.slash"], (look, glyph) =>
                {
                    var label = Label(glyph, "Play audio", spacing: 8);
                    var button = look.OutlineButton(label, Nothing);
                    label.WithPadding(10, 24, 10, 24);
                    return button;
                }),
            ];
            var wrong = new List<string>();
            var show = Environment.GetEnvironmentVariable("ISSUE_478_DRAWN") is not null;
            foreach (var theme in new[] { AppearanceSelection.Default.ThemeId, "brite", "sketchy" })
            foreach (var scale in new[] { AppearanceSelection.DefaultFontScale, AppearanceSelection.MaxFontScale })
            {
                var look = new SourceUiStyle(SourceUiAppearance.FromSelection(
                    new AppearanceSelection(theme, AppearanceSelection.Default.Mode, scale)), 402);
                double InCard(params SwiftView[] parts)
                {
                    var stack = Views.VStack(parts).WithFlexibleWidth();
                    stack.Spacing = 0;
                    using var card = look.Card(stack, radius: 12);
                    return paintedHeight(card, 1200, 400);
                }
                var alone = InCard(look.Text(Views.Text("A line."), SourceTextRole.Body1));
                double High(SwiftView button) =>
                    InCard(look.Text(Views.Text("A line."), SourceTextRole.Body1), button) - alone;
                var (lowest, highest, raised) = (double.MaxValue, 0d, 0);
                foreach (var (button, glyphs, build) in buttons)
                {
                    var titleAlone = High(build(look, null));
                    var heights = glyphs.Select(glyph => High(build(look, glyph))).ToArray();
                    var drawn = $"{titleAlone:0.#} with its title alone; "
                        + string.Join(", ", glyphs.Zip(heights, (glyph, height) => $"{glyph} {height:0.#}"));
                    var at = $"{theme}, text size {scale:0.##}, {button}";
                    if (show)
                        Console.WriteLine($"{at}: {drawn}");
                    (lowest, highest) = (Math.Min(lowest, titleAlone), Math.Max(highest, heights.Max()));
                    if (titleAlone < SourceUiLayout.MinimumTouchHeight - 0.5)
                        wrong.Add($"{at}: the button is lower than the touch height ({drawn})");
                    else if (heights.Any(height => Math.Abs(height - titleAlone) > 0.5))
                    {
                        raised++;
                        wrong.Add($"{at}: a glyph changes the button's height ({drawn})");
                    }
                }
                Console.WriteLine($"     {theme} at text size {scale:0.##}: {buttons.Length} buttons with {buttons.Sum(button => button.Glyphs.Length)} glyphs, {lowest:0.#} to {highest:0.#} points high; a glyph changes the height of {raised}.");
            }
            if (wrong.Count > 0)
                throw new Exception(string.Join("; ", wrong) + ".");
        }),
    ];
}
