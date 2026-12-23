namespace Roma.Core.Tests;

/// <summary>A settable clock in a fixed time zone, so tests never read the real time or the machine's zone.</summary>
internal sealed class TestClock(DateTimeOffset now, TimeZoneInfo zone) : TimeProvider
{
    public static readonly TimeZoneInfo UtcMinus6 =
        TimeZoneInfo.CreateCustomTimeZone("Test-0600", TimeSpan.FromHours(-6), "Test-0600", "Test-0600");

    public DateTimeOffset Now { get; set; } = now;

    public override TimeZoneInfo LocalTimeZone => zone;

    public override DateTimeOffset GetUtcNow() => Now.ToUniversalTime();

    /// <summary>A clock at the given local time in UTC-6.</summary>
    public static TestClock At(int year, int month, int day, int hour = 9, int minute = 0) =>
        new(new DateTimeOffset(year, month, day, hour, minute, 0, TimeSpan.FromHours(-6)), UtcMinus6);

    public void Advance(TimeSpan by) => Now += by;
}
