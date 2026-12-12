namespace SentenceStudio;

/// <summary>
/// For work a synchronous callback starts and does not await (a UI event, an Action). A fault is
/// reported as soon as it happens; a bare discard (<c>_ = RunAsync()</c>) would leave it for a
/// finalizer to find, if ever. See docs/quality-gates.md, async void.
/// </summary>
public static class TaskFaults
{
    public static void Observe(this Task task, Action<Exception> onFault)
    {
        ArgumentNullException.ThrowIfNull(task);
        ArgumentNullException.ThrowIfNull(onFault);
        task.ContinueWith(
            static (faulted, state) => ((Action<Exception>)state!)(faulted.Exception!.GetBaseException()),
            onFault,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }
}
