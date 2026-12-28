namespace SentenceStudio.Shared.Services;

/// <summary>
/// Where a dragged section marker goes. A drag reports its distance from where it began, so each
/// marker keeps the fraction it had then until its drag ends, however long the finger rests. The
/// platform must report the end of a cancelled drag too.
/// </summary>
public sealed class ShadowingMarkerDrag
{
    private double? _startOrigin;
    private double? _endOrigin;

    /// <summary>The marker's new fraction; <paramref name="current"/> is its fraction now.</summary>
    public double Move(bool start, double current, double distance)
    {
        ref var origin = ref start ? ref _startOrigin : ref _endOrigin;
        origin ??= current;
        return origin.Value + distance;
    }

    /// <summary>The marker's drag ended or was cancelled: its next move begins a new drag.</summary>
    public void End(bool start) => (start ? ref _startOrigin : ref _endOrigin) = null;
}
