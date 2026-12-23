using Roma.Core.Days;
using Xunit;

namespace Roma.Core.Tests;

public class DayClockTests
{
    [Fact]
    public void The_next_day_starts_at_local_midnight()
    {
        var clock = TestClock.At(2026, 12, 22, 22, 30);
        var days = new DayClock(clock);

        Assert.Equal(new DateTimeOffset(2026, 12, 23, 0, 0, 0, TimeSpan.FromHours(-6)), days.NextDayStart());
        Assert.Equal(TimeSpan.FromMinutes(90), days.UntilNextDay());
    }

    [Fact]
    public void The_next_day_start_moves_once_midnight_passes()
    {
        var clock = TestClock.At(2026, 12, 22, 23, 59);
        var days = new DayClock(clock);
        var first = days.NextDayStart();

        clock.Advance(TimeSpan.FromMinutes(1));

        Assert.Equal(new DateOnly(2026, 12, 23), days.Today);
        Assert.Equal(first.AddDays(1), days.NextDayStart());
    }

    [Fact]
    public void A_clock_change_that_skips_midnight_starts_the_day_at_the_first_real_time()
    {
        // Clocks jump from 00:00 to 01:00 on March 8, 2026 in this zone.
        var zone = MidnightDstZone();
        var clock = new TestClock(new DateTimeOffset(2026, 3, 7, 20, 0, 0, TimeSpan.FromHours(-3)), zone);
        var days = new DayClock(clock);

        var start = days.NextDayStart();

        Assert.Equal(new DateTimeOffset(2026, 3, 8, 1, 0, 0, TimeSpan.FromHours(-2)), start);
        // 20:00 at UTC-3 is 23:00 UTC; 01:00 at UTC-2 is 03:00 UTC.
        Assert.Equal(TimeSpan.FromHours(4), days.UntilNextDay());

        clock.Now = start;
        Assert.Equal(new DateOnly(2026, 3, 8), days.Today);
    }

    [Fact]
    public void A_clock_change_that_repeats_midnight_starts_the_day_at_the_first_midnight()
    {
        // Clocks go back from 00:59:59 to 00:00 on November 1, 2026 in this zone.
        var zone = MidnightDstZone();
        var clock = new TestClock(new DateTimeOffset(2026, 10, 31, 22, 0, 0, TimeSpan.FromHours(-2)), zone);
        var days = new DayClock(clock);

        Assert.Equal(new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.FromHours(-2)), days.NextDayStart());
        Assert.Equal(TimeSpan.FromHours(2), days.UntilNextDay());
    }

    private static TimeZoneInfo MidnightDstZone()
    {
        var start = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 0, 0, 0), 3, 8);
        var end = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 1, 0, 0), 11, 1);
        var rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
            new DateTime(2000, 1, 1), new DateTime(2099, 12, 31), TimeSpan.FromHours(1), start, end);
        return TimeZoneInfo.CreateCustomTimeZone("Test-Midnight-DST", TimeSpan.FromHours(-3), "Test", "Test", "Test DST", [rule]);
    }
}
