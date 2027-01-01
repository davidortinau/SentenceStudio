using AndroidX.Compose;
using SentenceStudio.Native;
using SentenceStudio.Shared.Models;
using ComposeScrollState = AndroidX.Compose.ScrollState;

namespace SentenceStudio.Native.Android;

// The word panel (iOS ReadingComponent.WordPanel): one word with its meaning, the sentence it
// came from, Hear it and whether it is the learner's. Beside the text it has a hint while no
// word is chosen and the words looked up this visit under it; as a bottom sheet it is only the
// word, and the text above it is not dimmed and still takes taps.
internal sealed partial class AndroidSliceShell
{
    /// <param name="frame">Its size where it is not a side column (under the text on a tabletop); else <paramref name="width"/> by the full height.</param>
    private ComposableNode ReadingSidePanel(NativeReadingState state, AndroidVisualPalette palette,
        ComposeScrollState scroll, int width, Modifier? frame = null)
    {
        var column = new Column(Arrangement.SpacedBy(8))
        {
            (frame ?? Modifier.Width(width).FillMaxHeight()).VerticalScroll(scroll)
                .Padding(start: 4, end: AndroidVisualTheme.PagePadding, top: 8, bottom: 16)
                .TestTag("native.reading.side"),
        };
        if (state.WordPanel is { } panel)
        {
            var card = new Surface
            {
                Shape = Shape.RoundedCorners(16),
                Color = palette.Card,
                Modifier = Modifier.FillMaxWidth().TestTag(NativeReadingAccess.WordPanel),
            };
            var rows = new Column(Arrangement.SpacedBy(10))
            {
                Modifier.FillMaxWidth().Padding(start: 16, end: 8, top: 12, bottom: 16),
            };
            foreach (var row in ReadingWordRows(panel, state, palette, stacked: true))
                rows.Add(row);
            card.Add(rows);
            column.Add(card);
        }
        else
        {
            var hint = new Surface
            {
                Shape = Shape.RoundedCorners(16),
                Color = palette.Background,
                Modifier = Modifier.FillMaxWidth().Border(1, palette.Border, 16)
                    .TestTag(NativeReadingAccess.WordPanelHint),
            };
            hint.Add(Body(Localize(state.HasDialogue ? NativeReadingText.PanelHintDialogue : NativeReadingText.PanelHintProse),
                palette, secondary: true, Modifier.Padding(16)));
            column.Add(hint);
        }
        column.Add(ReadingCaption(Localize(NativeReadingText.LookedUpThisSession), palette,
            Modifier.Padding(start: 4, end: 4, top: 8).TestTag(NativeReadingAccess.Lookups + ".title")));
        column.Add(ReadingLookups(state, palette));
        return column;
    }

    // The words looked up this visit, newest first; choosing one shows it again.
    private ComposableNode ReadingLookups(NativeReadingState state, AndroidVisualPalette palette)
    {
        var lookups = state.Lookups.IsDefault ? [] : state.Lookups;
        var rows = new Column
        {
            Modifier.FillMaxWidth().Padding(horizontal: 16),
        };
        if (lookups.Length == 0)
            rows.Add(Body(Localize(NativeReadingText.NothingYet), palette, secondary: true,
                Modifier.HeightIn(min: AndroidReadingLayout.MinimumTouchDp).Padding(vertical: 14)
                    .TestTag(NativeReadingAccess.Lookups + ".empty")));
        for (var index = 0; index < lookups.Length; index++)
        {
            var position = index;
            var lookup = lookups[index];
            var id = $"{NativeReadingAccess.Lookup}.{index}";
            if (index > 0)
                rows.Add(new HorizontalDivider { Color = palette.Border });
            var label = $"{lookup.Word}, {ReadingMeaning(lookup.Definition)}";
            var word = new Text(lookup.Word)
            {
                Color = palette.Text,
                FontSize = new Sp(16),
                FontWeight = FontWeight.SemiBold,
                MaxLines = 1,
            };
            var meaning = Body(ReadingMeaning(lookup.Definition), palette, secondary: true, Modifier.Weight(1f));
            meaning.MaxLines = 1;
            meaning.Overflow = TextOverflow.Ellipsis;
            rows.Add(new Row(Arrangement.SpacedBy(8), Alignment.Vertical.CenterVertically)
            {
                Modifier.FillMaxWidth().HeightIn(min: AndroidReadingLayout.MinimumTouchDp)
                    .TestTag(id)
                    .Clickable(() => ReadingCommand((presenter, token) => presenter.SelectLookupAsync(position, token)))
                    .Semantics(semantics =>
                    {
                        semantics.ContentDescription(label);
                        semantics.Role(SemanticsRole.Button);
                    }),
                word,
                meaning,
            });
        }
        var card = new Surface
        {
            Shape = Shape.RoundedCorners(16),
            Color = palette.Card,
            Modifier = Modifier.FillMaxWidth().TestTag(NativeReadingAccess.Lookups),
        };
        card.Add(rows);
        return card;
    }

    /// <summary>
    /// The same word in a standard bottom sheet when there is no side panel: no scrim, at most half the window
    /// tall, scrolling on its own. Back or the close button closes it.
    /// </summary>
    private ComposableNode ReadingWordSheet(NativeReadingWordPanel panel, NativeReadingState state,
        AndroidVisualPalette palette, ComposeScrollState scroll)
    {
        var sheet = new Surface
        {
            Shape = Shape.RoundedCorners(28, 28, 0, 0),
            Color = palette.Card,
            Modifier = Modifier.FillMaxWidth()
                .HeightIn(max: (int)(WindowHeightDp * AndroidReadingLayout.SheetMaxHeightShare))
                .TestTag(NativeReadingAccess.WordPanel),
        };
        var rows = new Column(Arrangement.SpacedBy(10))
        {
            Modifier.FillMaxWidth().VerticalScroll(scroll).Padding(start: 16, end: 8, top: 8, bottom: 16),
            // The Material drag handle, drawn only: the sheet closes with its button or Back.
            new Box
            {
                Modifier.Align(Alignment.Horizontal.CenterHorizontally).Size(32, 4)
                    .Background(palette.SecondaryText.WithOpacity(0.4f), Shape.RoundedCorners(2)),
            },
        };
        foreach (var row in ReadingWordRows(panel, state, palette, stacked: false))
            rows.Add(row);
        sheet.Add(rows);
        return sheet;
    }

    private static string ReadingMeaning(string definition) =>
        definition == NativeReadingPresenter.TranslationUnavailableMarker
            ? Localize(NativeReadingText.TranslationUnavailable) : definition;

    private static Text ReadingCaption(string value, AndroidVisualPalette palette, Modifier modifier) =>
        new(value.ToUpper(System.Globalization.CultureInfo.CurrentCulture))
        {
            Color = palette.SecondaryText,
            FontSize = new Sp(AndroidVisualTheme.CaptionSize),
            FontWeight = FontWeight.SemiBold,
            Modifier = modifier,
        };

    private List<ComposableNode> ReadingWordRows(NativeReadingWordPanel panel, NativeReadingState state,
        AndroidVisualPalette palette, bool stacked)
    {
        var closeLabel = Localize(NativeReadingText.Close);
        var title = new Text(panel.Word)
        {
            Color = palette.Text,
            FontSize = new Sp(26),
            FontWeight = FontWeight.SemiBold,
            Modifier = Modifier.Weight(1f).TestTag(NativeReadingAccess.WordPanelWord)
                .Semantics(semantics => semantics.Heading()),
        };
        var rows = new List<ComposableNode>
        {
            new Row(Arrangement.SpacedBy(8), Alignment.Vertical.CenterVertically)
            {
                Modifier.FillMaxWidth(),
                title,
                ReadingIconButton(NativeReadingAccess.WordPanelClose, closeLabel, new Icon(Icons.Default.Close, null),
                    () => ReadingCommand((presenter, token) => presenter.CloseWordPanelAsync(token)),
                    enabled: true, palette.SecondaryText, palette),
            },
        };
        if (panel.IsTranslating)
            rows.Add(new Row(Arrangement.SpacedBy(8), Alignment.Vertical.CenterVertically)
            {
                Modifier.TestTag(NativeReadingAccess.WordPanelLookingUp),
                new CircularProgressIndicator { Modifier = Modifier.Size(18) },
                Body(Localize(NativeReadingText.LookingUp), palette, secondary: true),
            });
        else if (!string.IsNullOrEmpty(panel.Definition))
            rows.Add(Body(ReadingMeaning(panel.Definition), palette,
                modifier: Modifier.Padding(end: 8).TestTag(NativeReadingAccess.WordPanelDefinition)));
        if (panel.Context.Length > 0)
        {
            var context = new Column(Arrangement.SpacedBy(2))
            {
                Modifier.FillMaxWidth().Padding(start: 12, end: 8, top: 4, bottom: 4),
                ReadingCaption(Localize(NativeReadingText.InThisText), palette,
                    Modifier.TestTag(NativeReadingAccess.WordPanelContext + ".title")),
                Body(panel.Context, palette, modifier: Modifier.TestTag(NativeReadingAccess.WordPanelContext)),
            };
            if (panel.ContextTranslation.Length > 0)
                context.Add(Body(panel.ContextTranslation, palette, secondary: true,
                    Modifier.TestTag(NativeReadingAccess.WordPanelContextTranslation)));
            rows.Add(context);
        }
        var actions = new List<ComposableNode>();
        if (panel.CanHear)
        {
            var hearLabel = Localize(NativeReadingText.HearIt);
            var hear = new OutlinedButton(
                () => ReadingCommand((presenter, token) => presenter.HearWordAsync(token)),
                enabled: !panel.IsSpeaking)
            {
                Modifier = ReadingActionWidth(stacked).HeightIn(min: AndroidReadingLayout.MinimumTouchDp)
                    .TestTag(NativeReadingAccess.WordPanelHear)
                    .Semantics(semantics => semantics.ContentDescription(hearLabel)),
            };
            hear.Add(new Row(Arrangement.SpacedBy(8), Alignment.Vertical.CenterVertically)
            {
                new Icon(Resource.Drawable.ic_volume_up, null) { Modifier = Modifier.Size(18), Tint = palette.PrimaryText },
                new Text(hearLabel) { MaxLines = 1 },
            });
            actions.Add(hear);
        }
        if (panel.IsInVocabulary)
        {
            // The learner's word: its stage, or only that it is theirs when the stage is not known.
            var stage = Localize(panel.Stage switch
            {
                VocabularyStage.New => NativeReadingText.StageNew,
                VocabularyStage.Learning => NativeReadingText.StageLearning,
                VocabularyStage.Known => NativeReadingText.StageKnown,
                _ => NativeReadingText.InYourVocab,
            });
            var chip = new Surface
            {
                Shape = Shape.RoundedCorners(12),
                Color = palette.Card,
                Modifier = ReadingActionWidth(stacked).HeightIn(min: AndroidReadingLayout.MinimumTouchDp)
                    .Border(1, palette.Border, 12)
                    .TestTag(NativeReadingAccess.WordPanelInVocabulary)
                    .Semantics(semantics => semantics.ContentDescription(stage)),
            };
            var stageText = new Text(stage)
            {
                Color = palette.Success,
                FontSize = new Sp(14),
                FontWeight = FontWeight.SemiBold,
                MaxLines = 1,
                Modifier = Modifier.TestTag(NativeReadingAccess.WordPanelStage),
            };
            chip.Add(new Row(Arrangement.Center, Alignment.Vertical.CenterVertically)
            {
                Modifier.HeightIn(min: AndroidReadingLayout.MinimumTouchDp).Padding(horizontal: 12),
                new Icon(Icons.Default.Check, null) { Modifier = Modifier.Padding(end: 6).Size(16), Tint = palette.Success },
                stageText,
            });
            actions.Add(chip);
        }
        else if (panel.IsSaving)
            actions.Add(new Row(Arrangement.SpacedBy(8), Alignment.Vertical.CenterVertically)
            {
                ReadingActionWidth(stacked).HeightIn(min: AndroidReadingLayout.MinimumTouchDp)
                    .TestTag(NativeReadingAccess.WordPanelSaving),
                new CircularProgressIndicator { Modifier = Modifier.Size(18) },
                Body(Localize(NativeReadingText.Saving), palette),
            });
        else if (panel.CanSave)
        {
            var save = new AndroidX.Compose.Button(() => ReadingCommand((presenter, token) => presenter.SaveWordAsync(token)))
            {
                Modifier = ReadingActionWidth(stacked).HeightIn(min: AndroidReadingLayout.MinimumTouchDp)
                    .TestTag(NativeReadingAccess.WordPanelSave),
            };
            save.Add(new Text(Localize(NativeReadingText.RememberThisWord)) { MaxLines = 1 });
            actions.Add(Filled(save));
        }
        // Beside the text the panel is narrow: the actions are one above the other there.
        if (actions.Count > 0)
        {
            ComposableContainer group = stacked
                ? new Column(Arrangement.SpacedBy(8)) { Modifier.FillMaxWidth().Padding(end: 8) }
                : new Row(Arrangement.SpacedBy(8), Alignment.Vertical.CenterVertically) { Modifier.FillMaxWidth().Padding(end: 8) };
            foreach (var action in actions)
                group.Add(action);
            rows.Add(group);
        }
        return rows;
    }

    private static Modifier ReadingActionWidth(bool stacked) =>
        stacked ? Modifier.FillMaxWidth() : Modifier.Weight(1f);
}
