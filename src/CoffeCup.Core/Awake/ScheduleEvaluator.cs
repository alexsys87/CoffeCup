namespace CoffeCup.Core.Awake;

/// <summary>Answers whether a <see cref="WeeklySchedule"/> asks to keep awake at a given local time.</summary>
public static class ScheduleEvaluator
{
    /// <summary>How far <see cref="NextChange"/> looks ahead: long enough to see past a vacation.</summary>
    public const int DefaultHorizonDays = 31;

    /// <summary>
    /// True when <paramref name="now"/> falls into a window of its day or into the part of a yesterday's window
    /// that runs past midnight. Windows of days off (<see cref="WeeklySchedule.Exceptions"/>) do not start;
    /// a window that started the evening before a day off still runs to its end.
    /// </summary>
    public static bool IsActive(WeeklySchedule schedule, DateTime now)
    {
        if (!schedule.Enabled || schedule.Days.Count < 7)
        {
            return false;
        }

        var time = now.TimeOfDay;
        if (RuleFor(schedule, now.Date) is { } today)
        {
            foreach (var (start, end) in today.Windows())
            {
                if (start == end || (start < end ? time >= start && time < end : time >= start))
                {
                    return true;
                }
            }
        }

        if (RuleFor(schedule, now.Date.AddDays(-1)) is { } yesterday)
        {
            foreach (var (start, end) in yesterday.Windows())
            {
                if (end < start && time < end)
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// The next moment (after <paramref name="now"/>, within <paramref name="horizonDays"/>) where <see cref="IsActive"/>
    /// changes, or null when it does not change. Minute resolution.
    /// </summary>
    public static DateTime? NextChange(WeeklySchedule schedule, DateTime now, int horizonDays = DefaultHorizonDays)
    {
        if (!schedule.Enabled)
        {
            return null;
        }

        var current = IsActive(schedule, now);
        foreach (var t in Candidates(schedule, now, horizonDays))
        {
            if (IsActive(schedule, t) != current)
            {
                return t;
            }
        }

        return null;
    }

    /// <summary>
    /// The next moment after <paramref name="now"/> where a keep-awake period begins (inactive just before, active from it),
    /// within <paramref name="horizonDays"/>; null when none. Used for the wake timer.
    /// </summary>
    public static DateTime? NextStart(WeeklySchedule schedule, DateTime now, int horizonDays = 366)
    {
        if (!schedule.Enabled)
        {
            return null;
        }

        foreach (var t in Candidates(schedule, now, horizonDays))
        {
            if (IsActive(schedule, t) && !IsActive(schedule, t.AddTicks(-1)))
            {
                return t;
            }
        }

        return null;
    }

    /// <summary>The enabled rule of the date's weekday, or null for a disabled day or a day off.</summary>
    private static DaySchedule? RuleFor(WeeklySchedule schedule, DateTime date)
    {
        var rule = schedule[date.DayOfWeek];
        return rule.Enabled && !schedule.IsDayOff(DateOnly.FromDateTime(date)) ? rule : null;
    }

    /// <summary>Every moment after <paramref name="now"/> where the state may change, in order: window starts, ends and midnights.</summary>
    private static SortedSet<DateTime> Candidates(WeeklySchedule schedule, DateTime now, int horizonDays)
    {
        var result = new SortedSet<DateTime>();
        if (schedule.Days.Count < 7)
        {
            return result;
        }

        for (var d = -1; d <= horizonDays; d++)
        {
            var day = now.Date.AddDays(d);

            // Midnight can end yesterday's all-day window or begin a day off.
            Add(day);
            if (!schedule[day.DayOfWeek].Enabled)
            {
                continue;
            }

            foreach (var (start, end) in schedule[day.DayOfWeek].Windows())
            {
                Add(day + start);
                Add(end <= start ? day.AddDays(1) + end : day + end);
            }
        }

        return result;

        void Add(DateTime t)
        {
            if (t > now)
            {
                result.Add(t);
            }
        }
    }
}
