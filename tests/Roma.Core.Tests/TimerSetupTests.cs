using Roma.Core.Days;
using Xunit;

namespace Roma.Core.Tests;

public class TimerSetupTests
{
    [Fact]
    public void A_countdown_has_one_round_and_no_break()
    {
        var setup = TimerSetup.Countdown(30);

        Assert.Equal(TimerKind.Countdown, setup.Kind);
        Assert.Equal((30, 0, 1), (setup.FocusMinutes, setup.BreakMinutes, setup.Rounds));
        Assert.Equal("30 min", setup.Describe());
    }

    [Fact]
    public void Rounds_default_to_four()
    {
        var setup = TimerSetup.FocusRounds(50, 10);

        Assert.Equal(TimerKind.Rounds, setup.Kind);
        Assert.Equal(4, setup.Rounds);
        Assert.Equal("4 x 50/10", setup.Describe());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(601)]
    public void Custom_lengths_are_1_to_600_minutes(int minutes)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => TimerSetup.Countdown(minutes));
        Assert.Throws<ArgumentOutOfRangeException>(() => TimerSetup.FocusRounds(minutes, 5));
        Assert.Throws<ArgumentOutOfRangeException>(() => TimerSetup.FocusRounds(25, minutes));
    }

    [Fact]
    public void The_length_limits_are_allowed()
    {
        Assert.Equal(1, TimerSetup.Countdown(1).FocusMinutes);
        Assert.Equal(600, TimerSetup.Countdown(600).FocusMinutes);
        Assert.Equal(600, TimerSetup.FocusRounds(600, 600, 1).BreakMinutes);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    public void Round_counts_are_1_to_99(int rounds)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => TimerSetup.FocusRounds(25, 5, rounds));
    }

    [Fact]
    public void Setups_compare_by_value()
    {
        Assert.Equal(TimerSetup.FocusRounds(25, 5), TimerSetup.FocusRounds(25, 5, 4));
        Assert.NotEqual(TimerSetup.Countdown(25), TimerSetup.FocusRounds(25, 5, 1));
    }

    [Fact]
    public void Stored_values_rebuild_the_same_setup()
    {
        Assert.Equal(TimerSetup.Countdown(45), TimerSetup.FromValues(TimerKind.Countdown, 45, 0, 1));
        Assert.Equal(TimerSetup.FocusRounds(25, 5, 3), TimerSetup.FromValues(TimerKind.Rounds, 25, 5, 3));
        Assert.Throws<ArgumentException>(() => TimerSetup.FromValues(TimerKind.Countdown, 45, 5, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => TimerSetup.FromValues(TimerKind.Rounds, 25, 0, 4));
    }

    [Fact]
    public void Presets_are_the_fixed_picker_choices()
    {
        Assert.Equal([15, 25, 30, 45, 60], TimerPresets.Countdowns.Select(p => p.FocusMinutes));
        Assert.Equal(["4 x 25/5", "4 x 50/10"], TimerPresets.Rounds.Select(p => p.Describe()));
    }
}
