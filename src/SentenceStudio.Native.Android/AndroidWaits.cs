namespace SentenceStudio.Native.Android;

/// <summary>What a waiting page says by now.</summary>
internal enum WaitStage { Unnoticed, Said, Slow }

/// <summary>
/// When the wait on screen began. A fold or a turn in the middle of it composes the page anew, and that does
/// not begin it again. Times are from any one clock.
/// </summary>
internal sealed class AndroidWaits
{
    /// <summary>What is there sooner than this was not waited for, so nothing flashes up.</summary>
    internal static readonly TimeSpan UnnoticedFor = TimeSpan.FromMilliseconds(350);

    /// <summary>From here on it also says that it takes longer.</summary>
    internal static readonly TimeSpan SlowAfter = TimeSpan.FromSeconds(8);

    /// <summary>A page that comes back within this time is the same wait.</summary>
    internal static readonly TimeSpan SameWithin = TimeSpan.FromMilliseconds(500);

    private string? _id;
    private TimeSpan _since;
    private TimeSpan _left;
    private int _shown;

    /// <summary>When the wait <paramref name="id"/> began: now, unless it is the one on screen.</summary>
    internal TimeSpan Since(string id, TimeSpan now)
    {
        if (_id != id || _shown == 0 && now - _left > SameWithin)
            (_id, _since, _left, _shown) = (id, now, now, 0);
        return _since;
    }

    internal void Shows(string id)
    {
        if (_id == id)
            _shown++;
    }

    internal void Leaves(string id, TimeSpan now)
    {
        if (_id == id && _shown > 0)
            (_shown, _left) = (_shown - 1, now);
    }

    internal static WaitStage Stage(TimeSpan waited) =>
        waited >= SlowAfter ? WaitStage.Slow : waited >= UnnoticedFor ? WaitStage.Said : WaitStage.Unnoticed;
}
