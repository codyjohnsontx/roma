namespace Roma.Core.Days;

/// <summary>Today's local date and the next local midnight, from an injected <see cref="TimeProvider"/>.</summary>
public sealed class DayClock(TimeProvider time)
{
    public TimeProvider Time { get; } = time;

    public DateOnly Today => DateOnly.FromDateTime(Time.GetLocalNow().DateTime);

    public DateTime UtcNow => Time.GetUtcNow().UtcDateTime;

    /// <summary>
    /// The first moment of tomorrow in local time. When a clock change skips midnight,
    /// this is the first local time that exists that day.
    /// </summary>
    public DateTimeOffset NextDayStart()
    {
        var zone = Time.LocalTimeZone;
        var local = Today.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        while (zone.IsInvalidTime(local))
        {
            local = local.AddMinutes(1);
        }

        var offset = zone.IsAmbiguousTime(local) ? zone.GetAmbiguousTimeOffsets(local).Max() : zone.GetUtcOffset(local);
        return new DateTimeOffset(local, offset);
    }

    public TimeSpan UntilNextDay() => NextDayStart() - Time.GetUtcNow();
}
