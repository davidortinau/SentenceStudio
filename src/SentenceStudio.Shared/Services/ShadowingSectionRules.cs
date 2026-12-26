namespace SentenceStudio.Shared.Services;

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

    private static double MinimumFraction(double durationSeconds) =>
        durationSeconds > 0 ? MinimumSeconds / durationSeconds : 0;

    private static double Clamp01(double value) =>
        double.IsFinite(value) ? Math.Clamp(value, 0, 1) : 0;
}
