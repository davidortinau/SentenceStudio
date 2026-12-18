namespace SentenceStudio.Shared.Reading;

/// <summary>What a player's time tick did to the place in the text.</summary>
public enum ReadingTick
{
    /// <summary>The tick was read before the last seek and is ignored; the time is not taken.</summary>
    Ignored,
    /// <summary>The wait after a seek is over: the time is taken and nothing else changes.</summary>
    Settled,
    /// <summary>The time is taken; the place did not change.</summary>
    Same,
    /// <summary>The line or sentence being spoken changed.</summary>
    Moved,
    /// <summary>Line by line: the line was said; the player must be paused now.</summary>
    LineEnded,
}

/// <summary>
/// Where the player is in a text: the reading unit (a speaker's line, a prose sentence) it counts
/// and steps by, and the sentence being spoken. Every client follows the audio through this one
/// object, so stepping, line by line and the section titles behave alike. Not thread safe: the
/// caller serializes its calls.
/// </summary>
public sealed class ReadingCursor(ReadingLayout layout)
{
    private double? _seekTarget;
    private int _seekSkips;

    public ReadingLayout Layout => layout;

    /// <summary>Null until the audio is loaded.</summary>
    public ReadingTiming? Timing { get; set; }

    public bool LineByLine { get; set; }

    /// <summary>The unit the player counts and steps from; -1 before the first.</summary>
    public int Unit { get; private set; } = -1;

    /// <summary>The sentence being spoken; -1 when none is.</summary>
    public int Sentence { get; private set; } = -1;

    /// <summary>A section title is being spoken: no unit is current, and <see cref="Unit"/> stays on the line before.</summary>
    public bool BetweenUnits { get; private set; }

    /// <summary>Line by line: the line was said and playback stopped in the pause after it.</summary>
    public bool LineEnded { get; private set; }

    /// <summary>The unit shown as current: none while a section title is spoken.</summary>
    public int CurrentUnit => BetweenUnits ? -1 : Unit;

    public int UnitCount => layout.Units.Length;

    /// <summary>
    /// Takes a time from a playing player. After a seek, a tick read before it still carries the
    /// old time; ticks are ignored until one is near the target (or a few have passed, for a
    /// player that lands wide).
    /// </summary>
    public ReadingTick OnTime(double time)
    {
        if (Timing is null)
            return ReadingTick.Ignored;
        if (_seekTarget is { } target)
        {
            if ((time < target - 0.05 || time > target + 0.5) && ++_seekSkips <= 5)
                return ReadingTick.Ignored;
            // The tick that ends the wait may still have been read before the seek, with a time
            // that happens to be near the target. The seek already set the unit, so this tick
            // decides nothing: a short line is not ended by it.
            _seekTarget = null;
            return ReadingTick.Settled;
        }
        if (LineByLine && Timing.HasTimes && Unit >= 0 && time >= Timing.EndOf(Unit))
        {
            LineEnded = true;
            return ReadingTick.LineEnded;
        }
        var spoken = Timing.UnitAt(time);
        var between = spoken < 0;
        var unit = between ? Unit : spoken;
        var sentence = between ? -1 : SentenceIn(unit, Timing.SentenceAt(time));
        if (unit == Unit && sentence == Sentence && between == BetweenUnits)
            return ReadingTick.Same;
        Unit = unit;
        Sentence = sentence;
        BetweenUnits = between;
        return ReadingTick.Moved;
    }

    /// <summary>Starts <paramref name="unit"/>: returns the time to seek to and play from.</summary>
    public double Begin(int unit, int sentence = -1)
    {
        var start = Timing!.StartOf(unit);
        Unit = unit;
        Sentence = sentence >= 0 ? sentence : SentenceIn(unit, layout.Units[unit].FirstSentence);
        LineEnded = false;
        BetweenUnits = false;
        _seekTarget = start;
        _seekSkips = 0;
        return start;
    }

    /// <summary>
    /// The unit Play starts: after a line that was said to its end (or during the section title
    /// that follows it) the next one, after the last back to the first; otherwise the current one.
    /// </summary>
    public int PlayStart() =>
        LineEnded || BetweenUnits ? (Unit + 1) % Math.Max(UnitCount, 1) : Math.Max(Unit, 0);

    /// <summary>
    /// Previous or next unit. Null when there is none to go to. After a line was said (line by line,
    /// or while the next section's title is spoken) Previous says that line again, and it plays
    /// even when paused (<c>Replay</c>); otherwise the place moves and plays only if the player was
    /// playing.
    /// </summary>
    public (int Unit, bool Replay)? Step(int delta)
    {
        if (Timing is null || !Timing.HasTimes)
            return null;
        if ((LineEnded || BetweenUnits) && delta < 0 && Unit >= 0)
            return (Unit, true);
        if (delta < 0 ? Unit <= 0 : Unit >= Timing.UnitCount - 1)
            return null;
        var target = Unit + delta;
        Unit = target;
        Sentence = SentenceIn(target, layout.Units[target].FirstSentence);
        LineEnded = false;
        BetweenUnits = false;
        return (target, false);
    }

    /// <summary>The audio played to its end: nothing is current.</summary>
    public void Reset()
    {
        Unit = -1;
        Sentence = -1;
        LineEnded = false;
        BetweenUnits = false;
        _seekTarget = null;
    }

    /// <summary>
    /// The unit's sentence nearest <paramref name="sentence"/>: while a speaker's name is spoken
    /// the sentence found by time is still the line before.
    /// </summary>
    public int SentenceIn(int unit, int sentence)
    {
        if (unit < 0 || unit >= layout.Units.Length || layout.Units[unit].SentenceCount == 0)
            return -1;
        var first = layout.Units[unit].FirstSentence;
        return Math.Clamp(sentence, first, first + layout.Units[unit].SentenceCount - 1);
    }
}
