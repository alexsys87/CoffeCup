namespace CoffeCup.Core.Awake;

/// <summary>Answers whether a <see cref="WeeklySchedule"/> asks to keep awake at a given local time.</summary>
public static class ScheduleEvaluator
{
    /// <summary>True when <paramref name="now"/> falls into the window of its day or into the part of yesterday's window that runs past midnight.</summary>
    public static bool IsActive(WeeklySchedule schedule, DateTime now)
    {
        if (!schedule.Enabled || schedule.Days.Count < 7)
        {
            return false;
        }

        var time = now.TimeOfDay;
        var today = schedule[now.DayOfWeek];
        if (today.Enabled)
        {
            if (today.Start == today.End)
            {
                return true;
            }

            if (today.Start < today.End ? time >= today.Start && time < today.End : time >= today.Start)
            {
                return true;
            }
        }

        var yesterday = schedule[now.AddDays(-1).DayOfWeek];
        return yesterday.Enabled && yesterday.End < yesterday.Start && time < yesterday.End;
    }

    /// <summary>
    /// The next moment (after <paramref name="now"/>, within a week) where <see cref="IsActive"/> changes,
    /// or null when it never changes. Minute resolution.
    /// </summary>
    public static DateTime? NextChange(WeeklySchedule schedule, DateTime now)
    {
        var current = IsActive(schedule, now);
        var candidates = new SortedSet<DateTime>();
        for (var d = -1; d <= 7; d++)
        {
            var day = now.Date.AddDays(d);
            var rule = schedule.Days.Count == 7 ? schedule[day.DayOfWeek] : null;
            if (rule is not { Enabled: true })
            {
                // Midnight of a disabled day can end yesterday's all-day window.
                candidates.Add(day);
                continue;
            }

            candidates.Add(day + rule.Start);
            candidates.Add(rule.End <= rule.Start ? day.AddDays(1) + rule.End : day + rule.End);
            candidates.Add(day);
        }

        foreach (var t in candidates)
        {
            if (t > now && IsActive(schedule, t) != current)
            {
                return t;
            }
        }

        return null;
    }
}
