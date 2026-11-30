namespace SignalDesk.Api.Tests;

// Advances the real PeriodicTimer callbacks used by hosted schedulers without waiting wall-clock minutes.
public sealed class SchedulerTestClock(DateTimeOffset start) : TimeProvider
{
    private readonly Lock gate = new();
    private readonly List<ManualTimer> timers = [];
    private DateTimeOffset now = start;
    private readonly TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public Task Ready => ready.Task;
    public int TimerCount { get { lock (gate) return timers.Count; } }

    public override DateTimeOffset GetUtcNow() { lock (gate) return now; }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        lock (gate)
        {
            var timer = new ManualTimer(this, callback, state, dueTime, period);
            timers.Add(timer);
            if (timers.Count == 2) ready.TrySetResult();
            return timer;
        }
    }

    public void Advance(TimeSpan elapsed)
    {
        ManualTimer[] pending;
        lock (gate) { now += elapsed; pending = timers.ToArray(); }
        foreach (var timer in pending) timer.Fire();
    }

    private sealed class ManualTimer(SchedulerTestClock clock, TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) : ITimer
    {
        private DateTimeOffset next = clock.now + dueTime;
        private TimeSpan interval = period;
        private bool disposed;

        public void Fire()
        {
            lock (clock.gate)
            {
                if (disposed || next > clock.now) return;
                next = interval == Timeout.InfiniteTimeSpan ? DateTimeOffset.MaxValue : clock.now + interval;
            }
            callback(state);
        }

        public bool Change(TimeSpan due, TimeSpan repeat)
        {
            lock (clock.gate)
            {
                if (disposed) return false;
                interval = repeat;
                next = due == Timeout.InfiniteTimeSpan ? DateTimeOffset.MaxValue : clock.now + due;
                return true;
            }
        }

        public void Dispose() { lock (clock.gate) disposed = true; }
        public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
    }
}
