using System.Collections.Immutable;
using System.Text;

namespace SentenceStudio.Native;

public enum NativeReadingBlockKind
{
    /// <summary>A "##" line: a label over what follows, with no sentences of its own.</summary>
    Section,
    /// <summary>One speaker's line ("Name: ..."); the whole line is one reading unit.</summary>
    Dialogue,
    /// <summary>Prose; each sentence is one reading unit.</summary>
    Paragraph,
}

/// <summary>
/// One block of a transcript. <paramref name="Label"/> is the section title or the speaker's
/// name. <paramref name="Start"/> is where the block begins in the transcript, markers included
/// (the audio speaks them), so playing a dialogue line starts at its spoken name.
/// </summary>
public sealed record NativeReadingLayoutBlock(
    NativeReadingBlockKind Kind, string Label, int Start,
    int FirstSentence, int SentenceCount, int FirstUnit, int UnitCount, bool IsQuote);

/// <summary>One sentence as shown (no markers, line breaks joined) and its place in the transcript.</summary>
public readonly record struct NativeReadingLayoutSentence(int Block, int Unit, int Start, int End, string Text);

/// <summary>What the player steps through: a speaker's line, or one prose sentence.</summary>
public readonly record struct NativeReadingLayoutUnit(int Block, int Start, int FirstSentence, int SentenceCount);

/// <summary>
/// A transcript read into blocks, once, in one pass over its characters. Every sentence keeps its
/// offsets into the transcript as stored, because the audio's character timings are positions in
/// that text.
/// </summary>
public sealed record NativeReadingLayout(
    ImmutableArray<NativeReadingLayoutBlock> Blocks,
    ImmutableArray<NativeReadingLayoutSentence> Sentences,
    ImmutableArray<NativeReadingLayoutUnit> Units)
{
    /// <summary>Unmarked text is shown in paragraphs of this many sentences.</summary>
    public const int GroupedSentences = 4;

    /// <summary>A grouped paragraph closes early once it is this long.</summary>
    public const int GroupedCharacters = 300;

    private const int MaxSpeakerLength = 24;
    private const int MaxSpeakerWords = 3;
    private const string QuoteOpeners = "\"“‘'「『«";
    private const string QuoteClosers = "\"”’'」』»";

    public static NativeReadingLayout Empty { get; } = new([], [], []);

    public static NativeReadingLayout Parse(string? transcript)
    {
        if (string.IsNullOrWhiteSpace(transcript))
            return Empty;
        var speakers = FindSpeakers(transcript);
        var builder = new Builder(transcript);
        var position = 0;
        while (position < transcript.Length)
        {
            var next = transcript.IndexOf('\n', position);
            var lineEnd = next < 0 ? transcript.Length : next;
            var start = position;
            var end = lineEnd;
            position = next < 0 ? transcript.Length : next + 1;
            while (start < end && char.IsWhiteSpace(transcript[start]))
                start++;
            while (end > start && char.IsWhiteSpace(transcript[end - 1]))
                end--;
            if (start == end)
            {
                builder.Close();
                continue;
            }
            if (end - start >= 2 && transcript[start] == '#' && transcript[start + 1] == '#')
            {
                builder.Close();
                var label = start;
                while (label < end && (transcript[label] == '#' || char.IsWhiteSpace(transcript[label])))
                    label++;
                if (label < end)
                    builder.AddSection(start, transcript[label..end]);
                continue;
            }
            if (speakers is not null
                && TrySpeaker(transcript.AsSpan(start, end - start), out var nameLength, out var textStart)
                && speakers.Contains(transcript.AsSpan(start, nameLength).Trim().ToString()))
            {
                builder.Close();
                builder.Open(NativeReadingBlockKind.Dialogue,
                    transcript.AsSpan(start, nameLength).Trim().ToString(), start);
                if (start + textStart < end)
                    builder.AddPiece(start + textStart, end);
                continue;
            }
            // A line break inside a block joins the two halves with a space.
            if (!builder.IsOpen)
                builder.Open(NativeReadingBlockKind.Paragraph, string.Empty, start);
            builder.AddPiece(start, end);
        }
        builder.Close();
        return builder.Build();
    }

    /// <summary>
    /// The names that open dialogue lines, or null when the transcript has no dialogue. A line that
    /// begins "Word:" is common in prose ("Time: 3 o'clock"), so a transcript is read as dialogue
    /// only when some name opens two lines or more; then every such prefix is a speaker.
    /// </summary>
    private static HashSet<string>? FindSpeakers(string transcript)
    {
        Dictionary<string, int>? counts = null;
        var position = 0;
        while (position < transcript.Length)
        {
            var next = transcript.IndexOf('\n', position);
            var lineEnd = next < 0 ? transcript.Length : next;
            var start = position;
            position = next < 0 ? transcript.Length : next + 1;
            while (start < lineEnd && char.IsWhiteSpace(transcript[start]))
                start++;
            var head = transcript.AsSpan(start, Math.Min(lineEnd - start, MaxSpeakerLength + 2));
            if (head.IndexOfAny(':', '：') < 0 || !TrySpeaker(head, out var nameLength, out _))
                continue;
            counts ??= new(StringComparer.Ordinal);
            var name = head[..nameLength].Trim().ToString();
            counts[name] = counts.GetValueOrDefault(name) + 1;
        }
        if (counts is null || !counts.Values.Any(count => count > 1))
            return null;
        return counts.Keys.ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>
    /// A short name of letters before a colon at the start of <paramref name="line"/>. Not a time
    /// ("3:30"), not an address ("http://").
    /// </summary>
    internal static bool TrySpeaker(ReadOnlySpan<char> line, out int nameLength, out int textStart)
    {
        nameLength = 0;
        textStart = 0;
        var hasLetter = false;
        var words = 1;
        for (var index = 0; index < line.Length && index <= MaxSpeakerLength; index++)
        {
            var c = line[index];
            if (c is ':' or '：')
            {
                if (index == 0 || !hasLetter || char.IsWhiteSpace(line[index - 1])
                    || index + 1 < line.Length && line[index + 1] == '/')
                    return false;
                // "오전 9:00 수업": a colon between two digits is a clock time.
                if (char.IsDigit(line[index - 1]) && index + 1 < line.Length && char.IsDigit(line[index + 1]))
                    return false;
                nameLength = index;
                textStart = index + 1;
                while (textStart < line.Length && char.IsWhiteSpace(line[textStart]))
                    textStart++;
                return true;
            }
            if (char.IsLetter(c))
                hasLetter = true;
            else if (c == ' ')
            {
                if (++words > MaxSpeakerWords)
                    return false;
            }
            else if (!char.IsDigit(c) && c is not ('-' or '·'))
                return false;
        }
        return false;
    }

    /// <summary>
    /// True when the sentence mark at <paramref name="index"/> ends a sentence. A full stop inside
    /// a number ("3.5") or a name ("example.com", "U.S.") does not.
    /// </summary>
    private static bool EndsSentence(string text, int index, int end)
    {
        if (text[index] != '.' || index + 1 >= end || index == 0)
            return true;
        var before = text[index - 1];
        var after = text[index + 1];
        if (char.IsDigit(before) && char.IsDigit(after))
            return false;
        return !(char.IsAsciiLetterOrDigit(before) && char.IsAsciiLetterOrDigit(after));
    }

    private static bool IsSentenceMark(char c) => c is '.' or '!' or '?' or '。' or '！' or '？';

    private sealed class Builder(string transcript)
    {
        private readonly ImmutableArray<NativeReadingLayoutBlock>.Builder _blocks =
            ImmutableArray.CreateBuilder<NativeReadingLayoutBlock>();
        private readonly ImmutableArray<NativeReadingLayoutSentence>.Builder _sentences =
            ImmutableArray.CreateBuilder<NativeReadingLayoutSentence>();
        private readonly ImmutableArray<NativeReadingLayoutUnit>.Builder _units =
            ImmutableArray.CreateBuilder<NativeReadingLayoutUnit>();
        private readonly List<(int Start, int End)> _pieces = [];
        private readonly StringBuilder _text = new();
        private NativeReadingBlockKind _kind;
        private string _label = string.Empty;
        private int _start;

        public bool IsOpen { get; private set; }

        public void Open(NativeReadingBlockKind kind, string label, int start)
        {
            _kind = kind;
            _label = label;
            _start = start;
            _pieces.Clear();
            IsOpen = true;
        }

        public void AddPiece(int start, int end) => _pieces.Add((start, end));

        public void AddSection(int start, string label) =>
            _blocks.Add(new(NativeReadingBlockKind.Section, label, start,
                _sentences.Count, 0, _units.Count, 0, IsQuote: false));

        /// <summary>Ends the open block, at a blank line, a marker or the end of the text.</summary>
        public void Close()
        {
            if (!IsOpen)
                return;
            IsOpen = false;
            var firstSentence = _sentences.Count;
            var firstUnit = _units.Count;
            var block = _blocks.Count;
            var dialogue = _kind == NativeReadingBlockKind.Dialogue;
            SplitSentences(block, dialogue ? firstUnit : -1);
            var count = _sentences.Count - firstSentence;
            if (count == 0 && !dialogue)
                return;
            if (dialogue)
                _units.Add(new(block, _start, firstSentence, count));
            else
                for (var index = firstSentence; index < _sentences.Count; index++)
                {
                    _sentences[index] = _sentences[index] with { Unit = _units.Count };
                    _units.Add(new(block, _sentences[index].Start, index, 1));
                }
            _blocks.Add(new(_kind, _label, dialogue ? _start : _sentences[firstSentence].Start,
                firstSentence, count, firstUnit, _units.Count - firstUnit,
                IsQuote: !dialogue && count > 0 && IsQuoted(firstSentence, count)));
        }

        public NativeReadingLayout Build()
        {
            // Text the author gave no paragraphs (one block, no markers) is grouped, so it does
            // not read as one wall.
            if (_blocks.Count == 1 && _blocks[0].Kind == NativeReadingBlockKind.Paragraph
                && _sentences.Count > GroupedSentences)
                return Grouped();
            return new(_blocks.ToImmutable(), _sentences.ToImmutable(), _units.ToImmutable());
        }

        private NativeReadingLayout Grouped()
        {
            var blocks = ImmutableArray.CreateBuilder<NativeReadingLayoutBlock>();
            var first = 0;
            var length = 0;
            for (var index = 0; index < _sentences.Count; index++)
            {
                length += _sentences[index].Text.Length;
                var last = index == _sentences.Count - 1;
                if (!last && index - first + 1 < GroupedSentences && length < GroupedCharacters)
                    continue;
                for (var sentence = first; sentence <= index; sentence++)
                    _sentences[sentence] = _sentences[sentence] with { Block = blocks.Count };
                for (var unit = first; unit <= index; unit++)
                    _units[unit] = _units[unit] with { Block = blocks.Count };
                blocks.Add(new(NativeReadingBlockKind.Paragraph, string.Empty, _sentences[first].Start,
                    first, index - first + 1, first, index - first + 1, IsQuote: false));
                first = index + 1;
                length = 0;
            }
            return new(blocks.ToImmutable(), _sentences.ToImmutable(), _units.ToImmutable());
        }

        private void SplitSentences(int block, int unit)
        {
            _text.Clear();
            var sentenceStart = -1;
            var sentenceEnd = -1;
            foreach (var (start, end) in _pieces)
            {
                if (_text.Length > 0)
                    _text.Append(' ');
                var index = start;
                while (index < end)
                {
                    var c = transcript[index];
                    if (_text.Length == 0 && char.IsWhiteSpace(c))
                    {
                        index++;
                        continue;
                    }
                    if (sentenceStart < 0)
                        sentenceStart = index;
                    _text.Append(c);
                    sentenceEnd = index + 1;
                    index++;
                    if (!IsSentenceMark(c) || !EndsSentence(transcript, index - 1, end))
                        continue;
                    // "?!", "..." and a closing quote stay with the sentence they end.
                    while (index < end && (IsSentenceMark(transcript[index])
                        || QuoteClosers.Contains(transcript[index]) || transcript[index] is ')' or ']'))
                    {
                        _text.Append(transcript[index]);
                        sentenceEnd = ++index;
                    }
                    Flush(block, unit, ref sentenceStart, sentenceEnd);
                }
            }
            Flush(block, unit, ref sentenceStart, sentenceEnd);
        }

        private void Flush(int block, int unit, ref int start, int end)
        {
            if (start >= 0 && _text.Length > 0)
                _sentences.Add(new(block, unit, start, end, _text.ToString().TrimEnd()));
            _text.Clear();
            start = -1;
        }

        /// <summary>A paragraph that is one quotation and nothing else.</summary>
        private bool IsQuoted(int first, int count)
        {
            var open = _sentences[first].Text;
            var close = _sentences[first + count - 1].Text;
            if (open.Length < 2 || !QuoteOpeners.Contains(open[0]) || !QuoteClosers.Contains(close[^1]))
                return false;
            var opener = open[0];
            var closer = close[^1];
            for (var index = first; index < first + count; index++)
            {
                var text = _sentences[index].Text;
                var from = index == first ? 1 : 0;
                var to = index == first + count - 1 ? text.Length - 1 : text.Length;
                for (var position = from; position < to; position++)
                    // An apostrophe inside a word is not a quotation mark.
                    if ((text[position] == opener || text[position] == closer)
                        && !(text[position] is '\'' or '’' && position > 0 && position + 1 < text.Length
                            && char.IsLetter(text[position - 1]) && char.IsLetter(text[position + 1])))
                        return false;
            }
            return true;
        }
    }
}
