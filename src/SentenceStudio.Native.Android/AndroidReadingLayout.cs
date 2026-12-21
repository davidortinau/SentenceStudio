using SentenceStudio.Shared.Reading;
using System.Collections.Immutable;
using System.Globalization;

namespace SentenceStudio.Native.Android;

/// <summary>
/// The platform-free decisions of the Compose Reading screen (iOS ReadingComponent): where the
/// word panel goes, which list row the audio's line is in, how a block's words are cut into
/// tappable chunks, and when the player folds to its play button.
/// </summary>
internal static class AndroidReadingLayout
{
    /// <summary>
    /// From this window width the word panel is beside the text; narrower, a bottom sheet
    /// (iOS ReadingComponent SideBySideMinWidth, 700 points).
    /// </summary>
    public const int SidePanelMinWidthDp = 700;

    /// <summary>
    /// A phone also needs this window height, so a phone on its side keeps the sheet
    /// (iOS SideBySidePhoneMinHeight, 500 points).
    /// </summary>
    public const int SidePanelPhoneMinHeightDp = 500;

    /// <summary>Android's phone/tablet line: a device whose smallest width is under this is a phone.</summary>
    public const int TabletSmallestWidthDp = 600;

    /// <summary>The text's share of a side-by-side window (iOS: 0.6, least 0.5, greatest 0.7).</summary>
    public const double TextShare = 0.6;

    public const int PanelMinWidthDp = 260;

    /// <summary>The panel stops growing here (iOS iPad: 300 points), so the text keeps the room.</summary>
    public const int PanelMaxWidthDp = 340;

    /// <summary>The longest comfortable line of the text column.</summary>
    public const int TextMaxWidthDp = 760;

    /// <summary>Room under the last line for the player that floats over the text.</summary>
    public const int PlayerRoomDp = 96;

    /// <summary>The bottom sheet is never taller than this share of the window, so the text stays in view.</summary>
    public const double SheetMaxHeightShare = 0.5;

    /// <summary>Where a followed line lands: this share of the list's height below its top.</summary>
    public const double FollowedLineShare = 0.25;

    public const int MinimumTouchDp = 48;

    public static bool IsSideBySide(int windowWidthDp, int windowHeightDp, int smallestWidthDp) =>
        windowWidthDp >= SidePanelMinWidthDp
        && (smallestWidthDp >= TabletSmallestWidthDp || windowHeightDp >= SidePanelPhoneMinHeightDp);

    /// <summary>The panel takes what the text leaves, within its least and greatest widths.</summary>
    public static int PanelWidthDp(int windowWidthDp) =>
        Math.Clamp((int)Math.Round(windowWidthDp * (1 - TextShare)), PanelMinWidthDp, PanelMaxWidthDp);

    public enum RowKind
    {
        /// <summary>The title and what the text is: it scrolls away with the text.</summary>
        Header,
        /// <summary>Error and warning banners under the title.</summary>
        Notice,
        Block,
    }

    /// <summary>One row of the text's lazy list; <paramref name="Block"/> is the block's index or -1.</summary>
    public readonly record struct Row(RowKind Kind, int Block)
    {
        public string Key => Kind == RowKind.Block
            ? Block.ToString(CultureInfo.InvariantCulture) : Kind.ToString();
    }

    public static ImmutableArray<Row> Rows(NativeReadingState state, bool hasNotice)
    {
        var blocks = state.Blocks.IsDefault ? 0 : state.Blocks.Length;
        var rows = ImmutableArray.CreateBuilder<Row>(blocks + 2);
        rows.Add(new Row(RowKind.Header, -1));
        if (hasNotice)
            rows.Add(new Row(RowKind.Notice, -1));
        for (var index = 0; index < blocks; index++)
            rows.Add(new Row(RowKind.Block, index));
        return rows.ToImmutable();
    }

    /// <summary>The list row of the block that holds the current line, or -1 while none is current.</summary>
    public static int FollowedRow(NativeReadingState state, ImmutableArray<Row> rows) =>
        RowOfBlock(rows, BlockOfUnit(state, state.CurrentUnitIndex));

    /// <summary>The list row of the block a passage word is in, or -1.</summary>
    public static int RowOfToken(NativeReadingState state, ImmutableArray<Row> rows, int tokenId)
    {
        if (tokenId < 0 || state.Sentences.IsDefault)
            return -1;
        foreach (var sentence in state.Sentences)
            foreach (var token in sentence.Tokens)
                if (token.Id == tokenId)
                    return RowOfBlock(rows, sentence.BlockIndex);
        return -1;
    }

    public static int BlockOfUnit(NativeReadingState state, int unit)
    {
        if (unit < 0 || state.Blocks.IsDefault)
            return -1;
        foreach (var block in state.Blocks)
            if (unit >= block.FirstUnit && unit < block.FirstUnit + block.UnitCount)
                return block.Index;
        return -1;
    }

    private static int RowOfBlock(ImmutableArray<Row> rows, int block)
    {
        if (block < 0)
            return -1;
        for (var index = 0; index < rows.Length; index++)
            if (rows[index].Kind == RowKind.Block && rows[index].Block == block)
                return index;
        return -1;
    }

    /// <summary>
    /// Whether the player is only its play button. Scrolling on through the text by hand folds
    /// it; scrolling back, or being at the top, shows it whole. A scroll the screen makes to
    /// follow the audio changes nothing.
    /// </summary>
    public static bool PlayerCollapsed(bool collapsed, bool scrolling, bool following,
        bool lastScrolledForward, bool atTop)
    {
        if (atTop)
            return false;
        return scrolling && !following ? lastScrolledForward : collapsed;
    }

    /// <summary>A word as drawn: the punctuation around it travels with it, and a gap follows when a space did.</summary>
    public readonly record struct Chunk(NativeReadingToken? Word, string Text, bool Space, int Sentence);

    private static readonly char[] Whitespace = [' ', '\t', '\n', '\r', ' ', '　'];

    /// <summary>
    /// A block's words in reading order. Each word carries the punctuation after it; punctuation
    /// before a word (an opening quote) leads it. A section title or a speaker's name is the
    /// block's label, never a chunk.
    /// </summary>
    public static ImmutableArray<Chunk> Chunks(NativeReadingState state, NativeReadingBlock block)
    {
        var chunks = ImmutableArray.CreateBuilder<Chunk>();
        if (state.Sentences.IsDefault)
            return chunks.ToImmutable();
        var pendingLead = string.Empty;
        var last = Math.Min(block.FirstSentence + block.SentenceCount, state.Sentences.Length);
        for (var index = block.FirstSentence; index < last; index++)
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
            chunks.Add(new Chunk(null, pendingLead, false, Math.Max(block.FirstSentence, last - 1)));
        return chunks.ToImmutable();
    }

    /// <summary>
    /// The width of the speakers' column: the longest name, within one touch target and 104 dp
    /// (scaled with the system text size). Hangul and other wide letters take a full em of the
    /// name's 14 sp; Latin letters about half.
    /// </summary>
    public static int SpeakerColumnDp(NativeReadingState state, float fontScale)
    {
        if (state.Blocks.IsDefault)
            return MinimumTouchDp;
        var scale = Math.Max(fontScale, 1f);
        var longest = state.Blocks.Where(block => block.Kind == ReadingBlockKind.Dialogue)
            .Select(block => (block.Label.Sum(character => character > '⹿' ? 14.0 : 8.0) + 8) * scale)
            .DefaultIfEmpty(MinimumTouchDp).Max();
        return (int)Math.Ceiling(Math.Clamp(longest, MinimumTouchDp, 104 * scale));
    }

    /// <summary>The kind of text, its scenes (side by side only), its lines or sentences, and the learner's words in it.</summary>
    public static string Subtitle(NativeReadingState state, bool wide, Func<string, string> localize)
    {
        string Count(int count, string one, string many) => count == 1
            ? localize(one) : string.Format(CultureInfo.CurrentCulture, localize(many), count);
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(state.ResourceKind))
            parts.Add(state.ResourceKind);
        if (wide && state.SectionCount > 0)
            parts.Add(Count(state.SectionCount, NativeReadingText.SceneCountOne, NativeReadingText.SceneCount));
        parts.Add(state.HasDialogue
            ? Count(state.UnitCount, NativeReadingText.LineCountOne, NativeReadingText.LineCount)
            : Count(state.SentenceCount, NativeReadingText.SentenceCountOne, NativeReadingText.SentenceCount));
        if (state.VocabularyWordCount > 0)
            parts.Add(Count(state.VocabularyWordCount, NativeReadingText.YourWordCountOne,
                NativeReadingText.YourWordCount));
        return string.Join(" · ", parts);
    }

    public static string SpeedLabel(float speed) => speed.ToString("0.0#", CultureInfo.CurrentCulture) + "×";

    public static string SpeedTag(float speed) =>
        $"{NativeReadingAccess.Speed}.{speed.ToString("0.0#", CultureInfo.InvariantCulture)}";
}
