using SentenceStudio.Shared.Reading;
using Microsoft.SwiftUI.Elements;
using SentenceStudio.Native.iOS.Styling;

namespace SentenceStudio.Native.iOS.Views.Activities;

// The passage: one element per block. A section is a small label; a speaker's line has the name
// in a narrow column; a paragraph has a play mark in its margin. Every word is a button.
internal sealed partial class ReadingComponent
{
    private static readonly char[] Whitespace = [' ', '\t', '\n', '\r', ' ', '　'];
    /// <summary>The space between a block's edge and its content, inside the current line's card.</summary>
    private const double InsetInBlock = 8;
    private const double QuoteIndent = 20;

    /// <summary>A word as drawn: the punctuation around it travels with it, and a gap follows when a space did.</summary>
    private readonly record struct Chunk(NativeReadingToken? Word, string Text, bool Space, int Sentence);

    /// <summary>The sizes one passage's blocks share.</summary>
    private readonly record struct PassageMetrics(double Size, double Pad, double LineBox, double RowTop,
        double SpeakerWidth, double Gutter);

    private Element[] Blocks(NativeReadingState state, AppStyle style, double gutter)
    {
        if (state.Blocks.IsDefaultOrEmpty)
            return [((Element)style.Text(NativeReadingAccess.Empty, Text(NativeReadingText.NoContent),
                TextRole.Body1, AppTextTone.Secondary)).Padding(new EdgeInsets(16, gutter + InsetInBlock, 16, gutter))];
        var size = (double)state.FontSize;
        // A line of text is 1.75 times its size: the word's own height, padded above and below.
        var pad = size * 0.375;
        var lineBox = size + pad * 2;
        // A block's side controls are 44 points tall; the first line of text is centred on them.
        var rowTop = Math.Max(0, (TouchTarget - lineBox) / 2);
        // The names, the section titles and the line controls follow the system text size up to
        // its largest standard size; the text itself has the size the learner set here.
        var chrome = ControlStyle(style);
        var nameScale = LayoutMetrics.DynamicTypeScale(chrome.DynamicType);
        var longest = state.Blocks.Where(block => block.Kind == ReadingBlockKind.Dialogue)
            .Select(block => SpeakerWidth(block.Label) * nameScale).DefaultIfEmpty(TouchTarget).Max();
        var metrics = new PassageMetrics(size, pad, lineBox, rowTop,
            Math.Clamp(longest, TouchTarget, 104 * nameScale), gutter);
        var blocks = new Element[state.Blocks.Length];
        for (var index = 0; index < blocks.Length; index++)
        {
            var block = state.Blocks[index];
            blocks[index] = block.Kind == ReadingBlockKind.Section
                ? Section(block, chrome, metrics)
                : Line(block, state, chrome, style, metrics);
        }
        return blocks;
    }

    // Hangul and other wide letters take a full em of the name's size; Latin letters about half.
    private static double SpeakerWidth(string label) =>
        label.Sum(character => character > '⹿' ? 14.0 : 8.0) + 8;

    private static Element Section(NativeReadingBlock block, AppStyle style, PassageMetrics metrics) =>
        ((Element)style.Text(block.AccessibilityId + ".label", block.Label, TextRole.Caption1,
            AppTextTone.Secondary, weight: 600))
        .TextCase(TextCase.Uppercase)
        .Kerning(0.6)
        .Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading)
        .Padding(new EdgeInsets(block.Index == 0 ? 8 : 20, metrics.Gutter + InsetInBlock, 4, metrics.Gutter))
        .AccessibilityIdentifier(block.AccessibilityId);

    // A speaker's line or a paragraph: what plays from it on the leading side, the words with the
    // translation under them, and the translation toggle on the trailing side.
    private Element Line(NativeReadingBlock block, NativeReadingState state, AppStyle chrome, AppStyle style,
        PassageMetrics metrics)
    {
        var dialogue = block.Kind == ReadingBlockKind.Dialogue;
        var current = state.CurrentUnitIndex >= block.FirstUnit
            && state.CurrentUnitIndex < block.FirstUnit + block.UnitCount;
        var id = block.AccessibilityId;
        var blockIndex = block.Index;
        var text = new List<Element> { Words(block, state, style, metrics, dialogue) };
        if (Translation(block, style) is { } translation)
            text.Add(translation);
        var row = new List<Element>
        {
            dialogue ? Speaker(block, state, chrome, metrics, current)
                : ControlSized(PlayMark(block, state, current), style),
            new VStack(id + ".text")
            {
                Alignment = HorizontalAlignment.Leading,
                Spacing = 2,
                Children = [.. text],
            }.Padding(new EdgeInsets(metrics.RowTop, 0, metrics.RowTop, 0))
                .Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading),
        };
        if (block.CanTranslate)
        {
            var shown = block.Translation is not null;
            var ink = shown ? AppColors.PrimaryText : AppColors.Secondary;
            row.Add(new ActionButton(id + ".translate")
            {
                Style = "plain",
                AccessibilityText = $"{Text(shown ? NativeReadingText.HideTranslation : NativeReadingText.ShowTranslation)}, {state.TranslationLanguageCode}",
                AccessibilitySelected = shown,
                Action = () => Fire(token => _presenter.ToggleBlockTranslationAsync(blockIndex, token)),
                Children = [((Element)chrome.Text(id + ".translate.label", state.TranslationLanguageCode,
                        TextRole.Caption1, color: ink, weight: 600, lineLimit: 1))
                    .Frame(minWidth: TouchTarget, minHeight: TouchTarget).ContentShape(Shape.Rectangle)],
            });
        }
        Element line = new HStack(id + ".row")
        {
            Alignment = VerticalAlignment.Top,
            Spacing = 4,
            Children = [.. row],
        }.Padding(new EdgeInsets(4, InsetInBlock + (block.IsQuote ? QuoteIndent : 0), 4, InsetInBlock));
        // The speaker's line being played sits on a card; a paragraph marks its sentence instead.
        if (dialogue && current)
            line = line.Background(Shape.RoundedRectangle(14).Fill(AppColors.Card.ToColor()));
        return line.Padding(new EdgeInsets(0, metrics.Gutter, 0, metrics.Gutter))
            .AccessibilityElement(AccessibilityChildBehavior.Contain).AccessibilityIdentifier(id);
    }

    // The speaker's name plays from the line.
    private Element Speaker(NativeReadingBlock block, NativeReadingState state, AppStyle style,
        PassageMetrics metrics, bool current)
    {
        var blockIndex = block.Index;
        var id = block.AccessibilityId + ".label";
        var name = ((Element)style.Text(id + ".name", block.Label, TextRole.Caption1,
                color: current ? AppColors.PrimaryText : AppColors.Text, weight: 600, lineLimit: 2,
                speechLanguage: state.PassageLanguageTag ?? string.Empty))
            .Frame(width: metrics.SpeakerWidth, alignment: Alignment.Leading)
            .Frame(minHeight: TouchTarget)
            .ContentShape(Shape.Rectangle);
        return new ActionButton(id)
        {
            Style = "plain",
            IsEnabled = state.CanNavigate,
            AccessibilityText = $"{block.Label}, {Text(NativeReadingText.PlayFromHere)}",
            AccessibilitySelected = current,
            Action = () => Fire(token => _presenter.PlayFromBlockAsync(blockIndex, token)),
            Children = [name],
        };
    }

    // A paragraph's play mark plays from its first sentence.
    private Element PlayMark(NativeReadingBlock block, NativeReadingState state, bool current)
    {
        var blockIndex = block.Index;
        return IconButton(block.AccessibilityId + ".play", "play.fill", Text(NativeReadingText.PlayFromHere),
            () => Fire(token => _presenter.PlayFromBlockAsync(blockIndex, token)), state.CanNavigate,
            current ? AppColors.PrimaryText : AppColors.Secondary, imageScale: "small");
    }

    private static Element? Translation(NativeReadingBlock block, AppStyle style)
    {
        if (block.Translation is not { } translation)
            return null;
        var id = block.AccessibilityId + ".translation";
        Element content = translation.Status switch
        {
            NativeReadingTranslationStatus.Shown =>
                style.Text(id, translation.Text, TextRole.Body2, AppTextTone.Secondary),
            NativeReadingTranslationStatus.Failed =>
                style.Text(id, Text(NativeReadingText.LineTranslationUnavailable), TextRole.Body2,
                    AppTextTone.Secondary),
            _ => new HStack(id)
            {
                Spacing = 6,
                Children =
                [
                    new Progress(id + ".spinner") { Title = string.Empty,
                        AccessibilityText = Text(NativeReadingText.Translating) },
                    style.Text(id + ".text", Text(NativeReadingText.Translating), TextRole.Body2,
                        AppTextTone.Secondary),
                ],
            },
        };
        return content.Padding(new EdgeInsets(0, 2, 6, 0));
    }

    // Every word in reading order in one wrapping group. A word button carries the punctuation
    // after it and a gap for a following space; punctuation before a word (an opening quote)
    // leads it. A section title or a speaker's name is the block's label, not a word.
    private Element Words(NativeReadingBlock block, NativeReadingState state, AppStyle style,
        PassageMetrics metrics, bool dialogue)
    {
        var chunks = new List<Chunk>();
        var pendingLead = string.Empty;
        for (var index = block.FirstSentence; index < block.FirstSentence + block.SentenceCount; index++)
        {
            foreach (var token in state.Sentences[index].Tokens)
            {
                if (token.IsMarker)
                    continue;
                if (token.IsWord)
                {
                    chunks.Add(new Chunk(token, pendingLead + token.Text, false, index));
                    pendingLead = string.Empty;
                    continue;
                }
                var rest = token.Text;
                if (rest.Length > 0 && chunks.Count > 0 && !chunks[^1].Space && pendingLead.Length == 0
                    && !char.IsWhiteSpace(rest[0]))
                {
                    var split = rest.IndexOfAny(Whitespace);
                    chunks[^1] = chunks[^1] with { Text = chunks[^1].Text + (split < 0 ? rest : rest[..split]) };
                    rest = split < 0 ? string.Empty : rest[split..];
                }
                if (rest.IndexOfAny(Whitespace) >= 0 && chunks.Count > 0 && pendingLead.Length == 0)
                    chunks[^1] = chunks[^1] with { Space = true };
                pendingLead += string.Concat(rest.Where(character => !char.IsWhiteSpace(character)));
            }
            // A sentence is followed by a space even where the transcript broke the line instead.
            if (chunks.Count > 0)
                chunks[^1] = chunks[^1] with { Space = true };
        }
        if (pendingLead.Length > 0)
            chunks.Add(new Chunk(null, pendingLead, false, block.FirstSentence + block.SentenceCount - 1));

        var appearance = style.Appearance;
        var size = metrics.Size;
        var gap = size * 0.2;
        var speech = state.PassageLanguageTag ?? string.Empty;
        var face = appearance.FontPostScriptName(400) ?? string.Empty;
        var weight = appearance.FontWeight(400);
        var selectedToken = state.WordPanel?.TokenId ?? -1;
        var card = AppColors.Card.ToColor();
        var tint = AppColors.Primary.ToColor().Opacity(0.3);
        var words = new Element[chunks.Count];
        for (var index = 0; index < chunks.Count; index++)
        {
            var (word, label, space, sentence) = chunks[index];
            var key = word?.AccessibilityId ?? $"{block.AccessibilityId}.trail.{index}";
            var vocabulary = word?.IsVocabulary == true;
            var selected = word is not null && word.Id == selectedToken;
            // A paragraph marks the sentence being played; a speaker's line is marked as a whole.
            var marked = !dialogue && sentence == state.CurrentSentenceIndex;
            Element content = new StyledText(key + ".label")
            {
                Value = label,
                Size = size,
                Weight = weight,
                LineHeight = 1.0,
                FontName = face,
                ColorLight = appearance.Text.Light,
                ColorDark = appearance.Text.Dark,
                DottedUnderline = vocabulary ? AppColors.Success : null,
                SpeechLanguage = word is null ? string.Empty : speech,
            };
            content = content.Padding(new EdgeInsets(metrics.Pad - 3, 3, metrics.Pad - 3, 3));
            if (selected)
                content = content.Background(Shape.RoundedRectangle(6).Fill(tint));
            content = content.Padding(new EdgeInsets(3, 0, 3, space ? gap : 0));
            if (marked)
            {
                // The mark is one run across the words of the sentence, rounded where it starts and ends.
                var first = index == 0 || chunks[index - 1].Sentence != sentence;
                var last = index == chunks.Count - 1 || chunks[index + 1].Sentence != sentence;
                content = content.Background(Shape.UnevenRoundedRectangle(first ? 6 : 0, first ? 6 : 0,
                    last ? 6 : 0, last ? 6 : 0, RoundedCornerStyle.Circular).Fill(card));
            }
            if (word is null)
            {
                // Punctuation that leads a line: plain text, nothing to tap.
                words[index] = content;
                continue;
            }
            // A plain button takes taps only on its glyphs: the whole line box of the word takes them.
            content = content.ContentShape(Shape.Rectangle);
            var tokenId = word.Id;
            words[index] = new ActionButton(key)
            {
                Style = "plain",
                AccessibilityText = vocabulary ? $"{word.Text}, {Text(NativeReadingText.InYourVocab)}" : word.Text,
                AccessibilitySelected = selected,
                SpeechLanguage = speech,
                Action = () => Fire(token => _presenter.TapWordAsync(tokenId, token)),
                // A double tap plays from the word's sentence (needs loaded audio).
                DoubleTapEnabled = state.CanNavigate,
                DoubleTapActionName = state.CanNavigate ? Text(NativeReadingText.PlayFromSentence) : string.Empty,
                DoubleTapped = _ => Fire(token => _presenter.JumpToSentenceAsync(sentence, token)),
                Children = [content],
            };
        }
        return AppFlowLayout.Make(block.AccessibilityId + ".words", 0, 0, words);
    }
}
