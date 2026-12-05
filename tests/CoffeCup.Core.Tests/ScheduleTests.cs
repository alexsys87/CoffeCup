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

    [Fact]
    public void Extra_windows_of_a_day_are_active()
    {
        var s = Schedule(DayOfWeek.Monday, "9:00", "13:00");
        s.Days[(int)DayOfWeek.Monday].Extra.Add(new TimeWindow { Start = new(14, 0, 0), End = new(18, 0, 0) });

        Assert.True(ScheduleEvaluator.IsActive(s, Mon(12, 59)));
        Assert.False(ScheduleEvaluator.IsActive(s, Mon(13, 30)));
        Assert.True(ScheduleEvaluator.IsActive(s, Mon(14)));
        Assert.False(ScheduleEvaluator.IsActive(s, Mon(18)));
        Assert.Equal(Mon(13), ScheduleEvaluator.NextChange(s, Mon(10)));
        Assert.Equal(Mon(14), ScheduleEvaluator.NextChange(s, Mon(13, 30)));
    }

    [Fact]
    public void Extra_overnight_window_continues_into_the_next_day()
    {
        var s = Schedule(DayOfWeek.Monday, "9:00", "12:00");
        s.Days[(int)DayOfWeek.Monday].Extra.Add(new TimeWindow { Start = new(23, 0, 0), End = new(2, 0, 0) });

        Assert.True(ScheduleEvaluator.IsActive(s, Mon(1).AddDays(1)));
        Assert.False(ScheduleEvaluator.IsActive(s, Mon(2).AddDays(1)));
    }

    [Fact]
    public void Overlapping_windows_merge()
    {
        var s = Schedule(DayOfWeek.Monday, "9:00", "13:00");
        s.Days[(int)DayOfWeek.Monday].Extra.Add(new TimeWindow { Start = new(12, 0, 0), End = new(15, 0, 0) });

        Assert.Equal(Mon(15), ScheduleEvaluator.NextChange(s, Mon(10)));
        Assert.Equal(Mon(9).AddDays(7), ScheduleEvaluator.NextStart(s, Mon(10)));
    }

    [Fact]
    public void Day_off_skips_its_windows_but_not_the_night_before()
    {
        var s = Schedule(DayOfWeek.Monday, "22:00", "07:00");
        s.Days[(int)DayOfWeek.Tuesday] = new DaySchedule { Enabled = true, Start = new(9, 0, 0), End = new(18, 0, 0) };
        var tuesday = DateOnly.FromDateTime(Mon(0).AddDays(1));
        s.Exceptions.Add(new DayOffRange { From = tuesday, To = tuesday });

        Assert.True(ScheduleEvaluator.IsActive(s, Mon(23)));
        Assert.True(ScheduleEvaluator.IsActive(s, Mon(6).AddDays(1)));       // Monday's night still ends at 07:00
        Assert.False(ScheduleEvaluator.IsActive(s, Mon(12).AddDays(1)));     // Tuesday's own window is off
        Assert.Equal(Mon(7).AddDays(1), ScheduleEvaluator.NextChange(s, Mon(23)));
    }

    [Fact]
    public void Vacation_is_skipped_by_next_change_and_next_start()
    {
        var s = Schedule(DayOfWeek.Monday, "9:00", "18:00");
        var monday = DateOnly.FromDateTime(Mon(0));
        s.Exceptions.Add(new DayOffRange { From = monday, To = monday.AddDays(13) });

        Assert.False(ScheduleEvaluator.IsActive(s, Mon(12)));
        Assert.False(ScheduleEvaluator.IsActive(s, Mon(12).AddDays(7)));
        Assert.Equal(Mon(9).AddDays(14), ScheduleEvaluator.NextChange(s, Mon(8)));
        Assert.Equal(Mon(9).AddDays(14), ScheduleEvaluator.NextStart(s, Mon(8)));
    }

    [Fact]
    public void Next_start_skips_the_window_that_already_runs()
    {
        var s = Schedule(DayOfWeek.Monday, "3:00", "4:00");

        Assert.Equal(Mon(3), ScheduleEvaluator.NextStart(s, Mon(2, 59)));
        Assert.Equal(Mon(3).AddDays(7), ScheduleEvaluator.NextStart(s, Mon(3, 30)));
    }

    [Fact]
    public void Next_start_is_not_a_continuation_after_midnight()
    {
        // Monday 22:00–00:00 and Tuesday 00:00–07:00 are one period: it starts at 22:00 only.
        var s = Schedule(DayOfWeek.Monday, "22:00", "0:00");
        s.Days[(int)DayOfWeek.Tuesday] = new DaySchedule { Enabled = true, Start = new(0, 0, 0), End = new(7, 0, 0) };

        Assert.Equal(Mon(22).AddDays(7), ScheduleEvaluator.NextStart(s, Mon(23)));
    }

    [Fact]
    public void Next_start_is_null_without_windows()
    {
        var s = new WeeklySchedule { Enabled = true };

        Assert.Null(ScheduleEvaluator.NextStart(s, Mon(12)));

        var off = Schedule(DayOfWeek.Monday, "9:00", "18:00");
        off.Enabled = false;
        Assert.Null(ScheduleEvaluator.NextStart(off, Mon(8)));
    }

    [Fact]
    public void Normalize_repairs_extra_windows_and_exceptions()
    {
        var day = new DateOnly(2026, 12, 31);
        var s = new WeeklySchedule
        {
            Exceptions = [null!, new DayOffRange { From = day, To = day.AddDays(-3) }],
        };
        s.Days[1].Extra = null!;
        s.Normalize();

        Assert.Empty(s.Days[1].Extra);
        var e = Assert.Single(s.Exceptions);
        Assert.Equal(day.AddDays(-3), e.From);
        Assert.Equal(day, e.To);
    }
}
