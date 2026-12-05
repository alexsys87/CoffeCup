using CoffeCup.Core.Awake;

namespace CoffeCup.Core.Tests;

public sealed class AwakeEngineTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 7, 10, 0, 0, TimeSpan.FromHours(3));

    private static MetricsSample Sample(double cpu = 0, double? gpu = 0, double net = 0, string[]? processes = null,
        TimeSpan idle = default, bool battery = false, int? charge = null) =>
        new(cpu, gpu, net, processes ?? [], idle, battery, charge);

    [Fact]
    public void Nothing_enabled_allows_sleep()
    {
        var d = new AwakeEngine(new AwakeConfig()).Evaluate(T0, Sample(cpu: 100));
        Assert.False(d.KeepSystem);
        Assert.Empty(d.Reasons);
    }

    [Fact]
    public void Manual_on_keeps_awake_until_turned_off()
    {
        var engine = new AwakeEngine(new AwakeConfig());
        engine.TurnOn();
        Assert.Equal(new[] { AwakeReason.Manual }, engine.Evaluate(T0, Sample()).Reasons);
        engine.TurnOff();
        Assert.False(engine.Evaluate(T0, Sample()).KeepSystem);
    }

    [Fact]
    public void Timer_runs_out_once_and_returns_to_off()
    {
        var engine = new AwakeEngine(new AwakeConfig());
        engine.StartTimer(T0, TimeSpan.FromHours(2));

        var running = engine.Evaluate(T0.AddMinutes(30), Sample());
        Assert.True(running.KeepSystem);
        Assert.Equal(TimeSpan.FromMinutes(90), running.TimerRemaining);

        var expired = engine.Evaluate(T0.AddHours(2), Sample());
        Assert.True(expired.TimerExpired);
        Assert.False(expired.KeepSystem);
        Assert.Equal(ManualMode.Off, engine.Mode);
        Assert.False(engine.Evaluate(T0.AddHours(2).AddSeconds(2), Sample()).TimerExpired);
    }

    [Fact]
    public void Extend_adds_to_the_running_timer()
    {
        var engine = new AwakeEngine(new AwakeConfig());
        engine.StartTimer(T0, TimeSpan.FromHours(1));
        engine.ExtendTimer(T0.AddMinutes(10), TimeSpan.FromMinutes(30));
        Assert.Equal(T0.AddMinutes(90), engine.TimerUntil);

        engine.TurnOff();
        engine.ExtendTimer(T0, TimeSpan.FromMinutes(30));
        Assert.Equal(T0.AddMinutes(30), engine.TimerUntil);
    }

    [Fact]
    public void Restore_drops_an_expired_timer()
    {
        var engine = new AwakeEngine(new AwakeConfig());
        engine.Restore(ManualMode.Timer, T0.AddMinutes(-1), T0);
        Assert.Equal(ManualMode.Off, engine.Mode);
        engine.Restore(ManualMode.Timer, T0.AddMinutes(5), T0);
        Assert.Equal(ManualMode.Timer, engine.Mode);
        engine.Restore(ManualMode.On, null, T0);
        Assert.Equal(ManualMode.On, engine.Mode);
    }

    [Fact]
    public void Schedule_is_a_reason()
    {
        var config = new AwakeConfig();
        config.Schedule.Enabled = true;
        config.Schedule.Days[(int)DayOfWeek.Monday] = new DaySchedule { Enabled = true, Start = TimeSpan.FromHours(9), End = TimeSpan.FromHours(18) };
        var d = new AwakeEngine(config).Evaluate(T0, Sample());
        Assert.Equal(new[] { AwakeReason.Schedule }, d.Reasons);
        Assert.Equal(T0.Date.AddHours(18), d.ScheduleNextChange);
    }

    [Fact]
    public void Cpu_trigger_needs_sustained_load_and_lingers()
    {
        var config = new AwakeConfig { Triggers = { CpuEnabled = true, CpuPercent = 50, SustainSeconds = 10, LingerMinutes = 5 } };
        var engine = new AwakeEngine(config);

        Assert.False(engine.Evaluate(T0, Sample(cpu: 80)).KeepSystem);
        Assert.False(engine.Evaluate(T0.AddSeconds(5), Sample(cpu: 80)).KeepSystem);
        Assert.Contains(AwakeReason.Cpu, engine.Evaluate(T0.AddSeconds(10), Sample(cpu: 80)).Reasons);

        // A drop below the threshold keeps the computer awake for the linger time.
        Assert.True(engine.Evaluate(T0.AddMinutes(4), Sample(cpu: 5)).KeepSystem);
        Assert.False(engine.Evaluate(T0.AddMinutes(5).AddSeconds(11), Sample(cpu: 5)).KeepSystem);
    }

    [Fact]
    public void Short_spikes_do_not_trigger()
    {
        var config = new AwakeConfig { Triggers = { CpuEnabled = true, CpuPercent = 50, SustainSeconds = 10 } };
        var engine = new AwakeEngine(config);
        for (var s = 0; s < 60; s += 2)
        {
            var cpu = s % 8 == 0 ? 90 : 10;   // above only every fourth sample
            Assert.False(engine.Evaluate(T0.AddSeconds(s), Sample(cpu: cpu)).KeepSystem);
        }
    }

    [Fact]
    public void Gpu_and_network_triggers()
    {
        var config = new AwakeConfig { Triggers = { GpuEnabled = true, GpuPercent = 40, NetworkEnabled = true, NetworkKBps = 100, SustainSeconds = 0 } };
        var engine = new AwakeEngine(config);

        var d = engine.Evaluate(T0, Sample(gpu: 45, net: 150 * 1024));
        Assert.Equal(new[] { AwakeReason.Gpu, AwakeReason.Network }, d.Reasons);
        Assert.False(new AwakeEngine(config).Evaluate(T0, Sample(gpu: null, net: 99 * 1024)).KeepSystem);
    }

    [Fact]
    public void Watched_process_keeps_awake_immediately()
    {
        var config = new AwakeConfig { Triggers = { ProcessesEnabled = true, Processes = ["Python.exe", " ffmpeg "], SustainSeconds = 60, LingerMinutes = 0 } };
        var engine = new AwakeEngine(config);

        var d = engine.Evaluate(T0, Sample(processes: ["explorer", "python"]));
        Assert.Equal(new[] { AwakeReason.Process }, d.Reasons);
        Assert.Equal("Python", d.Process);
        Assert.False(engine.Evaluate(T0.AddSeconds(2), Sample(processes: ["explorer"])).KeepSystem);
    }

    [Theory]
    [InlineData("C:\\Tools\\python.exe", "python")]
    [InlineData("\"ffmpeg.EXE\"", "ffmpeg")]
    [InlineData("node", "node")]
    public void Process_names_are_normalized(string input, string expected) =>
        Assert.Equal(expected, AwakeEngine.NormalizeProcessName(input));

    [Fact]
    public void Battery_rules_pause_keeping_awake()
    {
        var config = new AwakeConfig { Power = { MinBatteryPercent = 20 } };
        var engine = new AwakeEngine(config);
        engine.TurnOn();

        Assert.True(engine.Evaluate(T0, Sample(battery: true, charge: 50)).KeepSystem);
        var low = engine.Evaluate(T0, Sample(battery: true, charge: 15));
        Assert.False(low.KeepSystem);
        Assert.Equal(PowerBlock.LowBattery, low.PowerBlock);
        Assert.True(engine.Evaluate(T0, Sample(battery: false, charge: 15)).KeepSystem);

        config.Power.OnlyOnAcPower = true;
        Assert.Equal(PowerBlock.OnBattery, engine.Evaluate(T0, Sample(battery: true, charge: 90)).PowerBlock);
    }

    [Fact]
    public void Display_is_kept_only_when_asked()
    {
        var config = new AwakeConfig();
        var engine = new AwakeEngine(config);
        engine.TurnOn();
        Assert.False(engine.Evaluate(T0, Sample()).KeepDisplay);
        config.Display.KeepDisplayOn = true;
        Assert.True(engine.Evaluate(T0, Sample()).KeepDisplay);
    }

    [Fact]
    public void Idle_action_fires_once_per_idle_period_and_releases_the_display()
    {
        var config = new AwakeConfig { Display = { KeepDisplayOn = true, IdleAction = IdleAction.BlackScreen, IdleMinutes = 10 } };
        var engine = new AwakeEngine(config);
        engine.TurnOn();

        Assert.False(engine.Evaluate(T0, Sample(idle: TimeSpan.FromMinutes(9))).IdleActionDue);
        var due = engine.Evaluate(T0, Sample(idle: TimeSpan.FromMinutes(10)));
        Assert.True(due.IdleActionDue);
        Assert.False(due.KeepDisplay);
        Assert.True(due.KeepSystem);

        var later = engine.Evaluate(T0, Sample(idle: TimeSpan.FromMinutes(20)));
        Assert.False(later.IdleActionDue);
        Assert.True(later.IdleActionActive);

        // The user touched the mouse: a new idle period starts.
        Assert.True(engine.Evaluate(T0, Sample(idle: TimeSpan.FromSeconds(1))).KeepDisplay);
        Assert.True(engine.Evaluate(T0, Sample(idle: TimeSpan.FromMinutes(11))).IdleActionDue);
    }

    [Fact]
    public void No_idle_action_while_sleep_is_allowed()
    {
        var config = new AwakeConfig { Display = { KeepDisplayOn = true, IdleAction = IdleAction.TurnOffMonitor, IdleMinutes = 1 } };
        Assert.False(new AwakeEngine(config).Evaluate(T0, Sample(idle: TimeSpan.FromHours(1))).IdleActionDue);
    }

    [Fact]
    public void Timer_warning_comes_once_before_the_end()
    {
        var engine = new AwakeEngine(new AwakeConfig { Power = { TimerWarningMinutes = 5 } });
        engine.StartTimer(T0, TimeSpan.FromMinutes(30));

        Assert.False(engine.Evaluate(T0, Sample()).TimerWarningDue);
        Assert.False(engine.Evaluate(T0.AddMinutes(24), Sample()).TimerWarningDue);
        Assert.True(engine.Evaluate(T0.AddMinutes(25), Sample()).TimerWarningDue);
        Assert.False(engine.Evaluate(T0.AddMinutes(26), Sample()).TimerWarningDue);
        Assert.False(engine.Evaluate(T0.AddMinutes(30), Sample()).TimerWarningDue);
    }

    [Fact]
    public void Extending_the_timer_arms_the_warning_again()
    {
        var engine = new AwakeEngine(new AwakeConfig { Power = { TimerWarningMinutes = 5 } });
        engine.StartTimer(T0, TimeSpan.FromMinutes(10));
        engine.Evaluate(T0, Sample());
        Assert.True(engine.Evaluate(T0.AddMinutes(6), Sample()).TimerWarningDue);

        engine.ExtendTimer(T0.AddMinutes(6), TimeSpan.FromMinutes(30));
        Assert.False(engine.Evaluate(T0.AddMinutes(6), Sample()).TimerWarningDue);
        Assert.True(engine.Evaluate(T0.AddMinutes(36), Sample()).TimerWarningDue);
    }

    [Fact]
    public void Short_timer_or_disabled_warning_is_not_announced()
    {
        var engine = new AwakeEngine(new AwakeConfig { Power = { TimerWarningMinutes = 5 } });
        engine.StartTimer(T0, TimeSpan.FromMinutes(3));
        Assert.False(engine.Evaluate(T0, Sample()).TimerWarningDue);
        Assert.False(engine.Evaluate(T0.AddMinutes(2), Sample()).TimerWarningDue);

        var off = new AwakeEngine(new AwakeConfig { Power = { TimerWarningMinutes = 0 } });
        off.StartTimer(T0, TimeSpan.FromMinutes(30));
        Assert.False(off.Evaluate(T0, Sample()).TimerWarningDue);
        Assert.False(off.Evaluate(T0.AddMinutes(29), Sample()).TimerWarningDue);
    }

    [Fact]
    public void Audio_keeps_awake_after_the_sustain_time_and_lingers()
    {
        var config = new AwakeConfig { Triggers = { AudioEnabled = true, SustainSeconds = 10, LingerMinutes = 5 } };
        var engine = new AwakeEngine(config);
        MetricsSample Audio(bool playing) => Sample() with { AudioPlaying = playing };

        Assert.False(engine.Evaluate(T0, Audio(true)).KeepSystem);
        Assert.Equal(new[] { AwakeReason.Audio }, engine.Evaluate(T0.AddSeconds(10), Audio(true)).Reasons);
        Assert.True(engine.Evaluate(T0.AddMinutes(4), Audio(false)).KeepSystem);
        Assert.False(engine.Evaluate(T0.AddMinutes(6), Audio(false)).KeepSystem);
    }

    [Fact]
    public void Audio_is_ignored_when_disabled_or_unknown()
    {
        var engine = new AwakeEngine(new AwakeConfig { Triggers = { SustainSeconds = 0 } });
        Assert.False(engine.Evaluate(T0, Sample() with { AudioPlaying = true }).KeepSystem);

        var enabled = new AwakeEngine(new AwakeConfig { Triggers = { AudioEnabled = true, SustainSeconds = 0 } });
        Assert.False(enabled.Evaluate(T0, Sample()).KeepSystem);
    }
}
