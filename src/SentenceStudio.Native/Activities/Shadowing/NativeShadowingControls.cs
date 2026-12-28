using System.Globalization;
using SentenceStudio.Shared.Services;

namespace SentenceStudio.Native;

/// <summary>What the Section, Loop and marker controls say and how far a marker steps, the same on every native head.</summary>
public static class NativeShadowingControls
{
    private const double MarkerStepSeconds = 0.1;

    /// <summary>The Section button while a section is set: "0:02.4 – 0:04.9".</summary>
    public static string SectionRange(NativeShadowingState state) =>
        $"{Time(state, state.SectionStart)} \u2013 {Time(state, state.SectionEnd)}";

    /// <summary>The Section button to a screen reader: its name, and the range while it is on.</summary>
    public static string SectionLabel(NativeShadowingState state, Func<string, string> text) =>
        state.SectionOn
            ? $"{text(NativeShadowingText.Section)}, " + string.Format(CultureInfo.CurrentCulture,
                text(NativeShadowingText.SectionRange), Time(state, state.SectionStart), Time(state, state.SectionEnd))
            : text(NativeShadowingText.Section);

    /// <summary>The pause chip: "1.5s".</summary>
    public static string PauseChip(NativeShadowingState state, Func<string, string> text) =>
        string.Format(CultureInfo.CurrentCulture, text(NativeShadowingText.SecondsShort),
            FormatSeconds(state.LoopPauseSeconds));

    /// <summary>The pause chip to a screen reader.</summary>
    public static string PauseLabel(NativeShadowingState state, Func<string, string> text) =>
        $"{text(NativeShadowingText.LoopPause)}, {SpokenSeconds(state.LoopPauseSeconds, text)}";

    /// <summary>A marker's name to a screen reader.</summary>
    public static string MarkerLabel(bool start, Func<string, string> text) =>
        text(start ? NativeShadowingText.SectionStart : NativeShadowingText.SectionEnd);

    /// <summary>A marker's place to a screen reader: "2.4 seconds".</summary>
    public static string MarkerValue(NativeShadowingState state, bool start, Func<string, string> text) =>
        SpokenSeconds(Marker(state, start) * state.DurationSeconds, text);

    public static double Marker(NativeShadowingState state, bool start) =>
        start ? state.SectionStart : state.SectionEnd;

    /// <summary>
    /// Where a screen reader's step takes a marker: the next word edge with timings, else a tenth
    /// of a second.
    /// </summary>
    public static double StepMarker(NativeShadowingState state, bool start, bool later)
    {
        var fraction = Marker(state, start);
        return (state.HasWords
                ? ShadowingSectionRules.StepToWord(fraction, state.Words, start, later, state.DurationSeconds)
                : null)
            ?? fraction + (later ? 1 : -1) * MarkerStepSeconds / Math.Max(state.DurationSeconds, MarkerStepSeconds);
    }

    /// <summary>Tenths cut, not rounded, as the times are shown, so a screen reader says what the button reads.</summary>
    public static string SpokenSeconds(double seconds, Func<string, string> text)
    {
        var tenths = Math.Floor(Math.Max(seconds, 0) * 10 + 1e-9) / 10;
        return tenths == 1
            ? text(NativeShadowingText.OneSecond)
            : string.Format(CultureInfo.CurrentCulture, text(NativeShadowingText.Seconds), FormatSeconds(tenths));
    }

    private static string Time(NativeShadowingState state, double fraction) =>
        NativeShadowingWaveform.FormatTime(fraction * state.DurationSeconds);

    private static string FormatSeconds(double seconds) =>
        seconds.ToString("0.#", CultureInfo.CurrentCulture);
}

/// <summary>
/// Sends marker moves to the presenter one at a time. A drag makes many; only the newest waits
/// while one is applied, so they stay in order and the marker does not trail the finger.
/// </summary>
public sealed class NativeShadowingMarkerMoves(Func<bool, double, Task> apply)
{
    private readonly ShadowingMarkerDrag _drag = new();
    private readonly object _gate = new();
    private (bool Start, double Fraction)? _next;
    private bool _applying;

    /// <summary>
    /// The finger is <paramref name="distance"/> (a fraction of the bars' width) from where this
    /// marker's drag began; <paramref name="current"/> is the marker's fraction now.
    /// </summary>
    public void Drag(bool start, double current, double distance) =>
        Move(start, _drag.Move(start, current, distance));

    /// <summary>The marker's drag ended or was cancelled, or the marker left the screen.</summary>
    public void End(bool start) => _drag.End(start);

    public void Move(bool start, double fraction)
    {
        if (!double.IsFinite(fraction))
            return;
        lock (_gate)
        {
            _next = (start, fraction);
            if (_applying)
                return;
            _applying = true;
        }
        _ = ApplyAsync();
    }

    private async Task ApplyAsync()
    {
        while (true)
        {
            (bool Start, double Fraction) move;
            lock (_gate)
            {
                if (_next is not { } next)
                {
                    _applying = false;
                    return;
                }
                move = next;
                _next = null;
            }
            try
            {
                await apply(move.Start, move.Fraction);
            }
            catch
            {
                // The head shows its own failures; one that escapes must not stop later moves.
                lock (_gate)
                    _applying = false;
                throw;
            }
        }
    }
}
