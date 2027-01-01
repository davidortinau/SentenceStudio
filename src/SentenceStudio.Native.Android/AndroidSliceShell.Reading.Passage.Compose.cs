using SentenceStudio.Shared.Reading;
using AndroidX.Compose;
using SentenceStudio.Native;

namespace SentenceStudio.Native.Android;

// The passage (iOS ReadingComponent.Passage): one list row per block. A section is a small
// label; a speaker's line has the name in a narrow column, which plays from the line; a
// paragraph has a play mark in its margin. Every word is a button. The translation is under
// the words on request: the target text is always drawn.
internal sealed partial class AndroidSliceShell
{
    /// <summary>The space between a block's edge and its content, inside the current line's card.</summary>
    private const int ReadingInset = 8;
    private const int ReadingQuoteIndent = 20;

    private PathEffect? _readingDots;
    private float _readingDotsDensity;

    private ComposableNode ReadingBlock(NativeReadingBlock block, NativeReadingState state,
        AndroidVisualPalette palette, int gutter, int speakerWidth) =>
        block.Kind == ReadingBlockKind.Section
            ? ReadingSection(block, palette, gutter)
            : ReadingLine(block, state, palette, gutter, speakerWidth);

    private static ComposableNode ReadingSection(NativeReadingBlock block, AndroidVisualPalette palette, int gutter) =>
        new Text(block.Label.ToUpper(System.Globalization.CultureInfo.CurrentCulture))
        {
            Color = palette.SecondaryText,
            FontSize = new Sp(AndroidVisualTheme.CaptionSize),
            FontWeight = FontWeight.SemiBold,
            Modifier = Modifier.FillMaxWidth()
                .Padding(start: gutter + ReadingInset, end: gutter, top: block.Index == 0 ? 8 : 20, bottom: 4)
                .TestTag(block.AccessibilityId)
                .Semantics(semantics => semantics.Heading()),
        };

    // A speaker's line or a paragraph: what plays from it on the leading side, the words with
    // the translation under them, and the translation toggle on the trailing side.
    private ComposableNode ReadingLine(NativeReadingBlock block, NativeReadingState state,
        AndroidVisualPalette palette, int gutter, int speakerWidth)
    {
        var dialogue = block.Kind == ReadingBlockKind.Dialogue;
        var current = state.CurrentUnitIndex >= block.FirstUnit
            && state.CurrentUnitIndex < block.FirstUnit + block.UnitCount;
        var id = block.AccessibilityId;
        var blockIndex = block.Index;
        // The first line of text is centred on the 48 dp controls beside it.
        var lineBox = state.FontSize * ReadingLineHeight * Math.Max(WindowFontScale, 1f);
        var rowTop = (int)Math.Max(0, (AndroidReadingLayout.MinimumTouchDp - lineBox) / 2);
        var text = new Column(Arrangement.SpacedBy(2))
        {
            Modifier.Weight(1f).Padding(top: rowTop, bottom: rowTop),
            ReadingWords(block, state, palette, dialogue),
        };
        if (ReadingTranslation(block, palette) is { } translation)
            text.Add(translation);
        var row = new Row(Arrangement.SpacedBy(4), Alignment.Vertical.Top)
        {
            Modifier.FillMaxWidth()
                .Padding(start: ReadingInset + (block.IsQuote ? ReadingQuoteIndent : 0), end: ReadingInset,
                    top: 4, bottom: 4),
            dialogue
                ? ReadingSpeaker(block, state, palette, speakerWidth, current)
                : ReadingIconButton(id + ".play", Localize(NativeReadingText.PlayFromHere),
                    new Icon(Icons.Default.PlayArrow, null),
                    () => ReadingCommand((presenter, token) => presenter.PlayFromBlockAsync(blockIndex, token)),
                    state.CanNavigate, current ? palette.PrimaryText : palette.SecondaryText, palette, size: 20),
            text,
        };
        if (block.CanTranslate)
            row.Add(ReadingTranslateToggle(block, state, palette));
        // The speaker's line being played sits on a card; a paragraph marks its sentence instead.
        var modifier = Modifier.FillMaxWidth().Padding(horizontal: gutter);
        if (dialogue && current)
            modifier = modifier.Background(palette.Card, Shape.RoundedCorners(14));
        return new Box { modifier.TestTag(id), row };
    }

    // The speaker's name plays from the line.
    private ComposableNode ReadingSpeaker(NativeReadingBlock block, NativeReadingState state,
        AndroidVisualPalette palette, int width, bool current)
    {
        var blockIndex = block.Index;
        var label = $"{block.Label}, {Localize(NativeReadingText.PlayFromHere)}";
        var enabled = state.CanNavigate;
        var modifier = Modifier.Width(width).HeightIn(min: AndroidReadingLayout.MinimumTouchDp)
            .TestTag(block.AccessibilityId + ".label");
        if (enabled)
            modifier = modifier.Clickable(() =>
                ReadingCommand((presenter, token) => presenter.PlayFromBlockAsync(blockIndex, token)));
        modifier = modifier.Semantics(semantics =>
        {
            semantics.ContentDescription(label);
            semantics.Role(SemanticsRole.Button);
            semantics.Selected(current);
        });
        return new Box
        {
            modifier,
            new Text(block.Label)
            {
                Modifier = Modifier.Align(Alignment.CenterStart),
                Color = current ? palette.PrimaryText : palette.Text,
                FontSize = new Sp(14),
                FontWeight = FontWeight.SemiBold,
                MaxLines = 2,
                Overflow = TextOverflow.Ellipsis,
            },
        };
    }

    private ComposableNode ReadingTranslateToggle(NativeReadingBlock block, NativeReadingState state,
        AndroidVisualPalette palette)
    {
        var blockIndex = block.Index;
        var shown = block.Translation is not null;
        var label = $"{Localize(shown ? NativeReadingText.HideTranslation : NativeReadingText.ShowTranslation)}, {state.TranslationLanguageCode}";
        var toggle = new IconToggleButton(shown,
            _ => ReadingCommand((presenter, token) => presenter.ToggleBlockTranslationAsync(blockIndex, token)))
        {
            Modifier = Modifier.TestTag(block.AccessibilityId + ".translate")
                .Semantics(semantics => semantics.ContentDescription(label)),
        };
        toggle.Add(new Text(state.TranslationLanguageCode)
        {
            Color = shown ? palette.PrimaryText : palette.SecondaryText,
            FontSize = new Sp(AndroidVisualTheme.CaptionSize),
            FontWeight = FontWeight.SemiBold,
            MaxLines = 1,
        });
        return toggle;
    }

    private ComposableNode? ReadingTranslation(NativeReadingBlock block, AndroidVisualPalette palette)
    {
        if (block.Translation is not { } translation)
            return null;
        var id = block.AccessibilityId + ".translation";
        if (translation.Status == NativeReadingTranslationStatus.Loading)
        {
            var translating = Localize(NativeReadingText.Translating);
            return new Row(Arrangement.SpacedBy(6), Alignment.Vertical.CenterVertically)
            {
                Modifier.Padding(start: 3, bottom: 6).TestTag(id),
                new CircularProgressIndicator { Modifier = Modifier.Size(14) },
                Body(translating, palette, secondary: true),
            };
        }
        var value = translation.Status == NativeReadingTranslationStatus.Shown
            ? translation.Text : Localize(NativeReadingText.LineTranslationUnavailable);
        var text = Body(value, palette, secondary: true, Modifier.Padding(start: 3, bottom: 6).TestTag(id));
        text.FontSize = new Sp(15);
        return text;
    }

    /// <summary>A line of the text is this many times its size: the word, padded above and below.</summary>
    private const float ReadingLineHeight = 1.75f;

    // Every word in reading order in one wrapping row. A word carries the punctuation after it
    // and a gap for a following space; a double tap plays from its sentence.
    private ComposableNode ReadingWords(NativeReadingBlock block, NativeReadingState state,
        AndroidVisualPalette palette, bool dialogue)
    {
        var chunks = AndroidReadingLayout.Chunks(state, block);
        var size = state.FontSize;
        var gap = size * 0.2f;
        var selectedToken = state.WordPanel?.TokenId ?? -1;
        var selectedTint = palette.Primary.WithOpacity(0.3f);
        var dots = ReadingDots();
        var underline = palette.Success;
        var flow = new FlowRow { Modifier.FillMaxWidth().TestTag(block.AccessibilityId + ".words") };
        for (var index = 0; index < chunks.Length; index++)
        {
            var (word, label, space, sentence) = chunks[index];
            var vocabulary = word?.IsVocabulary == true;
            var selected = word is not null && word.Id == selectedToken;
            // A paragraph marks the sentence being played; a speaker's line is marked as a whole.
            var marked = !dialogue && sentence == state.CurrentSentenceIndex;
            var text = new Text(label)
            {
                Color = palette.Text,
                FontSize = new Sp(size),
                LineHeight = new Sp(size * ReadingLineHeight),
            };
            var inner = Modifier.Padding(horizontal: 3);
            if (vocabulary)
            {
                // A dotted line under the glyphs, which sit in the middle of the line's height.
                var fontSize = size;
                inner = inner.DrawBehind(scope =>
                {
                    var bounds = scope.Size;
                    var pixels = fontSize * _readingDotsDensity * Math.Max(WindowFontScale, 1f);
                    var y = Math.Min(bounds.Height - 1, bounds.Height / 2 + pixels * 0.62f);
                    scope.DrawLine(underline, new Offset(0, y), new Offset(bounds.Width, y), dots,
                        strokeWidth: 1.5f * _readingDotsDensity);
                });
            }
            var modifier = Modifier.Companion;
            if (marked)
            {
                // The mark is one run across the sentence's words, rounded where it starts and ends.
                var first = index == 0 || chunks[index - 1].Sentence != sentence;
                var last = index == chunks.Length - 1 || chunks[index + 1].Sentence != sentence;
                modifier = modifier.Background(palette.Card,
                    Shape.RoundedCorners(first ? 6 : 0, last ? 6 : 0, last ? 6 : 0, first ? 6 : 0));
            }
            modifier = modifier.Padding(end: space ? gap : 0f);
            if (selected)
                modifier = modifier.Background(selectedTint, Shape.RoundedCorners(6));
            if (word is not null)
            {
                var tokenId = word.Id;
                var sentenceIndex = sentence;
                var description = vocabulary ? $"{word.Text}, {Localize(NativeReadingText.InYourVocab)}" : word.Text;
                modifier = Modifier.TestTag(word.AccessibilityId)
                    .CombinedClickable(
                        () => ReadingCommand((presenter, token) => presenter.TapWordAsync(tokenId, token)),
                        onDoubleClick: state.CanNavigate
                            ? () => ReadingCommand((presenter, token) => presenter.JumpToSentenceAsync(sentenceIndex, token))
                            : null)
                    .Semantics(semantics =>
                    {
                        semantics.ContentDescription(description);
                        semantics.Role(SemanticsRole.Button);
                        semantics.Selected(selected);
                    })
                    .Then(modifier);
            }
            text.Modifier = modifier.Then(inner);
            flow.Add(text);
        }
        return flow;
    }

    /// <summary>The dotted line under the learner's words, made once for the display's density.</summary>
    private PathEffect ReadingDots()
    {
        var density = activity.Resources?.DisplayMetrics?.Density ?? 1f;
        if (_readingDots is null || _readingDotsDensity != density)
        {
            _readingDots = PathEffect.Dash([2 * density, 3 * density]);
            _readingDotsDensity = density;
        }
        return _readingDots;
    }
}
