using Microsoft.SwiftUI.Elements;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.iOS.Views.Activities;

// The word panel: one word with its meaning, the sentence it came from, "Hear it" and whether it
// is the learner's. Beside the text it has a hint while no word is chosen and the words looked
// up this visit under it; as a sheet it is only the word.
internal sealed partial class ReadingComponent
{
    // The second column at regular width. It scrolls on its own and never covers the text.
    private Element SidePanel(NativeReadingState state, AppStyle style, double gutter, double leading)
    {
        var rows = new List<Element>
        {
            state.WordPanel is { } panel
                ? new Surface(NativeReadingAccess.WordPanel)
                {
                    Spacing = 10,
                    FlexibleWidth = true,
                    PaddingTop = 12,
                    PaddingBottom = 16,
                    PaddingLeading = 16,
                    PaddingTrailing = 8,
                    CornerRadius = 16,
                    FillLight = AppColors.Card.Light,
                    FillDark = AppColors.Card.Dark,
                    Children = [.. WordRows(panel, state, style, stacked: true)],
                }
                : new Surface(NativeReadingAccess.WordPanelHint)
                {
                    FlexibleWidth = true,
                    PaddingTop = 16,
                    PaddingBottom = 16,
                    PaddingLeading = 16,
                    PaddingTrailing = 16,
                    CornerRadius = 16,
                    BorderLight = AppColors.Border.Light,
                    BorderDark = AppColors.Border.Dark,
                    BorderWidth = 1,
                    Children = [style.Text(NativeReadingAccess.WordPanelHint + ".text",
                        Text(state.HasDialogue ? NativeReadingText.PanelHintDialogue : NativeReadingText.PanelHintProse),
                        TextRole.Body2, AppTextTone.Secondary)],
                },
            ((Element)style.Text(NativeReadingAccess.Lookups + ".title", Text(NativeReadingText.LookedUpThisSession),
                TextRole.Caption1, AppTextTone.Secondary, weight: 600))
                .TextCase(TextCase.Uppercase).Kerning(0.6).Padding(new EdgeInsets(8, 4, 0, 4)),
            Lookups(state, style),
        };
        return new Scroll("native.reading.side")
        {
            TabBarHidden = true,
            Padding = 0,
            BackgroundLight = AppColors.Page.Light,
            BackgroundDark = AppColors.Page.Dark,
            Children = [new Surface("native.reading.side.rows")
            {
                Spacing = 8,
                FlexibleWidth = true,
                PaddingTop = 8,
                PaddingBottom = 16,
                PaddingLeading = leading,
                PaddingTrailing = gutter,
                Children = [.. rows],
            }],
        }.Frame(maxWidth: double.PositiveInfinity);
    }

    // The words looked up this visit, newest first; choosing one shows it again.
    private Element Lookups(NativeReadingState state, AppStyle style)
    {
        var lookups = state.Lookups.IsDefault ? [] : state.Lookups;
        var rows = new List<Element>();
        if (lookups.Length == 0)
            rows.Add(((Element)style.Text(NativeReadingAccess.Lookups + ".empty", Text(NativeReadingText.NothingYet),
                TextRole.Body2, AppTextTone.Secondary))
                .Frame(maxWidth: double.PositiveInfinity, minHeight: TouchTarget, alignment: Alignment.Leading));
        for (var index = 0; index < lookups.Length; index++)
        {
            var position = index;
            var lookup = lookups[index];
            var id = $"{NativeReadingAccess.Lookup}.{index}";
            if (index > 0)
                rows.Add(new Divider(id + ".divider"));
            rows.Add(new ActionButton(id)
            {
                Style = "plain",
                AccessibilityText = $"{lookup.Word}, {lookup.Definition}",
                Action = () => Fire(token => _presenter.SelectLookupAsync(position, token)),
                Children = [new HStack(id + ".row")
                {
                    Alignment = VerticalAlignment.FirstTextBaseline,
                    Spacing = 8,
                    Children =
                    [
                        style.Text(id + ".word", lookup.Word, TextRole.Body1Strong, lineLimit: 1,
                            speechLanguage: state.PassageLanguageTag ?? string.Empty),
                        style.Text(id + ".definition", Meaning(lookup.Definition), TextRole.Body2,
                            AppTextTone.Secondary, lineLimit: 1),
                    ],
                }.Frame(maxWidth: double.PositiveInfinity, minHeight: TouchTarget, alignment: Alignment.Leading)
                    .ContentShape(Shape.Rectangle)],
            });
        }
        return new Surface(NativeReadingAccess.Lookups)
        {
            FlexibleWidth = true,
            PaddingLeading = 16,
            PaddingTrailing = 16,
            CornerRadius = 16,
            FillLight = AppColors.Card.Light,
            FillDark = AppColors.Card.Dark,
            Children = [.. rows],
        };
    }

    // The same word over the bottom of the text at compact width, no taller than its content.
    // The text above it is not dimmed and still takes taps, so another word can be chosen.
    private Element WordSheet(NativeReadingWordPanel panel, NativeReadingState state, AppStyle style) =>
        ((Element)new Scroll(NativeReadingAccess.WordPanel)
        {
            Padding = 0,
            BackgroundLight = AppColors.Card.Light,
            BackgroundDark = AppColors.Card.Dark,
            Children = [((Element)new Surface("native.reading.word.rows")
            {
                Spacing = 10,
                FlexibleWidth = true,
                PaddingTop = 20,
                PaddingBottom = 16,
                PaddingLeading = 16,
                PaddingTrailing = 8,
                Children = [.. WordRows(panel, state, style, stacked: false)],
            }).OnGeometryChange(size => Measured(ref _sheetHeight, size.Height))],
        }).PresentationBackgroundInteraction(PresentationBackgroundInteraction.Enabled)
            // A phone on its side has a compact height, where a sheet would otherwise cover the
            // whole screen and hide the text the word is in.
            .PresentationCompactAdaptation(PresentationAdaptation.None);

    private static string Meaning(string definition) =>
        definition == NativeReadingPresenter.TranslationUnavailableMarker
            ? Text(NativeReadingText.TranslationUnavailable) : definition;

    private List<Element> WordRows(NativeReadingWordPanel panel, NativeReadingState state, AppStyle style,
        bool stacked)
    {
        var speech = state.PassageLanguageTag ?? string.Empty;
        var rows = new List<Element>
        {
            new HStack("native.reading.word.header")
            {
                Alignment = VerticalAlignment.Top,
                Children =
                [
                    ((Element)style.Text(NativeReadingAccess.WordPanelWord, panel.Word, TextRole.Title1, heading: true,
                        speechLanguage: speech))
                        .Frame(maxWidth: double.PositiveInfinity, minHeight: TouchTarget, alignment: Alignment.Leading),
                    IconButton(NativeReadingAccess.WordPanelClose, "xmark", Text(NativeReadingText.Close),
                        () => Fire(_presenter.CloseWordPanelAsync), color: AppColors.Secondary),
                ],
            },
        };
        if (panel.IsTranslating)
            rows.Add(new HStack(NativeReadingAccess.WordPanelLookingUp)
            {
                Spacing = 8,
                Children =
                [
                    new Progress("native.reading.word.looking.spinner")
                    {
                        Title = string.Empty,
                        AccessibilityText = Text(NativeReadingText.LookingUp),
                    },
                    style.Text("native.reading.word.looking.text", Text(NativeReadingText.LookingUp),
                        TextRole.Body2, AppTextTone.Secondary),
                ],
            });
        else if (!string.IsNullOrEmpty(panel.Definition))
            rows.Add(((Element)style.Text(NativeReadingAccess.WordPanelDefinition, Meaning(panel.Definition),
                TextRole.Body1)).Padding(new EdgeInsets(0, 0, 0, 8)));
        if (panel.Context.Length > 0)
        {
            var context = new List<Element>
            {
                ((Element)style.Text(NativeReadingAccess.WordPanelContext + ".title",
                    Text(NativeReadingText.InThisText), TextRole.Caption1, AppTextTone.Secondary, weight: 600))
                    .TextCase(TextCase.Uppercase).Kerning(0.6),
                style.Text(NativeReadingAccess.WordPanelContext, panel.Context, TextRole.Body1,
                    speechLanguage: speech),
            };
            if (panel.ContextTranslation.Length > 0)
                context.Add(style.Text(NativeReadingAccess.WordPanelContextTranslation, panel.ContextTranslation,
                    TextRole.Body2, AppTextTone.Secondary));
            rows.Add(new VStack("native.reading.word.context")
            {
                Alignment = HorizontalAlignment.Leading,
                Spacing = 2,
                Children = [.. context],
            }.Padding(new EdgeInsets(4, 12, 4, 8)));
        }
        var actions = new List<Element>();
        if (panel.CanHear)
            actions.Add(new ActionButton(NativeReadingAccess.WordPanelHear)
            {
                Style = "bordered",
                Title = Text(NativeReadingText.HearIt),
                Symbol = "speaker.wave.2",
                FullWidth = stacked,
                IsEnabled = !panel.IsSpeaking,
                MinHeight = BorderedLabelHeight,
                TintLight = AppColors.PrimaryText.Light,
                TintDark = AppColors.PrimaryText.Dark,
                Action = () => Fire(_presenter.HearWordAsync),
            });
        if (panel.IsInVocabulary)
        {
            // The learner's word: its stage, or only that it is theirs when the stage is not known.
            var stage = Text(panel.Stage switch
            {
                VocabularyStage.New => NativeReadingText.StageNew,
                VocabularyStage.Learning => NativeReadingText.StageLearning,
                VocabularyStage.Known => NativeReadingText.StageKnown,
                _ => NativeReadingText.InYourVocab,
            });
            actions.Add(new Surface(NativeReadingAccess.WordPanelInVocabulary)
            {
                Axis = "horizontal",
                Spacing = 6,
                FlexibleWidth = true,
                FrameAlignment = "center",
                MinHeight = TouchTarget,
                PaddingLeading = 12,
                PaddingTrailing = 12,
                CornerRadius = 12,
                BorderLight = AppColors.Border.Light,
                BorderDark = AppColors.Border.Dark,
                BorderWidth = 1,
                AccessibilityText = stage,
                Children =
                [
                    new AppSymbol("native.reading.word.vocab.symbol")
                    {
                        Name = "checkmark",
                        ColorLight = AppColors.Success.Light,
                        ColorDark = AppColors.Success.Dark,
                        ImageScale = "small",
                        AccessibilityHidden = true,
                    },
                    style.Text(NativeReadingAccess.WordPanelStage, stage, TextRole.SmallStrong,
                        AppTextTone.Success, lineLimit: 1),
                ],
            });
        }
        else if (panel.IsSaving)
            actions.Add(new HStack(NativeReadingAccess.WordPanelSaving)
            {
                Spacing = 8,
                Children =
                [
                    new Progress("native.reading.word.saving.spinner")
                    {
                        Title = string.Empty,
                        AccessibilityText = Text(NativeReadingText.Saving),
                    },
                    style.Text("native.reading.word.saving.text", Text(NativeReadingText.Saving), TextRole.Body2),
                ],
            }.Frame(maxWidth: double.PositiveInfinity, minHeight: TouchTarget));
        else if (panel.CanSave)
            actions.Add(new ActionButton(NativeReadingAccess.WordPanelSave)
            {
                Style = "borderedProminent",
                Title = Text(NativeReadingText.RememberThisWord),
                FullWidth = true,
                MinHeight = BorderedLabelHeight,
                TintLight = AppColors.Primary.Light,
                TintDark = AppColors.Primary.Dark,
                ForegroundLight = AppColors.OnPrimary.Light,
                ForegroundDark = AppColors.OnPrimary.Dark,
                Action = () => Fire(_presenter.SaveWordAsync),
            });
        // Beside the text the panel is narrow: the two actions are one above the other there.
        if (actions.Count > 0)
            rows.Add((stacked
                ? (Element)new VStack("native.reading.word.actions") { Spacing = 8, Children = [.. actions] }
                : new HStack("native.reading.word.actions") { Spacing = 8, Children = [.. actions] })
                .Padding(new EdgeInsets(0, 0, 0, 8)));
        return rows;
    }
}
