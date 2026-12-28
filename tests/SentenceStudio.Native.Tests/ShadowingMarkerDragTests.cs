using SentenceStudio.Shared.Services;

namespace SentenceStudio.Native.Tests;

public sealed class ShadowingMarkerDragTests
{
    // A 400-point waveform with A at 0.2.
    private const double Width = 400;

    [Fact]
    public async Task AHeldDragKeepsItsOrigin()
    {
        var drag = new ShadowingMarkerDrag();
        var moved = drag.Move(start: true, 0.2, 40 / Width);
        Assert.Equal(0.3, moved, 6);

        await Task.Delay(300);

        Assert.Equal(0.31, drag.Move(start: true, moved, 44 / Width), 6);
    }

    [Fact]
    public void ADragAfterACancelledOneStartsWhereTheMarkerIs()
    {
        var drag = new ShadowingMarkerDrag();
        var moved = drag.Move(start: true, 0.2, 40 / Width);
        drag.End(start: true);

        Assert.Equal(0.33, drag.Move(start: true, moved, 12 / Width), 6);
    }

    [Fact]
    public void EachMarkerHasItsOwnDrag()
    {
        var drag = new ShadowingMarkerDrag();
        drag.Move(start: true, 0.2, 40 / Width);
        drag.Move(start: false, 0.8, -40 / Width);
        drag.End(start: false);

        Assert.Equal(0.25, drag.Move(start: true, 0.3, 20 / Width), 6);
        Assert.Equal(0.6, drag.Move(start: false, 0.7, -40 / Width), 6);
    }
}
