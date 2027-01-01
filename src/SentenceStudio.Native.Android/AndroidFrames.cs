using Android.Views;

namespace SentenceStudio.Native.Android;

/// <summary>The display's next frame, for what moves by itself. The facade has no <c>withFrameNanos</c>. Used on the UI thread.</summary>
internal static class AndroidFrames
{
    /// <returns>The time of the frame, from any start.</returns>
    internal static async Task<TimeSpan> NextAsync(CancellationToken cancellationToken)
    {
        using var frame = new Frame();
        var choreographer = Choreographer.Instance!;
        await using var stop = cancellationToken.UnsafeRegister(static state => ((Frame)state!).Came.TrySetCanceled(), frame);
        choreographer.PostFrameCallback(frame);
        try
        {
            return await frame.Came.Task;
        }
        finally
        {
            choreographer.RemoveFrameCallback(frame);
        }
    }

    private sealed class Frame : Java.Lang.Object, Choreographer.IFrameCallback
    {
        internal TaskCompletionSource<TimeSpan> Came { get; } = new();

        public void DoFrame(long frameTimeNanos) => Came.TrySetResult(TimeSpan.FromMicroseconds(frameTimeNanos / 1000.0));
    }
}
