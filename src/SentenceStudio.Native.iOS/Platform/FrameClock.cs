using CoreAnimation;
using Foundation;

namespace SentenceStudio.Native.iOS.Platform;

/// <summary>Runs an action with the display's frames, on the main thread, from Start until Stop.</summary>
internal sealed class FrameClock(Action<TimeSpan> frame) : IDisposable
{
    private CADisplayLink? _link;

    internal void Start()
    {
        if (_link is not null)
            return;
        _link = CADisplayLink.Create(() =>
        {
            if (_link is { } link)
                frame(TimeSpan.FromSeconds(link.TargetTimestamp));
        });
        // Common: it goes on while the page scrolls.
        _link.AddToRunLoop(NSRunLoop.Main, NSRunLoopMode.Common);
    }

    internal void Stop()
    {
        _link?.Invalidate();
        _link?.Dispose();
        _link = null;
    }

    public void Dispose() => Stop();
}
