using SentenceStudio.Services.Progress;

namespace SentenceStudio.Native.Features.WordMountain;

/// <summary>
/// Plays the mountain over time by the shared schedule (<see cref="MountainPlayback"/>): which week is shown, and
/// play, pause, the moments and the speed. A head gives it the time of its frames and draws a week when
/// <see cref="Tick"/> says that there is another. It opens at today. Used on the UI thread.
/// </summary>
internal sealed class MountainPlayer(MountainTimeline timeline)
{
    // A head that could not draw for a while goes on from where it was.
    private static readonly TimeSpan LongestFrame = TimeSpan.FromMilliseconds(250);

    private readonly MountainPlayback _playback = new(timeline);
    private TimeSpan _played;
    private TimeSpan _shown;
    private TimeSpan? _frame;

    internal MountainTimeline Timeline { get; } = timeline;
    internal int Week { get; private set; } = timeline.Last;
    internal bool IsPlaying { get; private set; }

    /// <summary>1, or 2 for twice as fast.</summary>
    internal int Speed { get; private set; } = 1;

    /// <summary>How far the week's new words have grown in while it plays, 1 is whole. Not used with animations removed.</summary>
    internal double Grown { get; private set; } = 1;

    /// <summary>The player of words read again: at the same week, or still at today, and standing.</summary>
    internal static MountainPlayer After(MountainPlayer? last, MountainTimeline timeline)
    {
        var player = new MountainPlayer(timeline);
        if (last is null)
            return player;
        player.Speed = last.Speed;
        if (last.Week < last.Timeline.Last)
            player.Go(last.Week);
        return player;
    }

    /// <summary>Plays on from the week shown, and from the first one at the end.</summary>
    internal void Play()
    {
        if (IsPlaying)
            return;
        if (Week >= Timeline.Last)
            Week = 0;
        (_played, _frame, Grown, IsPlaying) = (_playback.TimeOf(Week, Speed), null, 1, true);
    }

    internal void Pause() => (IsPlaying, Grown) = (false, 1);

    /// <summary>A week the learner chose: it stands still there, and plays on from it.</summary>
    internal void Go(int week)
    {
        Pause();
        Week = Math.Clamp(week, 0, Timeline.Last);
    }

    /// <summary>To the next (1) or previous (-1) moment.</summary>
    internal void ToMoment(int by) => Go(Timeline.ToMoment(Week, by));

    internal void ChangeSpeed()
    {
        var faster = Speed == 1 ? 2 : 1;
        (_played, Speed) = (_played * Speed / faster, faster);
    }

    /// <summary>A frame while it plays. At the end it stops by itself.</summary>
    /// <param name="now">The time of this frame, from any start.</param>
    /// <returns>Whether another week is shown or it stopped.</returns>
    internal bool Tick(TimeSpan now)
    {
        if (!IsPlaying)
            return false;
        var since = _frame is { } before && now > before ? now - before : TimeSpan.Zero;
        _played += since < LongestFrame ? since : LongestFrame;
        _frame = now;
        var takes = Math.Min(260, _playback.PerWeek(Speed).TotalMilliseconds * 0.8);
        Grown = Week == 0 || takes <= 0 ? 1 : Math.Clamp((now - _shown).TotalMilliseconds / takes, 0, 1);
        var week = _playback.At(_played, Speed).Week;
        var isOver = _played >= _playback.Duration(Speed);
        if (isOver)
            Pause();
        if (week == Week)
            return isOver;
        Week = week;
        (_shown, Grown) = (now, isOver ? 1 : 0);
        return true;
    }
}
