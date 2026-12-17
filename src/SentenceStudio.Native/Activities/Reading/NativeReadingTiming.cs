using ElevenLabs;

namespace SentenceStudio.Native;

/// <summary>
/// When each reading unit and sentence is spoken, from the audio's character timings. The
/// characters are the transcript's own, in order, so a place in the transcript is a place in the
/// audio; the two are walked together once, which also absorbs a character the speech service
/// dropped or added.
/// </summary>
public sealed class NativeReadingTiming
{
    // How far ahead a transcript character is looked for among the audio's characters.
    private const int Lookahead = 8;
    private const int Resync = 400;

    private readonly double[] _markStarts;
    private readonly int[] _markUnits;
    private readonly double[] _unitStarts;
    private readonly double[] _unitEnds;
    private readonly double[] _sentenceStarts;

    private NativeReadingTiming(double[] markStarts, int[] markUnits,
        double[] unitStarts, double[] unitEnds, double[] sentenceStarts)
    {
        _markStarts = markStarts;
        _markUnits = markUnits;
        _unitStarts = unitStarts;
        _unitEnds = unitEnds;
        _sentenceStarts = sentenceStarts;
    }

    public static NativeReadingTiming Build(
        NativeReadingLayout layout, string transcript, IReadOnlyList<TimestampedTranscriptCharacter> characters)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(transcript);
        ArgumentNullException.ThrowIfNull(characters);
        var map = Align(transcript, characters);
        double StartAt(int offset) => characters.Count == 0 ? 0
            : characters[map[Math.Clamp(offset, 0, map.Length - 1)]].StartTime;
        double EndAt(int offset) => characters.Count == 0 ? 0
            : characters[map[Math.Clamp(offset - 1, 0, map.Length - 1)]].EndTime;

        var unitStarts = new double[layout.Units.Length];
        var unitEnds = new double[layout.Units.Length];
        for (var index = 0; index < layout.Units.Length; index++)
        {
            var unit = layout.Units[index];
            unitStarts[index] = StartAt(unit.Start);
            unitEnds[index] = unit.SentenceCount == 0 ? unitStarts[index]
                : EndAt(layout.Sentences[unit.FirstSentence + unit.SentenceCount - 1].End);
        }
        // A line that is only a speaker's name lasts until the next line starts, so that line
        // by line the name is heard.
        for (var index = 0; index < layout.Units.Length; index++)
        {
            if (layout.Units[index].SentenceCount == 0 && characters.Count > 0)
                unitEnds[index] = index + 1 < unitStarts.Length ? unitStarts[index + 1] : characters[^1].EndTime;
        }
        var sentenceStarts = new double[layout.Sentences.Length];
        for (var index = 0; index < sentenceStarts.Length; index++)
            sentenceStarts[index] = StartAt(layout.Sentences[index].Start);

        // Units and section labels in the order they are spoken. A label is a mark with no unit:
        // while it is spoken, no unit is current.
        var markStarts = new List<double>(layout.Units.Length + 4);
        var markUnits = new List<int>(layout.Units.Length + 4);
        foreach (var block in layout.Blocks)
        {
            if (block.Kind == NativeReadingBlockKind.Section)
            {
                markStarts.Add(StartAt(block.Start));
                markUnits.Add(-1);
                continue;
            }
            for (var unit = block.FirstUnit; unit < block.FirstUnit + block.UnitCount; unit++)
            {
                markStarts.Add(unitStarts[unit]);
                markUnits.Add(unit);
            }
        }
        // Audio without character times cannot be followed: nothing is current.
        if (characters.Count == 0)
            return new([], [], unitStarts, unitEnds, []);
        return new([.. markStarts], [.. markUnits], unitStarts, unitEnds, sentenceStarts);
    }

    public int UnitCount => _unitStarts.Length;

    /// <summary>False for audio that came without character times: it plays, and no unit follows it.</summary>
    public bool HasTimes => _markStarts.Length > 0;

    public double StartOf(int unit) => _unitStarts[unit];

    /// <summary>When the unit's last character has been spoken (before the pause that follows it).</summary>
    public double EndOf(int unit) => _unitEnds[unit];

    /// <summary>The unit being spoken at <paramref name="time"/>; -1 before the first, or during a section label.</summary>
    public int UnitAt(double time)
    {
        var mark = LastAtOrBefore(_markStarts, time);
        return mark < 0 ? -1 : _markUnits[mark];
    }

    /// <summary>The sentence being spoken at <paramref name="time"/>; -1 before the first.</summary>
    public int SentenceAt(double time) => LastAtOrBefore(_sentenceStarts, time);

    private static int LastAtOrBefore(double[] starts, double time)
    {
        var low = 0;
        var high = starts.Length - 1;
        var found = -1;
        while (low <= high)
        {
            var middle = (low + high) / 2;
            if (starts[middle] <= time)
            {
                found = middle;
                low = middle + 1;
            }
            else
                high = middle - 1;
        }
        return found;
    }

    /// <summary>For each transcript offset, the index of the audio character spoken there.</summary>
    private static int[] Align(string transcript, IReadOnlyList<TimestampedTranscriptCharacter> characters)
    {
        var map = new int[Math.Max(transcript.Length, 1)];
        var last = Math.Max(characters.Count - 1, 0);
        var at = 0;
        // A run of transcript characters the audio did not have nearby: where it began, how long
        // it is, and whether it is now being looked for further on.
        var runStart = -1;
        var misses = 0;
        var wide = false;
        for (var offset = 0; offset < transcript.Length; offset++)
        {
            map[offset] = Math.Min(at, last);
            // White space the audio does not have (a second space, a carriage return) is not
            // looked for further on: the next space belongs to a later word.
            var space = char.IsWhiteSpace(transcript[offset]);
            var reach = space ? 0 : wide ? Resync : Lookahead;
            var found = false;
            for (var ahead = 0; ahead <= reach && at + ahead < characters.Count; ahead++)
            {
                var spoken = characters[at + ahead].Character;
                if (string.IsNullOrEmpty(spoken) || spoken[0] != transcript[offset])
                    continue;
                // Far ahead, one equal character is not enough: the two after it must follow.
                if (ahead > Lookahead && !Follows(transcript, offset, characters, at + ahead))
                    continue;
                at += ahead;
                map[offset] = at;
                // A character outside the basic plane is one audio character and two offsets.
                for (var extra = 1; extra < spoken.Length && offset + 1 < transcript.Length; extra++)
                    map[++offset] = at;
                at++;
                found = true;
                break;
            }
            if (space)
                continue;
            if (found)
            {
                runStart = -1;
                misses = 0;
                wide = false;
            }
            else if (!wide)
            {
                if (misses++ == 0)
                    runStart = offset;
                if (misses >= Lookahead)
                {
                    // The audio has a stretch this transcript lacks. Go back to where the run
                    // began and look past that stretch, so the run's own start is timed too.
                    wide = true;
                    offset = runStart - 1;
                }
            }
        }
        return map;
    }

    /// <summary>True when the next two transcript characters are also the next two spoken ones.</summary>
    private static bool Follows(
        string transcript, int offset, IReadOnlyList<TimestampedTranscriptCharacter> characters, int at)
    {
        for (var step = 1; step <= 2; step++)
        {
            if (offset + step >= transcript.Length || at + step >= characters.Count)
                return false;
            var spoken = characters[at + step].Character;
            if (string.IsNullOrEmpty(spoken) || spoken[0] != transcript[offset + step])
                return false;
        }
        return true;
    }
}
