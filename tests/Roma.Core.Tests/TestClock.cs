namespace Roma.Core.Tests;

/// <summary>
/// A settable clock in a fixed time zone, so tests never read the real time or the machine's zone.
/// Its timers fire when the clock is moved to or past their time, the one that was due first before the others.
/// </summary>
internal sealed class TestClock(DateTimeOffset now, TimeZoneInfo zone) : TimeProvider
{
    public static readonly TimeZoneInfo UtcMinus6 =
        TimeZoneInfo.CreateCustomTimeZone("Test-0600", TimeSpan.FromHours(-6), "Test-0600", "Test-0600");

    private readonly List<TestTimer> _timers = [];
    private DateTimeOffset _now = now;

    public DateTimeOffset Now
    {
        get => _now;
        set
        {
            _now = value;
            foreach (var timer in _timers.Where(t => t.DueAt <= value).OrderBy(t => t.DueAt).ToList())
            {
                timer.Fire();
            }
        }
    }

    public override TimeZoneInfo LocalTimeZone => zone;

    public override DateTimeOffset GetUtcNow() => Now.ToUniversalTime();

    /// <summary>A timer that fires once. Repeating timers are not supported.</summary>
    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new TestTimer(this, callback, state);
        _timers.Add(timer);
        timer.Change(dueTime, period);
        return timer;
    }

    /// <summary>A clock at the given local time in UTC-6.</summary>
    public static TestClock At(int year, int month, int day, int hour = 9, int minute = 0) =>
        new(new DateTimeOffset(year, month, day, hour, minute, 0, TimeSpan.FromHours(-6)), UtcMinus6);

    public void Advance(TimeSpan by) => Now += by;

    private sealed class TestTimer(TestClock clock, TimerCallback callback, object? state) : ITimer
    {
        public DateTimeOffset? DueAt { get; private set; }

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            if (period != Timeout.InfiniteTimeSpan)
            {
                throw new NotSupportedException("The test clock only has timers that fire once.");
            }

            DueAt = dueTime == Timeout.InfiniteTimeSpan ? null : clock.Now + dueTime;
            return clock._timers.Contains(this);
        }

        public void Fire()
        {
            DueAt = null;
            callback(state);
        }

        public void Dispose() => clock._timers.Remove(this);

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
