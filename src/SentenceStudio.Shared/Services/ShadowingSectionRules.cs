namespace SentenceStudio.Shared.Services;

/// <summary>A word of the sentence and where it is spoken, as fractions 0..1 of the clip.</summary>
public readonly record struct ShadowingWord(string Text, double Start, double End);

/// <summary>What a tap on the waveform does while a section is set.</summary>
public enum ShadowingWaveformTapKind { Seek, MoveStart, MoveEnd }

public readonly record struct ShadowingWaveformTap(ShadowingWaveformTapKind Kind, double Fraction);

/// <summary>
/// Shadowing's section and loop rules, shared by every client so the native screens and the
/// Razor page behave the same (docs/shadowing-section-loop.md). Positions are fractions 0..1
/// of the clip; lengths that the learner hears are in seconds, so the rules take the clip's
/// duration.
/// </summary>
public static class ShadowingSectionRules
{
    /// <summary>A section is never shorter than this.</summary>
    public const double MinimumSeconds = 0.3;

    /// <summary>Turning Section on this close to the clip end starts the section at 0:00.</summary>
    public const double NearEndSeconds = 0.3;

    /// <summary>Clips shorter than this allow Loop but not Section.</summary>
    public const double ShortestSectionClipSeconds = 0.6;

    /// <summary>A playhead this close to the end of the range counts as at its end.</summary>
    public const double AtEndSeconds = 0.05;

    public const double DefaultPauseSeconds = 1.0;

    /// <summary>The pause chip cycles through these, in seconds.</summary>
    public static IReadOnlyList<double> PauseSteps { get; } = [0, 0.5, 1, 1.5, 2];

    public static bool AllowsSection(double durationSeconds) =>
        double.IsFinite(durationSeconds) && durationSeconds >= ShortestSectionClipSeconds;

    /// <summary>Section on: A at the playhead and B at the clip end, A at 0:00 near the end.</summary>
    public static (double Start, double End) Begin(double position, double durationSeconds)
    {
        var start = Clamp01(position);
        if ((1 - start) * durationSeconds < Math.Max(NearEndSeconds, MinimumSeconds))
            start = 0;
        return (start, 1);
    }

    /// <summary>A dragged or tapped A, kept at least the minimum length before B.</summary>
    public static double ClampStart(double start, double end, double durationSeconds) =>
        Math.Clamp(Clamp01(start), 0, Math.Max(0, end - MinimumFraction(durationSeconds)));

    /// <summary>A dragged or tapped B, kept at least the minimum length after A.</summary>
    public static double ClampEnd(double end, double start, double durationSeconds) =>
        Math.Clamp(Clamp01(end), Math.Min(1, start + MinimumFraction(durationSeconds)), 1);

    /// <summary>Inside the section a tap seeks; outside it moves the nearer marker there.</summary>
    public static ShadowingWaveformTap Tap(double fraction, double start, double end)
    {
        fraction = Clamp01(fraction);
        if (fraction < start)
            return new(ShadowingWaveformTapKind.MoveStart, fraction);
        if (fraction > end)
            return new(ShadowingWaveformTapKind.MoveEnd, fraction);
        return new(ShadowingWaveformTapKind.Seek, fraction);
    }

    /// <summary>Where Play starts in a section: at A when the playhead is outside it or at its end.</summary>
    public static double PlayFrom(double position, double start, double end, double durationSeconds) =>
        position < start || IsAtEnd(position, end, durationSeconds) ? start : position;

    public static bool IsAtEnd(double position, double end, double durationSeconds) =>
        durationSeconds <= 0 || (end - position) * durationSeconds <= AtEndSeconds;

    /// <summary>The next pause after <paramref name="seconds"/>, back to the first after the last.</summary>
    public static double NextPause(double seconds)
    {
        for (var index = 0; index < PauseSteps.Count; index++)
            if (PauseSteps[index] > seconds + 1e-9)
                return PauseSteps[index];
        return PauseSteps[0];
    }

    /// <summary>A bar is inside the section when its middle is between A and B.</summary>
    public static bool IsBarInSection(int bar, int barCount, double start, double end)
    {
        var middle = (bar + 0.5) / barCount;
        return middle >= start && middle <= end;
    }

    /// <summary>
    /// Played bars run from <paramref name="from"/> (A, or 0:00 without a section) to the playhead:
    /// a bar is played when it starts at or before the playhead and ends after <paramref name="from"/>.
    /// With <paramref name="from"/> 0 this is the source rule (bar / count &lt;= position).
    /// </summary>
    public static bool IsBarPlayed(int bar, int barCount, double from, double position)
    {
        var left = (double)bar / barCount;
        return left <= position && left + 1.0 / barCount > from;
    }

    /// <summary>
    /// Bar heights 0..1 for a clip from its loudness values: scaled to the loudest bar,
    /// or null when the clip has no sound to draw (the placeholder is shown then).
    /// </summary>
    public static float[]? NormalizeBars(IReadOnlyList<float> values)
    {
        var max = 0f;
        foreach (var value in values)
            if (float.IsFinite(value) && value > max)
                max = value;
        if (max <= 0)
            return null;
        var bars = new float[values.Count];
        for (var index = 0; index < bars.Length; index++)
            bars[index] = float.IsFinite(values[index]) ? Math.Clamp(values[index] / max, 0, 1) : 0;
        return bars;
    }

    /// <summary>A word tap seeks this far before the word, and a word section starts this far before it.</summary>
    public const double WordLeadSeconds = 0.05;

    /// <summary>A word section ends this far after its last word.</summary>
    public const double WordTailSeconds = 0.04;

    /// <summary>A dragged marker this close to a word edge lands on it.</summary>
    public const double SnapSeconds = 0.07;

    /// <summary>
    /// The sentence's words with their times, from the speech provider's character timings
    /// (milliseconds). Words are split on whitespace and keep their punctuation; a piece with no
    /// letter or digit (a lone quotation mark) joins the next word. Empty when the characters are
    /// not this text's (the timings would not line up with what the learner reads) or the clip
    /// length is unknown.
    /// </summary>
    public static IReadOnlyList<ShadowingWord> Words(
        string text,
        IReadOnlyList<(string Character, double StartMs, double EndMs)> characters,
        double durationSeconds)
    {
        if (!(durationSeconds > 0) || !TimingsMatch(text, characters.Select(c => c.Character)))
            return [];
        var duration = durationSeconds * 1000;
        var words = new List<ShadowingWord>();
        var pending = new System.Text.StringBuilder();
        double? pendingStart = null;
        var piece = new System.Text.StringBuilder();
        double pieceStart = 0, pieceEnd = 0;

        void EndPiece()
        {
            if (piece.Length == 0)
                return;
            var value = piece.ToString();
            if (!value.Any(char.IsLetterOrDigit))
            {
                // A lone mark waits for the next word (or joins the last one at the end).
                pending.Append(value);
                pendingStart ??= pieceStart;
            }
            else
            {
                words.Add(new ShadowingWord(pending + value,
                    Clamp01((pendingStart ?? pieceStart) / duration), Clamp01(pieceEnd / duration)));
                pending.Clear();
                pendingStart = null;
            }
            piece.Clear();
        }

        foreach (var (character, start, end) in characters)
        {
            if (string.IsNullOrWhiteSpace(character))
            {
                EndPiece();
                continue;
            }
            if (piece.Length == 0)
                pieceStart = start;
            piece.Append(character);
            pieceEnd = end;
        }
        EndPiece();
        if (pending.Length > 0 && words.Count > 0)
            words[^1] = words[^1] with { Text = words[^1].Text + pending };
        return words;
    }

    /// <summary>
    /// True when the timed characters spell <paramref name="text"/>, whitespace aside (a provider
    /// may drop or change a trailing space or a line break): only then do the words line up.
    /// </summary>
    public static bool TimingsMatch(string text, IEnumerable<string> characters)
    {
        static string Letters(string value) => string.Concat(value.Where(c => !char.IsWhiteSpace(c)));
        return !string.IsNullOrWhiteSpace(text)
            && string.Equals(Letters(string.Concat(characters)), Letters(text), StringComparison.Ordinal);
    }

    /// <summary>A word tap without a section: the playhead goes just before the word.</summary>
    public static double WordSeek(ShadowingWord word, double durationSeconds) =>
        Clamp01(word.Start - Seconds(WordLeadSeconds, durationSeconds));

    /// <summary>
    /// The section spanning two tapped words, in either order: from just before the earlier to
    /// just after the later, at least the minimum length.
    /// </summary>
    public static (double Start, double End) WordSection(
        ShadowingWord first, ShadowingWord last, double durationSeconds)
    {
        var start = Clamp01(Math.Min(first.Start, last.Start) - Seconds(WordLeadSeconds, durationSeconds));
        var end = Clamp01(Math.Max(first.End, last.End) + Seconds(WordTailSeconds, durationSeconds));
        end = ClampEnd(end, start, durationSeconds);
        start = ClampStart(start, end, durationSeconds);
        return (start, end);
    }

    /// <summary>
    /// A dragged marker lands on the nearest word edge within <see cref="SnapSeconds"/>: A on a
    /// word section's start (just before a word), B on its end (just after one).
    /// </summary>
    public static double Snap(double fraction, IReadOnlyList<ShadowingWord> words, bool start, double durationSeconds)
    {
        var best = fraction;
        var nearest = Seconds(SnapSeconds, durationSeconds);
        foreach (var edge in Edges(words, start, durationSeconds))
        {
            var distance = Math.Abs(edge - fraction);
            if (distance <= nearest)
            {
                best = edge;
                nearest = distance;
            }
        }
        return best;
    }

    /// <summary>
    /// A screen-reader step of a marker: to the next word edge in that direction, or null when
    /// there is none (the caller steps by time then).
    /// </summary>
    public static double? StepToWord(
        double fraction, IReadOnlyList<ShadowingWord> words, bool start, bool later, double durationSeconds)
    {
        double? next = null;
        foreach (var edge in Edges(words, start, durationSeconds))
        {
            if (later ? edge > fraction + 1e-6 && (next is null || edge < next)
                      : edge < fraction - 1e-6 && (next is null || edge > next))
                next = edge;
        }
        return next;
    }

    /// <summary>A word is in the section when its middle is between A and B.</summary>
    public static bool IsWordInSection(ShadowingWord word, double start, double end)
    {
        var middle = (word.Start + word.End) / 2;
        return middle >= start && middle <= end;
    }

    /// <summary>
    /// The word being spoken at <paramref name="position"/>: it stays the spoken word through the
    /// short pause before the next one, so the highlight does not blink off between words. -1
    /// before the first word and after the last.
    /// </summary>
    public static int SpokenWord(IReadOnlyList<ShadowingWord> words, double position)
    {
        for (var index = words.Count - 1; index >= 0; index--)
        {
            if (position < words[index].Start)
                continue;
            var until = index + 1 < words.Count ? words[index + 1].Start : words[index].End;
            return position < until ? index : -1;
        }
        return -1;
    }

    private static IEnumerable<double> Edges(IReadOnlyList<ShadowingWord> words, bool start, double durationSeconds) =>
        words.Select(word => start
            ? Clamp01(word.Start - Seconds(WordLeadSeconds, durationSeconds))
            : Clamp01(word.End + Seconds(WordTailSeconds, durationSeconds)));

    private static double Seconds(double seconds, double durationSeconds) =>
        durationSeconds > 0 ? seconds / durationSeconds : 0;

    private static double MinimumFraction(double durationSeconds) =>
        durationSeconds > 0 ? MinimumSeconds / durationSeconds : 0;

    private static double Clamp01(double value) =>
        double.IsFinite(value) ? Math.Clamp(value, 0, 1) : 0;
}
