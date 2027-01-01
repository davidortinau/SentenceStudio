using Android.Views;

namespace SentenceStudio.Native.Android;

/// <summary>
/// The display's next frame, for what moves by itself. The facade has no <c>withFrameNanos</c>. One callback for all
/// who wait, kept for the life of the app: a callback that is removed while a frame is being given out is still called,
/// and would be called on a disposed object. Used on the UI thread.
/// </summary>
internal static class AndroidFrames
{
    private static readonly Callback Frames = new();

    /// <returns>The time of the frame, from any start.</returns>
    internal static async Task<TimeSpan> NextAsync(CancellationToken cancellationToken)
    {
        var came = new TaskCompletionSource<TimeSpan>();
        using var stop = cancellationToken.UnsafeRegister(static state => ((TaskCompletionSource<TimeSpan>)state!).TrySetCanceled(), came);
        if (Frames.Waiting.Count == 0)
            Choreographer.Instance!.PostFrameCallback(Frames);
        Frames.Waiting.Add(came);
        return await came.Task;
    }

    private sealed class Callback : Java.Lang.Object, Choreographer.IFrameCallback
    {
        internal List<TaskCompletionSource<TimeSpan>> Waiting { get; private set; } = [];

        public void DoFrame(long frameTimeNanos)
        {
            // Who goes on waits for the frame after this one.
            var waited = Waiting;
            Waiting = [];
            foreach (var came in waited)
                came.TrySetResult(TimeSpan.FromMicroseconds(frameTimeNanos / 1000.0));
        }
    }
}
