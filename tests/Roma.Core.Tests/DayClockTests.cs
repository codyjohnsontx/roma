using Roma.Core.Days;
using Xunit;

namespace Roma.Core.Tests;

public class DayClockTests
{
    private static readonly TimeSpan Minus6 = TimeSpan.FromHours(-6);

    [Fact]
    public void The_day_starts_at_4_AM()
    {
        Assert.Equal(new TimeOnly(4, 0), DayClock.DayStartsAt);
    }

    [Fact]
    public void At_3_59_it_is_still_the_day_before_and_at_4_00_the_new_day_starts()
    {
        var clock = TestClock.At(2026, 12, 23, 3, 59);
        var days = new DayClock(clock);

        Assert.Equal(new DateOnly(2026, 12, 22), days.Today);
        Assert.Equal(new DateTimeOffset(2026, 12, 23, 4, 0, 0, Minus6), days.NextDayStart());
        Assert.Equal(TimeSpan.FromMinutes(1), days.UntilNextDay());

        clock.Advance(TimeSpan.FromMinutes(1));

        Assert.Equal(new DateOnly(2026, 12, 23), days.Today);
        Assert.Equal(new DateTimeOffset(2026, 12, 24, 4, 0, 0, Minus6), days.NextDayStart());
    }

    [Fact]
    public void Midnight_does_not_start_a_new_day()
    {
        var clock = TestClock.At(2026, 12, 22, 23, 59);
        var days = new DayClock(clock);

        clock.Advance(TimeSpan.FromMinutes(1));

        Assert.Equal(new DateOnly(2026, 12, 22), days.Today);
        Assert.Equal(TimeSpan.FromHours(4), days.UntilNextDay());
    }

    [Fact]
    public void Today_follows_the_local_time_zone()
    {
        // 2026-12-22 18:30 UTC is 12:30 PM on Dec 22 in UTC-6 and 3:30 AM on Dec 23 in UTC+9.
        var instant = new DateTimeOffset(2026, 12, 22, 18, 30, 0, TimeSpan.Zero);
        var plus9 = TimeZoneInfo.CreateCustomTimeZone("Test+0900", TimeSpan.FromHours(9), "Test+0900", "Test+0900");

        Assert.Equal(new DateOnly(2026, 12, 22), new DayClock(new TestClock(instant, TestClock.UtcMinus6)).Today);
        Assert.Equal(new DateOnly(2026, 12, 22), new DayClock(new TestClock(instant, plus9)).Today);
        Assert.Equal(new DateOnly(2026, 12, 23), new DayClock(new TestClock(instant.AddMinutes(30), plus9)).Today);
    }

    [Fact]
    public void A_clock_change_that_skips_4_AM_starts_the_day_at_the_first_real_time_after_it()
    {
        // In this zone clocks jump from 04:00 (UTC-3) to 05:00 (UTC-2) on March 8, 2026.
        var clock = new TestClock(new DateTimeOffset(2026, 3, 8, 3, 59, 0, TimeSpan.FromHours(-3)), DstAt4Zone());
        var days = new DayClock(clock);

        Assert.Equal(new DateOnly(2026, 3, 7), days.Today);
        var start = days.NextDayStart();
        Assert.Equal(new DateTimeOffset(2026, 3, 8, 5, 0, 0, TimeSpan.FromHours(-2)), start);
        // 03:59 at UTC-3 and 05:00 at UTC-2 are one minute apart.
        Assert.Equal(TimeSpan.FromMinutes(1), days.UntilNextDay());

        clock.Now = start;
        Assert.Equal(new DateOnly(2026, 3, 8), days.Today);
    }

    [Fact]
    public void A_clock_change_that_repeats_4_AM_starts_the_day_at_the_first_4_AM_and_does_not_go_back()
    {
        // In this zone clocks go back from 04:30 (UTC-2) to 03:30 (UTC-3) on November 1, 2026,
        // so local times from 03:30 to 04:29 happen twice.
        var zone = DstAt4Zone();
        var clock = new TestClock(new DateTimeOffset(2026, 11, 1, 3, 59, 0, TimeSpan.FromHours(-2)), zone);
        var days = new DayClock(clock);

        Assert.Equal(new DateOnly(2026, 10, 31), days.Today);
        Assert.Equal(new DateTimeOffset(2026, 11, 1, 4, 0, 0, TimeSpan.FromHours(-2)), days.NextDayStart());
        Assert.Equal(TimeSpan.FromMinutes(1), days.UntilNextDay());

        clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(new DateOnly(2026, 11, 1), days.Today);

        // 45 minutes later the local clock reads 03:45 again, but the day has already started.
        clock.Advance(TimeSpan.FromMinutes(45));
        Assert.Equal(new DateTimeOffset(2026, 11, 1, 3, 45, 0, TimeSpan.FromHours(-3)), TimeZoneInfo.ConvertTime(clock.GetUtcNow(), zone));
        Assert.Equal(new DateOnly(2026, 11, 1), days.Today);
        Assert.Equal(new DateTimeOffset(2026, 11, 2, 4, 0, 0, TimeSpan.FromHours(-3)), days.NextDayStart());
    }

    [Fact]
    public void A_clock_change_ending_between_whole_minutes_starts_the_day_at_its_exact_end()
    {
        // In this zone clocks jump from 03:00:30 (UTC-3) to 04:00:30 (UTC-2) on March 8, 2026,
        // so 04:00:00 to 04:00:29 never happen and the day starts at 04:00:30.
        var start = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 3, 0, 30), 3, 8);
        var end = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 4, 30, 0), 11, 1);
        var rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
            new DateTime(2000, 1, 1), new DateTime(2099, 12, 31), TimeSpan.FromHours(1), start, end);
        var zone = TimeZoneInfo.CreateCustomTimeZone("Test-Seconds-DST", TimeSpan.FromHours(-3), "Test", "Test", "Test DST", [rule]);
        var clock = new TestClock(new DateTimeOffset(2026, 3, 8, 3, 0, 0, TimeSpan.FromHours(-3)), zone);
        var days = new DayClock(clock);

        var dayStart = days.NextDayStart();

        Assert.Equal(new DateTimeOffset(2026, 3, 8, 4, 0, 30, TimeSpan.FromHours(-2)), dayStart);
        Assert.Equal(TimeSpan.FromSeconds(30), days.UntilNextDay());
        clock.Now = dayStart;
        Assert.Equal(new DateOnly(2026, 3, 8), days.Today);
    }

    [Fact]
    public void The_time_left_reads_the_clock_once()
    {
        // A clock that moves forward on every read, so a second read would cross 4:00 AM.
        var clock = new SteppingClock(new DateTimeOffset(2026, 12, 23, 3, 59, 59, 999, Minus6), TimeSpan.FromMilliseconds(2));
        var days = new DayClock(clock);

        Assert.Equal(TimeSpan.FromMilliseconds(1), days.UntilNextDay());
    }

    private sealed class SteppingClock(DateTimeOffset start, TimeSpan step) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public override TimeZoneInfo LocalTimeZone => TestClock.UtcMinus6;

        public override DateTimeOffset GetUtcNow()
        {
            var now = _now;
            _now += step;
            return now.ToUniversalTime();
        }
    }

    private static TimeZoneInfo DstAt4Zone()
    {
        var start = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 4, 0, 0), 3, 8);
        var end = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 4, 30, 0), 11, 1);
        var rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
            new DateTime(2000, 1, 1), new DateTime(2099, 12, 31), TimeSpan.FromHours(1), start, end);
        return TimeZoneInfo.CreateCustomTimeZone("Test-4AM-DST", TimeSpan.FromHours(-3), "Test", "Test", "Test DST", [rule]);
    }
}
