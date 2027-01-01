using AndroidX.Compose;
using SentenceStudio.Native;
using SentenceStudio.Services.DailyReview;

namespace SentenceStudio.Native.Android;

/// <summary>
/// "You again" (iOS DailyReviewComponent.Again): a word and the sentences it was met in, before the learner
/// writes one with it. What a sentence means comes only when it is asked for, in the place kept for it.
/// </summary>
internal sealed partial class AndroidSliceShell
{
    private const int AgainLaterWidth = 150;

    private ActivityPage DailyReviewAgainPage(NativeDailyReviewState state, DailyReviewStep step, bool two, AndroidVisualPalette palette)
    {
        List<ComposableNode> Top() =>
            [.. DailyReviewNotices(state, palette), DailyReviewProgressBars(state, bare: true, palette), DailyReviewAgainTitle(palette)];
        List<ComposableNode> Word(ActivityRoom room) =>
        [
            SquaresOrText(NativeDailyReviewAccess.Prompt, step.Word, two ? 68 : 72, room.Width, SquareTone.Plain, step.Word, palette),
            ActivitySized(NativeDailyReviewAccess.Hint, step.Meaning, two ? 20 : 19, palette.Text),
        ];
        List<ComposableNode> Met() =>
            [ActivitySized(NativeDailyReviewAccess.Instruction, DailyReviewWords.Format("DailyReview_AgainMet", step.PlaceCount), 18, palette.SecondaryText)];
        ComposableNode Places(double height)
        {
            var places = new Column(Arrangement.SpaceEvenly) { Modifier.FillMaxWidth().HeightIn(min: (float)Math.Max(0, height)) };
            for (var index = 0; index < step.Places.Length; index++)
                places.Add(DailyReviewPlaceRow(state, step.Places[index], index, two, palette));
            return places;
        }
        var later = Action(DailyReviewWords["DailyReview_Later"], NativeDailyReviewAccess.Later,
            () => DailyReviewCommand((presenter, token) => presenter.LaterAsync(token)), true, primary: false);
        var use = Action(DailyReviewWords["DailyReview_UseIt"], NativeDailyReviewAccess.UseIt,
            () => DailyReviewCommand((presenter, token) => presenter.UseInSentenceAsync(token)), true);
        List<ComposableNode> buttons = !two || WindowFontScale > NativeAdaptiveLayout.ActivitySideBySideMaxTextScale ? [use, later]
            :
            [
                new Row(Arrangement.SpacedBy(12), Alignment.Vertical.CenterVertically)
                {
                    Modifier.FillMaxWidth().TestTag(NativeDailyReviewAccess.Action + ".again"),
                    new Box { Modifier.Width(AgainLaterWidth), later },
                    new Box { Modifier.Weight(1f), use },
                },
            ];
        return two
            // Less the pane's own padding around its groups.
            ? new(room => new(Top(), Word(room), Met()), room => new([], [Places(room.Height - 32)], []), buttons)
            : new(room => new([.. Top(), .. Word(room)], [Places(0)], Met()), null, buttons);
    }

    private Text DailyReviewAgainTitle(AndroidVisualPalette palette)
    {
        var said = DailyReviewWords["DailyReview_Again"];
        var title = ActivitySized(NativeDailyReviewAccess.Again, WholeWords(said), 60, palette.Text, palette.HeadingFont is null ? FontWeight.Bold : FontWeight.ExtraBold);
        title.FontFamily = palette.HeadingFont;
        title.Modifier = Modifier.TestTag(NativeDailyReviewAccess.Again).ClearAndSetSemantics(semantics => semantics.Heading().ContentDescription(said));
        return title;
    }

    private ComposableNode DailyReviewPlaceRow(NativeDailyReviewState state, DailyReviewPlace place, int index, bool two, AndroidVisualPalette palette)
    {
        var id = $"{NativeDailyReviewAccess.Place}.{index}";
        var waits = state.TranslatingPlace == index;
        var title = place.Title.Length > 0 ? place.Title : Localize("NativeResources_Untitled");
        var meaning = place.Meaning ?? DailyReviewWords[waits ? "DailyReview_Translating" : "DailyReview_ShowTranslation"];
        var spoken = JoinSaid(", ", title, place.Sentence, meaning);
        // The whole row is the button until the meaning is there; then it is text to read. One is asked for at a time.
        var asks = place.Meaning is null && state.TranslatingPlace is null;
        var row = Modifier.FillMaxWidth().TestTag(id);
        if (asks)
            row = row.Clickable(() => DailyReviewCommand((presenter, token) => presenter.TranslatePlaceAsync(index, token)));
        row = row.Semantics(mergeDescendants: true, semantics =>
        {
            semantics.ContentDescription(spoken);
            if (asks)
                semantics.Role(SemanticsRole.Button);
        });
        return new Column
        {
            Modifier.FillMaxWidth().TestTag(id + ".place"),
            new Row(Arrangement.SpacedBy(two ? 16 : 14))
            {
                row.Padding(vertical: two ? 16 : 14),
                new Box { Modifier.Padding(top: 2), SourceMark(place.Source, known: false, palette, 22) },
                new Column(Arrangement.SpacedBy(2))
                {
                    Modifier.Weight(1f),
                    ActivitySized(id + ".title", title, ActivityLabelSize, palette.SecondaryText),
                    ActivitySized(id + ".sentence", WholeWords(place.Sentence), two ? 32 : 26, palette.Text, FontWeight.ExtraBold),
                    // Korean is taller than Latin: the line has room for both, so the meaning moves nothing when it comes.
                    new Box
                    {
                        Modifier.HeightIn(min: (float)(ActivityDp(18) * 1.5)),
                        ActivitySized(id + ".meaning", meaning, 18, place.Meaning is not null ? palette.Text : waits ? palette.SecondaryText : palette.PrimaryText),
                    },
                },
            },
            new HorizontalDivider { Color = palette.Border },
        };
    }
}
