using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using CoreFoundation;
using Foundation;

namespace SentenceStudio.Native.iOS.App;

/// <summary>Work on a pool thread whose result is used on the main thread, where the pages draw.</summary>
internal static class MainThread
{
    internal static async Task<T> ReturnToAsync<T>(Func<Task<T>> work)
    {
        T result = default!;
        ExceptionDispatchInfo? failure = null;
        try
        {
            result = await Task.Run(work).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            failure = ExceptionDispatchInfo.Capture(ex);
        }
        await new MainQueue();
        failure?.Throw();
        return result;
    }

    private readonly struct MainQueue : INotifyCompletion
    {
        public MainQueue GetAwaiter() => this;
        public bool IsCompleted => NSThread.IsMain;
        public void OnCompleted(Action continuation) => DispatchQueue.MainQueue.DispatchAsync(continuation);
        public void GetResult()
        {
        }
    }
}
