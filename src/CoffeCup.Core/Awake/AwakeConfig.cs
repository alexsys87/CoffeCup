namespace CoffeCup.Core.Awake;

/// <summary>Everything that decides when the computer is kept awake. Persisted in settings.json.</summary>
public sealed class AwakeConfig
{
    public WeeklySchedule Schedule { get; set; } = new();

    public TriggerSettings Triggers { get; set; } = new();

    public DisplaySettings Display { get; set; } = new();

    public PowerSettings Power { get; set; } = new();
}

/// <summary>Keep-awake windows for each day of the week.</summary>
public sealed class WeeklySchedule
{
    public bool Enabled { get; set; }

    /// <summary>Seven entries indexed by <see cref="DayOfWeek"/> (Sunday = 0).</summary>
    public List<DaySchedule> Days { get; set; } = CreateDefaultDays();

    /// <summary>Days off (holidays, vacations): no window starts on these dates.</summary>
    public List<DayOffRange> Exceptions { get; set; } = [];

    /// <summary>Wake the computer from sleep or hibernation when a window starts (a wake timer).</summary>
    public bool WakeToStart { get; set; }

    public DaySchedule this[DayOfWeek day] => Days[(int)day];

    /// <summary>The date is inside one of the <see cref="Exceptions"/>.</summary>
    public bool IsDayOff(DateOnly date) => Exceptions.Any(e => e.Contains(date));

    public static List<DaySchedule> CreateDefaultDays() =>
        Enumerable.Range(0, 7).Select(_ => new DaySchedule()).ToList();

    /// <summary>Repairs a list loaded from an older or edited settings file.</summary>
    public void Normalize()
    {
        Days ??= CreateDefaultDays();
        while (Days.Count < 7)
        {
            Days.Add(new DaySchedule());
        }

        if (Days.Count > 7)
        {
            Days.RemoveRange(7, Days.Count - 7);
        }

        for (var i = 0; i < Days.Count; i++)
        {
            Days[i] ??= new DaySchedule();
            Days[i].Extra ??= [];
            Days[i].Extra.RemoveAll(w => w is null);
        }

        Exceptions ??= [];
        Exceptions.RemoveAll(e => e is null);
        foreach (var e in Exceptions)
        {
            if (e.To < e.From)
            {
                (e.From, e.To) = (e.To, e.From);
            }
        }
    }
}

/// <summary>Days off: dates without keep-awake windows, both ends included ("Dec 31 – Jan 8").</summary>
public sealed class DayOffRange
{
    public DateOnly From { get; set; }

    public DateOnly To { get; set; }

    public bool Contains(DateOnly date) => date >= From && date <= To;
}

/// <summary>A window of a day: <see cref="End"/> before <see cref="Start"/> runs past midnight, equal times mean the whole day.</summary>
public sealed class TimeWindow
{
    public TimeSpan Start { get; set; }

    public TimeSpan End { get; set; }
}

/// <summary>
/// Keep-awake windows that start on one day of the week. <see cref="End"/> before <see cref="Start"/> means the
/// window continues past midnight into the next day (22:00–07:00); equal times mean the whole day.
/// </summary>
public sealed class DaySchedule
{
    public bool Enabled { get; set; }

    public TimeSpan Start { get; set; } = new(9, 0, 0);

    public TimeSpan End { get; set; } = new(18, 0, 0);

    /// <summary>More windows of the same day ("9–13 and 14–18"); <see cref="Start"/>/<see cref="End"/> is the first one.</summary>
    public List<TimeWindow> Extra { get; set; } = [];

    /// <summary>The first window and the extra ones.</summary>
    public IEnumerable<(TimeSpan Start, TimeSpan End)> Windows()
    {
        yield return (Start, End);
        foreach (var w in Extra)
        {
            yield return (w.Start, w.End);
        }
    }
}

/// <summary>Automatic keep-awake triggers based on what the computer is doing.</summary>
public sealed class TriggerSettings
{
    public bool CpuEnabled { get; set; }

    /// <summary>Total CPU load, percent.</summary>
    public int CpuPercent { get; set; } = 30;

    public bool GpuEnabled { get; set; }

    /// <summary>Load of the busiest GPU engine, percent.</summary>
    public int GpuPercent { get; set; } = 30;

    public bool NetworkEnabled { get; set; }

    /// <summary>Received + sent traffic of all network adapters, KB/s.</summary>
    public int NetworkKBps { get; set; } = 200;

    /// <summary>Keep awake while sound plays on any output device (music, videos, calls).</summary>
    public bool AudioEnabled { get; set; }

    public bool ProcessesEnabled { get; set; }

    /// <summary>
    /// Rules, one per entry (see <see cref="ProcessRule"/>): a process name (with or without ".exe"), a name and
    /// text of its command line, or "title:" and text of a window title. Any match keeps the computer awake.
    /// </summary>
    public List<string> Processes { get; set; } = [];

    /// <summary>A load trigger fires after the value stays above its threshold this long.</summary>
    public int SustainSeconds { get; set; } = 10;

    /// <summary>The computer stays awake this long after a trigger stops (short pauses of a download do not count).</summary>
    public int LingerMinutes { get; set; } = 5;
}

public enum IdleAction
{
    None,
    TurnOffMonitor,
    Screensaver,
    BlackScreen,
}

/// <summary>What happens to the screen while the computer is kept awake.</summary>
public sealed class DisplaySettings
{
    /// <summary>Also keep the display on. Off: Windows turns the display off by its own timeout.</summary>
    public bool KeepDisplayOn { get; set; }

    /// <summary>OLED protection: what to do when nobody touches the computer for <see cref="IdleMinutes"/>.</summary>
    public IdleAction IdleAction { get; set; } = IdleAction.TurnOffMonitor;

    public int IdleMinutes { get; set; } = 10;
}

public enum TimerEndAction
{
    /// <summary>Just let Windows sleep by its own settings.</summary>
    AllowSleep,
    Sleep,
    Hibernate,
    Shutdown,
}

public sealed class PowerSettings
{
    /// <summary>Keep awake only while the computer is on AC power.</summary>
    public bool OnlyOnAcPower { get; set; }

    /// <summary>On battery, stop keeping awake below this charge (0 = never).</summary>
    public int MinBatteryPercent { get; set; } = 20;

    public TimerEndAction TimerEndAction { get; set; } = TimerEndAction.AllowSleep;

    /// <summary>Warn this many minutes before the timer ends (0 = no warning).</summary>
    public int TimerWarningMinutes { get; set; } = 5;

    /// <summary>Command line run (hidden, via cmd.exe) when the timer ends, before <see cref="TimerEndAction"/>; empty = none.</summary>
    public string TimerEndCommand { get; set; } = string.Empty;

    /// <summary>Laptops: closing the lid does nothing while the computer is kept awake (the power plan's lid action is changed and restored).</summary>
    public bool KeepAwakeWithLidClosed { get; set; }
}
