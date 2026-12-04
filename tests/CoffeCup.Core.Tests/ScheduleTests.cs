using CoffeCup.Core.Awake;

namespace CoffeCup.Core.Tests;

public sealed class ScheduleTests
{
    // 2026-12-07 is a Monday.
    private static DateTime Mon(int h, int m = 0) => new(2026, 12, 7, h, m, 0);

    private static WeeklySchedule Schedule(DayOfWeek day, string start, string end)
    {
        var s = new WeeklySchedule { Enabled = true };
        Assert.True(TimeText.TryParse(start, out var a));
        Assert.True(TimeText.TryParse(end, out var b));
        s.Days[(int)day] = new DaySchedule { Enabled = true, Start = a, End = b };
        return s;
    }

    [Theory]
    [InlineData(8, 59, false)]
    [InlineData(9, 0, true)]
    [InlineData(17, 59, true)]
    [InlineData(18, 0, false)]
    public void Daytime_window_includes_start_and_excludes_end(int h, int m, bool expected) =>
        Assert.Equal(expected, ScheduleEvaluator.IsActive(Schedule(DayOfWeek.Monday, "9:00", "18:00"), Mon(h, m)));

    [Fact]
    public void Overnight_window_continues_into_the_next_day()
    {
        var s = Schedule(DayOfWeek.Monday, "22:00", "07:00");

        Assert.False(ScheduleEvaluator.IsActive(s, Mon(21, 59)));
        Assert.True(ScheduleEvaluator.IsActive(s, Mon(23, 30)));
        Assert.True(ScheduleEvaluator.IsActive(s, Mon(23, 30).AddHours(7)));   // Tuesday 06:30
        Assert.False(ScheduleEvaluator.IsActive(s, Mon(7, 0).AddDays(1)));     // Tuesday 07:00
        Assert.False(ScheduleEvaluator.IsActive(s, Mon(3, 0)));               // Monday morning belongs to Sunday
    }

    [Fact]
    public void Noon_to_seven_runs_overnight()
    {
        var s = Schedule(DayOfWeek.Monday, "12:00", "7:00");

        Assert.True(ScheduleEvaluator.IsActive(s, Mon(12, 0)));
        Assert.True(ScheduleEvaluator.IsActive(s, Mon(6, 59).AddDays(1)));
        Assert.False(ScheduleEvaluator.IsActive(s, Mon(8, 0).AddDays(1)));
    }

    [Fact]
    public void Equal_times_mean_the_whole_day()
    {
        var s = Schedule(DayOfWeek.Monday, "0:00", "0:00");

        Assert.True(ScheduleEvaluator.IsActive(s, Mon(0, 0)));
        Assert.True(ScheduleEvaluator.IsActive(s, Mon(23, 59)));
        Assert.False(ScheduleEvaluator.IsActive(s, Mon(0, 0).AddDays(1)));
    }

    [Fact]
    public void Disabled_schedule_or_day_is_never_active()
    {
        var s = Schedule(DayOfWeek.Monday, "9:00", "18:00");
        s.Enabled = false;
        Assert.False(ScheduleEvaluator.IsActive(s, Mon(12)));

        s.Enabled = true;
        Assert.False(ScheduleEvaluator.IsActive(s, Mon(12).AddDays(1)));
    }

    [Fact]
    public void Next_change_is_found()
    {
        var s = Schedule(DayOfWeek.Monday, "22:00", "07:00");

        Assert.Equal(Mon(22), ScheduleEvaluator.NextChange(s, Mon(12)));
        Assert.Equal(Mon(7).AddDays(1), ScheduleEvaluator.NextChange(s, Mon(23)));
        Assert.Equal(Mon(22).AddDays(7), ScheduleEvaluator.NextChange(s, Mon(8).AddDays(1)));
    }

    [Fact]
    public void Normalize_repairs_the_day_list()
    {
        var s = new WeeklySchedule { Days = [new DaySchedule()] };
        s.Normalize();
        Assert.Equal(7, s.Days.Count);
    }
}
