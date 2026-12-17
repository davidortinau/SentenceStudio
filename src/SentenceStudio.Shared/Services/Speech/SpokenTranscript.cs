using SentenceStudio.Contracts.Speech;

namespace SentenceStudio.Services.Speech;

/// <summary>
/// What a Reading transcript sounds like: its lines without the script marks a reader sees as
/// labels. A <c>##</c> line is a section title and a <c>Name:</c> prefix names the speaker; neither
/// is read aloud. <see cref="ToTranscriptTimings"/> puts the audio's character times back on the
/// transcript, so every client still matches the timings to the text it shows.
/// </summary>
public sealed class SpokenTranscript
{
    private const int MaxSpeakerLength = 24;
    private const int MaxSpeakerWords = 3;

    private readonly int[] _sourceIndex;

    private SpokenTranscript(string transcript, string text, int[] sourceIndex)
    {
        Transcript = transcript;
        Text = text;
        _sourceIndex = sourceIndex;
    }

    /// <summary>The transcript as stored and shown.</summary>
    public string Transcript { get; }

    /// <summary>The text sent to the speech service.</summary>
    public string Text { get; }

    public static SpokenTranscript From(string transcript)
    {
        ArgumentNullException.ThrowIfNull(transcript);
        var speakers = FindSpeakers(transcript);
        var text = new System.Text.StringBuilder(transcript.Length);
        var map = new List<int>(transcript.Length);
        var position = 0;
        while (position < transcript.Length)
        {
            var next = transcript.IndexOf('\n', position);
            var lineEnd = next < 0 ? transcript.Length : next + 1;
            var start = position;
            position = lineEnd;
            var first = start;
            while (first < lineEnd && char.IsWhiteSpace(transcript[first]) && transcript[first] != '\n')
                first++;

            // A section title: the whole line, its line break included, is not spoken.
            if (lineEnd - first >= 2 && transcript[first] == '#' && transcript[first + 1] == '#')
                continue;

            var keepFrom = start;
            if (speakers is not null)
            {
                var line = transcript.AsSpan(first, lineEnd - first);
                if (TrySpeaker(line, out var nameLength, out var textStart)
                    && speakers.Contains(line[..nameLength].Trim().ToString()))
                    keepFrom = first + textStart;
            }

            for (var index = keepFrom; index < lineEnd; index++)
            {
                text.Append(transcript[index]);
                map.Add(index);
            }
        }

        // Nothing but marks: read the transcript as it is rather than nothing.
        var spoken = text.ToString();
        if (string.IsNullOrWhiteSpace(spoken) || spoken.Length == transcript.Length)
            return new SpokenTranscript(transcript, transcript, Enumerable.Range(0, transcript.Length).ToArray());
        return new SpokenTranscript(transcript, spoken, map.ToArray());
    }

    /// <summary>
    /// The audio's times for <see cref="Text"/> as times for every character of
    /// <see cref="Transcript"/>. A character that was not spoken (a title, a name) takes no time and
    /// sits where the next spoken character starts. Timings that do not cover <see cref="Text"/>
    /// one character each are returned as they came.
    /// </summary>
    public IReadOnlyList<CharacterTimestamp> ToTranscriptTimings(IReadOnlyList<CharacterTimestamp> spoken)
    {
        ArgumentNullException.ThrowIfNull(spoken);
        if (ReferenceEquals(Text, Transcript) || spoken.Count != Text.Length || spoken.Count == 0)
            return spoken;

        var result = new CharacterTimestamp[Transcript.Length];
        for (var i = 0; i < spoken.Count; i++)
            result[_sourceIndex[i]] = spoken[i];

        var nextStart = spoken[^1].EndMs;
        for (var index = Transcript.Length - 1; index >= 0; index--)
        {
            if (result[index] is { } kept)
            {
                nextStart = kept.StartMs;
                continue;
            }
            result[index] = new CharacterTimestamp
            {
                Char = Transcript[index].ToString(),
                StartMs = nextStart,
                EndMs = nextStart
            };
        }
        return result;
    }

    /// <summary>
    /// The names that open dialogue lines, or null when there is no dialogue. A line that begins
    /// "Word:" is common in prose ("Time: 3 o'clock"), so a transcript is read as dialogue only when
    /// some name opens two lines or more. The same rule as the native Reading layout.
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

    /// <summary>A short name of letters before a colon. Not a time ("3:30"), not an address ("http://").</summary>
    private static bool TrySpeaker(ReadOnlySpan<char> line, out int nameLength, out int textStart)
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
                if (char.IsDigit(line[index - 1]) && index + 1 < line.Length && char.IsDigit(line[index + 1]))
                    return false;
                nameLength = index;
                textStart = index + 1;
                while (textStart < line.Length && char.IsWhiteSpace(line[textStart]) && line[textStart] != '\n')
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
}
