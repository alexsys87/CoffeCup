namespace CoffeCup.Core.Awake;

public enum ManualMode
{
    /// <summary>Only the schedule and the automatic triggers decide.</summary>
    Off,

    /// <summary>Kept awake until turned off.</summary>
    On,

    /// <summary>Kept awake until <see cref="AwakeEngine.TimerUntil"/>.</summary>
    Timer,
}

public enum AwakeReason
{
    Manual,
    Timer,
    Schedule,
    Cpu,
    Gpu,
    Network,
    Process,
    Audio,
}

public enum PowerBlock
{
    None,
    OnBattery,
    LowBattery,
}

/// <summary>What the computer is doing right now, sampled by the platform layer.</summary>
/// <param name="CpuPercent">Total CPU load, null when unknown.</param>
/// <param name="GpuPercent">Load of the busiest GPU engine, null when unknown or no GPU counters.</param>
/// <param name="NetworkBytesPerSecond">Received + sent bytes per second over all adapters.</param>
/// <param name="RunningProcesses">Names of running processes (without ".exe"), any case.</param>
/// <param name="IdleTime">Time since the last keyboard or mouse input.</param>
/// <param name="ProcessDetails">Processes with their command lines, read only for names that a command-line rule needs.</param>
/// <param name="WindowTitles">Titles of visible windows, read only when a "title:" rule exists.</param>
/// <param name="AudioPlaying">Sound was heard on an output device a moment ago; null when not measured.</param>
public sealed record MetricsSample(
    double? CpuPercent,
    double? GpuPercent,
    double? NetworkBytesPerSecond,
    IReadOnlyCollection<string> RunningProcesses,
    TimeSpan IdleTime,
    bool OnBattery = false,
    int? BatteryPercent = null,
    IReadOnlyCollection<ProcessDetail>? ProcessDetails = null,
    IReadOnlyCollection<string>? WindowTitles = null,
    bool? AudioPlaying = null)
{
    public static MetricsSample Empty { get; } = new(null, null, null, [], TimeSpan.Zero);
}

/// <summary>Result of one evaluation.</summary>
/// <param name="KeepSystem">Prevent sleep.</param>
/// <param name="KeepDisplay">Also keep the display on.</param>
/// <param name="Reasons">Why the computer is (or would be, see <paramref name="PowerBlock"/>) kept awake.</param>
/// <param name="Process">The first watched process found running, when <see cref="AwakeReason.Process"/> is a reason.</param>
/// <param name="PowerBlock">Keeping awake is suppressed by the battery rules.</param>
/// <param name="IdleActionDue">The OLED idle action should be performed now (reported once per idle period).</param>
/// <param name="IdleActionActive">The user is idle long enough for the idle action; the display is released.</param>
/// <param name="TimerExpired">The timer has just run out (reported once).</param>
/// <param name="TimerRemaining">Time left on the timer.</param>
/// <param name="ScheduleNextChange">When the schedule switches next, if enabled.</param>
/// <param name="TimerWarningDue">The timer ends within <see cref="PowerSettings.TimerWarningMinutes"/>: warn now (reported once per timer).</param>
public sealed record AwakeDecision(
    bool KeepSystem,
    bool KeepDisplay,
    IReadOnlyList<AwakeReason> Reasons,
    string? Process,
    PowerBlock PowerBlock,
    bool IdleActionDue,
    bool IdleActionActive,
    bool TimerExpired,
    TimeSpan? TimerRemaining,
    DateTime? ScheduleNextChange,
    bool TimerWarningDue = false)
{
    public static AwakeDecision None { get; } = new(false, false, [], null, PowerBlock.None, false, false, false, null, null);
}

/// <summary>
/// Decides whether to keep the computer awake. Pure logic: time and measurements come in, a decision
/// goes out. Not thread-safe: use it from one thread (the UI thread in the app).
/// </summary>
public sealed class AwakeEngine
{
    private readonly TriggerState _cpu = new();
    private readonly TriggerState _gpu = new();
    private readonly TriggerState _network = new();
    private readonly TriggerState _process = new();
    private readonly TriggerState _audio = new();
    private TimeSpan _lastIdle;
    private bool _idleActionDone;
    private bool _timerExpiredPending;

    /// <summary>null: not decided for the current timer yet; true: the warning is still to come; false: shown or not needed.</summary>
    private bool? _timerWarningArmed;

    public AwakeEngine(AwakeConfig config) => Config = config;

    public AwakeConfig Config { get; set; }

    public ManualMode Mode { get; private set; }

    /// <summary>End of the timer while <see cref="Mode"/> is <see cref="ManualMode.Timer"/>.</summary>
    public DateTimeOffset? TimerUntil { get; private set; }

    /// <summary>Last watched process seen running.</summary>
    public string? LastProcess { get; private set; }

    public void TurnOn()
    {
        Mode = ManualMode.On;
        TimerUntil = null;
        _timerWarningArmed = null;
    }

    public void TurnOff()
    {
        Mode = ManualMode.Off;
        TimerUntil = null;
        _timerWarningArmed = null;
    }

    public void StartTimer(DateTimeOffset now, TimeSpan duration)
    {
        if (duration <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(duration), "The timer must be positive.");
        }

        StartTimerUntil(now + duration);
    }

    public void StartTimerUntil(DateTimeOffset until)
    {
        Mode = ManualMode.Timer;
        TimerUntil = until;
        _timerWarningArmed = null;
    }

    /// <summary>Extends a running timer (or starts one) by <paramref name="duration"/>.</summary>
    public void ExtendTimer(DateTimeOffset now, TimeSpan duration)
    {
        var from = Mode == ManualMode.Timer && TimerUntil > now ? TimerUntil.Value : now;
        StartTimerUntil(from + duration);
    }

    /// <summary>Brings back the manual state saved before a restart; an expired timer is dropped silently.</summary>
    public void Restore(ManualMode mode, DateTimeOffset? until, DateTimeOffset now)
    {
        switch (mode)
        {
            case ManualMode.On:
                TurnOn();
                break;
            case ManualMode.Timer when until > now:
                StartTimerUntil(until.Value);
                break;
            default:
                TurnOff();
                break;
        }
    }

    public AwakeDecision Evaluate(DateTimeOffset now, MetricsSample sample)
    {
        var reasons = new List<AwakeReason>();

        if (Mode == ManualMode.Timer && TimerUntil is { } until && now >= until)
        {
            TurnOff();
            _timerExpiredPending = true;
        }

        var warningDue = IsTimerWarningDue(now);

        if (Mode == ManualMode.On)
        {
            reasons.Add(AwakeReason.Manual);
        }
        else if (Mode == ManualMode.Timer)
        {
            reasons.Add(AwakeReason.Timer);
        }

        var local = now.DateTime;
        if (ScheduleEvaluator.IsActive(Config.Schedule, local))
        {
            reasons.Add(AwakeReason.Schedule);
        }

        var t = Config.Triggers;
        var sustain = TimeSpan.FromSeconds(Math.Max(0, t.SustainSeconds));
        var linger = TimeSpan.FromMinutes(Math.Max(0, t.LingerMinutes));
        if (_cpu.Update(t.CpuEnabled, sample.CpuPercent >= t.CpuPercent, false, now, sustain, linger))
        {
            reasons.Add(AwakeReason.Cpu);
        }

        if (_gpu.Update(t.GpuEnabled, sample.GpuPercent >= t.GpuPercent, false, now, sustain, linger))
        {
            reasons.Add(AwakeReason.Gpu);
        }

        if (_network.Update(t.NetworkEnabled, sample.NetworkBytesPerSecond >= t.NetworkKBps * 1024.0, false, now, sustain, linger))
        {
            reasons.Add(AwakeReason.Network);
        }

        // Like a load: a short notification sound does not count, a pause between tracks does not end it.
        if (_audio.Update(t.AudioEnabled, sample.AudioPlaying == true, false, now, sustain, linger))
        {
            reasons.Add(AwakeReason.Audio);
        }

        var running = t.ProcessesEnabled ? ProcessRule.FindMatch(ParseRules(t.Processes), sample) : null;
        if (running != null)
        {
            LastProcess = running;
        }

        if (_process.Update(t.ProcessesEnabled, running != null, true, now, sustain, linger))
        {
            reasons.Add(AwakeReason.Process);
        }

        var block = PowerBlockFor(Config.Power, sample);
        var keep = reasons.Count > 0 && block == PowerBlock.None;

        // A new input since the last evaluation starts a new idle period.
        if (sample.IdleTime < _lastIdle)
        {
            _idleActionDone = false;
        }

        _lastIdle = sample.IdleTime;
        var display = Config.Display;
        var idleActive = keep && display.KeepDisplayOn && display.IdleAction != IdleAction.None
            && sample.IdleTime >= TimeSpan.FromMinutes(Math.Max(1, display.IdleMinutes));
        var idleDue = idleActive && !_idleActionDone;
        if (idleDue)
        {
            _idleActionDone = true;
        }

        var expired = _timerExpiredPending;
        _timerExpiredPending = false;

        return new AwakeDecision(
            keep,
            keep && display.KeepDisplayOn && !idleActive,
            reasons,
            reasons.Contains(AwakeReason.Process) ? LastProcess : null,
            reasons.Count > 0 ? block : PowerBlock.None,
            idleDue,
            idleActive,
            expired,
            Mode == ManualMode.Timer ? TimerUntil - now : null,
            Config.Schedule.Enabled ? ScheduleEvaluator.NextChange(Config.Schedule, local) : null,
            warningDue);
    }

    private bool IsTimerWarningDue(DateTimeOffset now)
    {
        if (Mode != ManualMode.Timer || TimerUntil is not { } until)
        {
            return false;
        }

        var warning = TimeSpan.FromMinutes(Math.Max(0, Config.Power.TimerWarningMinutes));
        var left = until - now;

        // A timer started for less than the warning time is not announced: the user has just chosen it.
        _timerWarningArmed ??= left > warning;
        if (warning > TimeSpan.Zero && _timerWarningArmed == true && left <= warning)
        {
            _timerWarningArmed = false;
            return true;
        }

        return false;
    }

    /// <summary>Normalized process name: no ".exe", no path, trimmed.</summary>
    public static string NormalizeProcessName(string name)
    {
        var n = name.Trim().Trim('"');
        n = n[(n.LastIndexOfAny(['\\', '/']) + 1)..];
        return n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? n[..^4] : n;
    }

    /// <summary>The usable rules of <see cref="TriggerSettings.Processes"/> (lines that do not parse are skipped).</summary>
    public static IReadOnlyList<ProcessRule> ParseRules(IEnumerable<string>? lines) =>
        lines?.Select(ProcessRule.Parse).OfType<ProcessRule>().ToList() ?? [];

    private static PowerBlock PowerBlockFor(PowerSettings power, MetricsSample sample)
    {
        if (!sample.OnBattery)
        {
            return PowerBlock.None;
        }

        if (power.OnlyOnAcPower)
        {
            return PowerBlock.OnBattery;
        }

        return power.MinBatteryPercent > 0 && sample.BatteryPercent < power.MinBatteryPercent ? PowerBlock.LowBattery : PowerBlock.None;
    }

    /// <summary>Above-threshold tracking with a sustain delay and a linger time.</summary>
    private sealed class TriggerState
    {
        private DateTimeOffset? _aboveSince;
        private DateTimeOffset? _lastActive;

        public bool Update(bool enabled, bool above, bool immediate, DateTimeOffset now, TimeSpan sustain, TimeSpan linger)
        {
            if (!enabled)
            {
                _aboveSince = null;
                _lastActive = null;
                return false;
            }

            if (above)
            {
                _aboveSince ??= now;
                if (immediate || now - _aboveSince.Value >= sustain)
                {
                    _lastActive = now;
                    return true;
                }
            }
            else
            {
                _aboveSince = null;
            }

            return _lastActive is { } last && now - last < linger;
        }
    }
}
