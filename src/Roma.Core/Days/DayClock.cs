namespace Roma.Core.Days;

/// <summary>
/// Today's date and the start of the next day, from an injected <see cref="TimeProvider"/>.
/// A day starts at <see cref="DayStartsAt"/> local time, not at midnight, so before 4:00 AM
/// the previous date is still today.
/// </summary>
public sealed class DayClock(TimeProvider time)
{
    /// <summary>The local wall-clock time at which a new day starts.</summary>
    public static readonly TimeOnly DayStartsAt = new(4, 0);

    public TimeProvider Time { get; } = time;

    public DateOnly Today => TodayAt(Time.GetUtcNow());

    public DateTime UtcNow => Time.GetUtcNow().UtcDateTime;

    /// <summary>
    /// The moment <paramref name="day"/> starts: the first time the local clock reads <see cref="DayStartsAt"/> on that date.
    /// When a clock change skips that time, this is the first local time after it that exists.
    /// When a clock change repeats it, this is the first of the two.
    /// </summary>
    public DateTimeOffset DayStart(DateOnly day)
    {
        var zone = Time.LocalTimeZone;
        var local = day.ToDateTime(DayStartsAt, DateTimeKind.Unspecified);
        if (zone.IsInvalidTime(local))
        {
            local = FirstValidTimeAfter(zone, local);
        }

        var offset = zone.IsAmbiguousTime(local) ? zone.GetAmbiguousTimeOffsets(local).Max() : zone.GetUtcOffset(local);
        return new DateTimeOffset(local, offset);
    }

    /// <summary>The moment tomorrow starts.</summary>
    public DateTimeOffset NextDayStart() => DayStart(TodayAt(Time.GetUtcNow()).AddDays(1));

    /// <summary>The time left until tomorrow starts, from one reading of the clock.</summary>
    public TimeSpan UntilNextDay()
    {
        var now = Time.GetUtcNow();
        return DayStart(TodayAt(now).AddDays(1)) - now;
    }

    private DateOnly TodayAt(DateTimeOffset now)
    {
        var date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, Time.LocalTimeZone).DateTime);
        return now >= DayStart(date) ? date : date.AddDays(-1);
    }

    /// <summary>The end of the skipped interval that holds <paramref name="invalid"/>, to the tick.</summary>
    private static DateTime FirstValidTimeAfter(TimeZoneInfo zone, DateTime invalid)
    {
        // Step out of the interval a minute at a time, then narrow down to the exact first valid tick.
        var low = invalid;
        var high = invalid.AddMinutes(1);
        while (zone.IsInvalidTime(high))
        {
            low = high;
            high = high.AddMinutes(1);
        }

        while (high.Ticks - low.Ticks > 1)
        {
            var middle = new DateTime(low.Ticks + ((high.Ticks - low.Ticks) / 2), DateTimeKind.Unspecified);
            if (zone.IsInvalidTime(middle))
            {
                low = middle;
            }
            else
            {
                high = middle;
            }
        }

        return high;
    }
}
