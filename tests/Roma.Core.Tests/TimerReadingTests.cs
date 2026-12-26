using Roma.Core.Days;
using Roma.Core.Timers;
using Xunit;

namespace Roma.Core.Tests;

/// <summary>What a timer that another computer runs shows here, from its stored fields and this computer's clock.</summary>
public class TimerReadingTests
{
    private static readonly DateOnly Dec22 = new(2026, 12, 22);
    private static readonly DateTime Start = new(2026, 12, 22, 15, 0, 0, DateTimeKind.Utc);
    private static readonly TimerSetup HalfHour = TimerSetup.Countdown(30);
    private static readonly TimerSetup ThreeRounds = TimerSetup.FocusRounds(25, 5, 3);

    private static TimerRun Started(TimerSetup setup) => new()
    {
        Id = Guid.NewGuid(),
        ItemId = Guid.NewGuid(),
        ItemKind = ItemKind.OneOff,
        DeviceId = Guid.NewGuid(),
        Setup = setup,
        StartedAtUtc = Start,
        PhaseIndex = 0,
        PhaseEndsAtUtc = Start.AddMinutes(setup.FocusMinutes),
        State = TimerRunState.Running,
    };

    private static string? Read(TimerRun run, double minutesAfterStart) =>
        TimerReading.At(run, Start.AddMinutes(minutesAfterStart)) is { } reading
            ? $"{(reading.Phase.IsFocus ? "focus" : "break")} {reading.Phase.Round}, {reading.TimeLeft:h\\:mm\\:ss} left{(reading.IsPaused ? ", paused" : "")}"
            : null;

    [Fact]
    public void A_running_countdown_reads_the_time_until_its_stored_end()
    {
        var run = Started(HalfHour);

        Assert.Equal("focus 1, 0:30:00 left", Read(run, 0));
        Assert.Equal("focus 1, 0:17:30 left", Read(run, 12.5));
        Assert.Equal("focus 1, 0:00:01 left", Read(run, 30 - (1 / 60.0)));
    }

    [Fact]
    public void A_timer_whose_last_phase_must_have_ended_reads_as_nothing()
    {
        Assert.Null(Read(Started(HalfHour), 30));
        Assert.Null(Read(Started(HalfHour), 31));
        // Three rounds of 25 minutes with two breaks of 5.
        Assert.Equal("focus 3, 0:00:30 left", Read(Started(ThreeRounds), 84.5));
        Assert.Null(Read(Started(ThreeRounds), 85));
    }

    [Fact]
    public void Rounds_move_on_to_the_phases_that_must_have_begun_though_the_stored_one_is_older()
    {
        var run = Started(ThreeRounds);

        Assert.Equal("focus 1, 0:05:00 left", Read(run, 20));
        Assert.Equal("break 1, 0:05:00 left", Read(run, 25));
        Assert.Equal("break 1, 0:01:00 left", Read(run, 29));
        Assert.Equal("focus 2, 0:25:00 left", Read(run, 30));
        Assert.Equal("break 2, 0:02:00 left", Read(run, 58));
        Assert.Equal("focus 3, 0:10:00 left", Read(run, 75));
        // Stored in a break, it goes on from there.
        var inBreak = run with { PhaseIndex = 1, PhaseEndsAtUtc = Start.AddMinutes(30) };
        Assert.Equal("break 1, 0:01:00 left", Read(inBreak, 29));
        Assert.Equal("focus 2, 0:24:00 left", Read(inBreak, 31));
        Assert.Equal("focus 3, 0:10:00 left", Read(inBreak, 75));
        Assert.Null(Read(inBreak, 85));
    }

    [Fact]
    public void It_reads_what_the_engine_of_the_computer_that_runs_the_timer_shows()
    {
        var clock = TestClock.At(2026, 12, 22);
        var list = new Checklist(clock);
        var item = list.AddOneOffItem(Dec22, list.AddSection("Work").Id, "Write report");
        var engine = new TimerEngine(list, Guid.NewGuid());
        // The row as the other computer got it, before any phase ended.
        var stored = engine.Start(ItemKind.OneOff, item.Id, TimerSetup.FocusRounds(7, 3, 4)).Rows.OfType<TimerRun>().Single();

        for (var second = 0; second < 40 * 60; second += 37)
        {
            clock.Advance(TimeSpan.FromSeconds(37));
            engine.Tick();
            var reading = TimerReading.At(stored, clock.GetUtcNow().UtcDateTime);

            Assert.Equal((engine.Phase, engine.Current is null ? (TimeSpan?)null : engine.TimeLeft), (reading?.Phase, reading?.TimeLeft));
        }

        Assert.Null(engine.Current);
    }

    [Fact]
    public void A_paused_timer_stands_still_whatever_the_time_is()
    {
        var paused = Started(ThreeRounds) with { State = TimerRunState.Paused, PausedAtUtc = Start.AddMinutes(10) };

        Assert.Equal("focus 1, 0:15:00 left, paused", Read(paused, 10));
        Assert.Equal("focus 1, 0:15:00 left, paused", Read(paused, 600));
        Assert.Equal("focus 1, 0:15:00 left, paused", Read(paused, -600));
    }

    [Fact]
    public void A_paused_timer_reads_as_nothing_once_a_day_has_passed_since_the_pause()
    {
        const double Day = 24 * 60;
        var paused = Started(ThreeRounds) with { State = TimerRunState.Paused, PausedAtUtc = Start.AddMinutes(10) };

        Assert.Equal("focus 1, 0:15:00 left, paused", Read(paused, 10 + Day - (1 / 60.0)));
        Assert.Null(Read(paused, 10 + Day));
        Assert.Null(Read(paused, 10 + (30 * Day)));
        // Without a pause time nobody can tell how old it is.
        Assert.Equal("focus 1, 0:25:00 left, paused", Read(paused with { PausedAtUtc = null }, -Day));
        Assert.Equal("focus 1, 0:00:00 left, paused", Read(paused with { PausedAtUtc = null }, 30 * Day));
        // Resumed, it is a running timer with a new end.
        var resumed = paused with { State = TimerRunState.Running, PausedAtUtc = null, PhaseEndsAtUtc = Start.AddMinutes(10 + (2 * Day) + 15) };
        Assert.Equal("focus 1, 0:14:00 left", Read(resumed, 10 + (2 * Day) + 1));
    }

    [Fact]
    public void A_timer_that_was_paused_a_day_ago_does_not_cover_another_one()
    {
        var older = Started(HalfHour) with { State = TimerRunState.Paused, PausedAtUtc = Start.AddMinutes(20) };
        var newer = Started(HalfHour) with { State = TimerRunState.Paused, StartedAtUtc = Start.AddMinutes(5), PausedAtUtc = Start.AddMinutes(10) };

        Assert.Same(newer, TimerReading.Latest([older, newer], Start.AddMinutes(9).AddDays(1))!.Run);
        Assert.Same(older, TimerReading.Latest([older, newer], Start.AddMinutes(10).AddDays(1))!.Run);
        Assert.Null(TimerReading.Latest([older, newer], Start.AddMinutes(20).AddDays(1)));
    }

    [Fact]
    public void A_stopped_or_finished_timer_reads_as_nothing()
    {
        Assert.Null(Read(Started(HalfHour) with { State = TimerRunState.Stopped }, 5));
        Assert.Null(Read(Started(HalfHour) with { State = TimerRunState.Finished }, 5));
    }

    [Fact]
    public void A_clock_that_is_behind_reads_the_whole_phase_and_never_more()
    {
        var run = Started(ThreeRounds);

        Assert.Equal("focus 1, 0:25:00 left", Read(run, -4));
        Assert.Equal("focus 1, 0:25:00 left", Read(run, -60 * 24 * 365));
        Assert.Equal("focus 1, 0:24:00 left", Read(run, 1));
    }

    [Fact]
    public void A_clock_that_is_far_ahead_reads_nothing_and_takes_no_longer()
    {
        // As many rounds as a setup can hold, so counting them one by one would never end.
        var endless = Started(TimerSetup.FocusRounds(1, 1, int.MaxValue));

        Assert.Equal("focus 500001, 0:00:30 left", Read(endless, 1_000_000.5));
        Assert.Equal("break 500001, 0:00:30 left", Read(endless, 1_000_001.5));
        Assert.Null(TimerReading.At(Started(ThreeRounds), DateTime.MaxValue));
        Assert.Equal(TimeSpan.FromMinutes(25), TimerReading.At(Started(ThreeRounds), DateTime.MinValue)!.TimeLeft);
        Assert.Null(TimerReading.At(Started(HalfHour) with { PhaseEndsAtUtc = DateTime.MinValue }, Start));
        Assert.Equal(TimeSpan.FromMinutes(30), TimerReading.At(Started(HalfHour) with { PhaseEndsAtUtc = DateTime.MaxValue }, Start)!.TimeLeft);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    [InlineData(int.MaxValue)]
    public void A_phase_that_the_setup_does_not_have_reads_as_nothing(int phaseIndex)
    {
        Assert.Null(TimerReading.At(Started(HalfHour) with { PhaseIndex = phaseIndex }, Start));
        Assert.Null(TimerReading.At(Started(HalfHour) with { PhaseIndex = phaseIndex, State = TimerRunState.Paused, PausedAtUtc = Start }, Start));
    }

    [Fact]
    public void A_paused_timer_without_a_pause_time_or_paused_after_its_end_still_reads()
    {
        var run = Started(HalfHour) with { State = TimerRunState.Paused };

        Assert.Equal("focus 1, 0:20:00 left, paused", Read(run, 10));
        Assert.Equal("focus 1, 0:00:00 left, paused", Read(run with { PausedAtUtc = Start.AddMinutes(45) }, 10));
    }

    [Fact]
    public void Of_several_timers_a_running_one_shows_before_a_paused_one_and_then_the_newest()
    {
        var now = Start.AddMinutes(10);
        var paused = Started(HalfHour) with { State = TimerRunState.Paused, PausedAtUtc = Start.AddMinutes(5), StartedAtUtc = Start.AddMinutes(4) };
        var older = Started(HalfHour);
        var newer = Started(ThreeRounds) with { StartedAtUtc = Start.AddMinutes(2), PhaseEndsAtUtc = Start.AddMinutes(27) };
        var ended = Started(TimerSetup.Countdown(5)) with { StartedAtUtc = Start.AddMinutes(3) };
        var stopped = Started(HalfHour) with { State = TimerRunState.Stopped, StartedAtUtc = Start.AddMinutes(9) };

        Assert.Same(newer, TimerReading.Latest([paused, older, newer, ended, stopped], now)!.Run);
        Assert.Same(older, TimerReading.Latest([stopped, paused, older, ended], now)!.Run);
        Assert.Same(paused, TimerReading.Latest([ended, paused, stopped], now)!.Run);
        Assert.Null(TimerReading.Latest([ended, stopped], now));
        Assert.Null(TimerReading.Latest([], now));
    }
}
