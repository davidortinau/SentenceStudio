using Microsoft.SwiftUI.Elements;
using SentenceStudio.Native.iOS.Controls;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Services.DailyReview;

namespace SentenceStudio.Native.iOS.Views.Activities;

/// <summary>
/// "You again": a word and the sentences it was met in, before the learner writes one with it. What a
/// sentence means comes only when it is asked for, in the place kept for it, so nothing moves.
/// </summary>
internal sealed partial class DailyReviewComponent
{
    private const double LaterWidth = 150;

    private Element AgainLayout(NativeDailyReviewState state, DailyReviewStep step, AppStyle style)
    {
        var two = _screen.TwoPanes(style);
        var scale = Math.Min(style.TextScale, 1.5);
        List<Element> top =
        [
            .. Notices(state, style),
            Progress(state, style, bare: true),
            new Text(NativeDailyReviewAccess.Again) { Value = _text["DailyReview_Again"] }
                .Font(style.SizedFont(60 * Math.Min(style.TextScale, 1.2), 700, heading: style.Appearance.Selection.ThemeId == "moeum"))
                .ForegroundStyle(AppColors.Text.ToColor())
                .AccessibilityAddTraits(AccessibilityTraits.IsHeader),
        ];
        List<Element> word =
        [
            Parts(style).Word(NativeDailyReviewAccess.Prompt, step.Word, two ? 68 : 72, _screen.SubjectWidth(style), SquareTone.Plain, step.Word),
            style.Sized(NativeDailyReviewAccess.Hint, step.Meaning, (two ? 20 : 19) * style.TextScale),
        ];
        var met = style.Sized(NativeDailyReviewAccess.Instruction, _text.Format("DailyReview_AgainMet", step.PlaceCount), 18 * style.TextScale, color: AppColors.Secondary);
        List<Element> places = [.. step.Places.Select((place, index) => Place(state, place, index, two, scale, style))];
        var use = Primary(NativeDailyReviewAccess.UseIt, _text["DailyReview_UseIt"], () => Fire(_presenter.UseInSentenceAsync), style);
        Element later = style.Button(NativeDailyReviewAccess.Later, _text["DailyReview_Later"], () => Fire(_presenter.LaterAsync), AppButtonRole.Secondary, fullWidth: true);
        Element[] buttons = two && style.TextScale <= NativeAdaptiveLayout.ActivitySideBySideMaxTextScale
            ? [new HStack(NativeDailyReviewAccess.Action + ".again") { Spacing = LayoutMetrics.ItemGap, Children = [later.Frame(width: LaterWidth), use] }] : [use, later];
        return two ? _screen.Practice(top, word, places, [met], buttons, style)
            : _screen.Practice([.. top, .. word], [], places, [met], buttons, style);
    }

    private Element Place(NativeDailyReviewState state, DailyReviewPlace place, int index, bool two, double scale, AppStyle style)
    {
        var id = $"{NativeDailyReviewAccess.Place}.{index}";
        var waits = state.TranslatingPlace == index;
        Element meaning = place.Meaning is { } said ? style.Sized(id + ".meaning", said, 18 * style.TextScale)
            : style.Sized(id + ".meaning", _text[waits ? "DailyReview_Translating" : "DailyReview_ShowTranslation"], 18 * style.TextScale,
                color: waits ? AppColors.Secondary : AppColors.PrimaryText);
        Element row = new HStack(id + ".row")
        {
            Spacing = 16,
            Alignment = VerticalAlignment.Top,
            Children =
            [
                ((Element)AppSourceMark.Sign(id + ".ring", style.Appearance.Source(place.Source), known: false, 24 * scale)).Padding(new EdgeInsets(2, 0, 0, 0)),
                new VStack(id + ".lines")
                {
                    Spacing = 2,
                    Alignment = HorizontalAlignment.Leading,
                    Children =
                    [
                        style.Sized(id + ".title", place.Title.Length > 0 ? place.Title : _text["NativeResources_Untitled"], LabelSize * style.TextScale, color: AppColors.Secondary),
                        style.Sized(id + ".sentence", place.Sentence, (two ? 32 : 26) * scale, 800, speechLanguage: Speech),
                        meaning,
                    ],
                }.Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading),
            ],
        }.Padding(new EdgeInsets(two ? 16 : 14, 0, two ? 16 : 14, 0)).ContentShape(Shape.Rectangle);
        Element line = new VStack(id + ".line") { Spacing = 0, Children = [] }.Frame(height: 1).Frame(maxWidth: double.PositiveInfinity)
            .Background(Shape.Rectangle.Fill(AppColors.Border.ToColor()));
        // The whole row is the button until the meaning is there; then it is text to read.
        return new VStack(id + ".place")
        {
            Spacing = 0,
            Children =
            [
                place.Meaning is null ? new ActionButton(id)
                {
                    Style = "plain", FlexibleWidth = true, IsEnabled = state.TranslatingPlace is null,
                    AccessibilityText = $"{place.Title}, {place.Sentence} {_text[waits ? "DailyReview_Translating" : "DailyReview_ShowTranslation"]}",
                    Action = () => Fire(token => _presenter.TranslatePlaceAsync(index, token)), Children = [row],
                } : row.AccessibilityElement(AccessibilityChildBehavior.Combine).AccessibilityIdentifier(id),
                line,
            ],
        };
    }
}
