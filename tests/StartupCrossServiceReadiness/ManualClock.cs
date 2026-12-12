namespace SentenceStudio.Tests.Startup;

/// <summary>
/// A clock that stands still until a test moves it. A startup gate (the workers' and the
/// web app's) takes its deadline and its wait between polls from it as one-shot timers,
/// which is all this clock keeps.
/// </summary>
internal sealed class ManualClock : TimeProvider
{
    private readonly object _sync = new();
    private readonly List<ManualTimer> _waiting = [];
    private TaskCompletionSource _timerStarted = NewSignal();
    private DateTimeOffset _now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private long _started;

    public override DateTimeOffset GetUtcNow()
    {
        lock (_sync)
        {
            return _now;
        }
    }

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override long GetTimestamp() => GetUtcNow().Ticks;

    public override ITimer CreateTimer(
        TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new ManualTimer(this, callback, state);
        timer.Change(dueTime, period);
        return timer;
    }

    /// <summary>
    /// Runs <paramref name="waiting"/> to its end. The gate holds one timer, its deadline,
    /// from start to end and a second only while it waits between polls, so time moves to
    /// the next timer only then: an API call or a local read takes no time at all.
    /// </summary>
    public async Task RunAsync(Task waiting)
    {
        while (!waiting.IsCompleted)
        {
            Task timerStarted;
            ManualTimer? next = null;
            lock (_sync)
            {
                timerStarted = _timerStarted.Task;
                if (_waiting.Count >= 2)
                {
                    next = _waiting.OrderBy(timer => timer.Due).ThenBy(timer => timer.Order).First();
                    _waiting.Remove(next);
                    if (next.Due > _now)
                    {
                        _now = next.Due;
                    }
                }
            }

            if (next is null)
            {
                // Not a deadline a test can miss by being slow: it only turns a wait that
                // stopped using this clock into a failure instead of a run that never ends.
                await Task.WhenAny(waiting, timerStarted).WaitAsync(TimeSpan.FromSeconds(30));
            }
            else
            {
                next.Fire();
            }
        }

        await waiting;
    }

    private void Start(ManualTimer timer, TimeSpan dueTime)
    {
        TaskCompletionSource started;
        lock (_sync)
        {
            _waiting.Remove(timer);
            timer.Due = _now + dueTime;
            timer.Order = ++_started;
            _waiting.Add(timer);
            started = _timerStarted;
            _timerStarted = NewSignal();
        }

        started.TrySetResult();
    }

    private bool Stop(ManualTimer timer)
    {
        lock (_sync)
        {
            return _waiting.Remove(timer);
        }
    }

    private static TaskCompletionSource NewSignal() =>
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private sealed class ManualTimer(ManualClock clock, TimerCallback callback, object? state) : ITimer
    {
        public DateTimeOffset Due { get; set; }
        public long Order { get; set; }

        public void Fire() => callback(state);

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            if (dueTime == Timeout.InfiniteTimeSpan)
            {
                clock.Stop(this);
            }
            else
            {
                clock.Start(this, dueTime);
            }

            return true;
        }

        public void Dispose() => clock.Stop(this);

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
