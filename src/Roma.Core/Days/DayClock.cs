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

    public DateOnly Today => DayAt(Time.GetUtcNow());

    public DateTime UtcNow => Time.GetUtcNow().UtcDateTime;

    /// <summary>
    /// The moment <paramref name="day"/> starts: the first time the local clock reads <see cref="DayStartsAt"/> on that date.
    /// When a clock change skips that time, this is the first minute after it that exists.
    /// When a clock change repeats it, this is the first of the two.
    /// </summary>
    public DateTimeOffset DayStart(DateOnly day)
    {
        var zone = Time.LocalTimeZone;
        var local = day.ToDateTime(DayStartsAt, DateTimeKind.Unspecified);
        while (zone.IsInvalidTime(local))
        {
            local = local.AddMinutes(1);
        }

        var offset = zone.IsAmbiguousTime(local) ? zone.GetAmbiguousTimeOffsets(local).Max() : zone.GetUtcOffset(local);
        return new DateTimeOffset(local, offset);
    }

    /// <summary>The moment tomorrow starts.</summary>
    public DateTimeOffset NextDayStart() => DayStart(DayAt(Time.GetUtcNow()).AddDays(1));

    /// <summary>The time left until tomorrow starts, from one reading of the clock.</summary>
    public TimeSpan UntilNextDay()
    {
        var now = Time.GetUtcNow();
        return DayStart(DayAt(now).AddDays(1)) - now;
    }

    /// <summary>The day that contains <paramref name="moment"/>.</summary>
    public DateOnly DayAt(DateTimeOffset moment)
    {
        var date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(moment, Time.LocalTimeZone).DateTime);
        return moment >= DayStart(date) ? date : date.AddDays(-1);
    }
}
