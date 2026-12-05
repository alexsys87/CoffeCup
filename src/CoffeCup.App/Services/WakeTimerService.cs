using System.Windows.Threading;
using CoffeCup.App.Localization;
using CoffeCup.App.Native;
using CoffeCup.App.ViewModels;
using CoffeCup.Core.Awake;
using Microsoft.Win32;

namespace CoffeCup.App.Services;

public enum WakeTimerState
{
    /// <summary>The option or the schedule is off, or no window starts within a year.</summary>
    Off,

    /// <summary>A wake timer is set for <see cref="WakeTimerService.NextWake"/>.</summary>
    Armed,

    /// <summary>Set, but "Allow wake timers" of the power plan is not "Enable" on AC power.</summary>
    NotAllowed,

    /// <summary>The computer cannot wake by a timer.</summary>
    Unsupported,
}

/// <summary>
/// "Wake the computer when a schedule window starts": one waitable timer with the resume flag, set for the next
/// start of the schedule. Checked again every minute (after a sleep, a change of the clock) and after every change
/// of the settings. Once awake, the schedule itself keeps the computer awake; when the window ends, Windows puts it
/// back to sleep by its own timeout.
/// </summary>
public sealed class WakeTimerService : LocalizedViewModel, IDisposable
{
    private readonly AwakeService _awake;
    private readonly DispatcherTimer _timer;
    private nint _handle;
    private DateTime? _armedFor;

    public WakeTimerService(AwakeService awake)
    {
        _awake = awake;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        _timer.Tick += (_, _) => Update();
        awake.ConfigUpdated += (_, _) => Update();
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        SystemEvents.TimeChanged += OnTimeChanged;
        ModernStandby = PowerPlan.Capabilities().ModernStandby;
    }

    public WakeTimerState State { get; private set; }

    /// <summary>Local time the timer is set for.</summary>
    public DateTime? NextWake => _armedFor;

    /// <summary>Modern standby: Windows may ignore wake timers of programs.</summary>
    public bool ModernStandby { get; }

    public bool CanAllow => State == WakeTimerState.NotAllowed;

    public string StatusText => State switch
    {
        WakeTimerState.Armed => Loc.Format("Wake_Next", NextWake?.ToString("ddd d MMM HH:mm", Loc.Instance.Culture) ?? "?"),
        WakeTimerState.NotAllowed => Loc.Format("Wake_NotAllowed", NextWake?.ToString("ddd d MMM HH:mm", Loc.Instance.Culture) ?? "?"),
        WakeTimerState.Unsupported => Loc.Get("Wake_Unsupported"),
        _ => _awake.Config.Schedule.WakeToStart && _awake.Config.Schedule.Enabled ? Loc.Get("Wake_NoWindow") : string.Empty,
    };

    public void Start()
    {
        _timer.Start();
        Update();
    }

    /// <summary>Sets "Allow wake timers" of the active power plan to "Enable" on AC power (battery stays as it is).</summary>
    public void AllowWakeTimers()
    {
        if (PowerPlan.ActiveScheme() is { } scheme && PowerPlan.Read(scheme, PowerPlan.SleepSubgroup, PowerPlan.WakeTimers) is { } value)
        {
            PowerPlan.Write(scheme, PowerPlan.SleepSubgroup, PowerPlan.WakeTimers, 1, value.Dc);
        }

        Update(force: true);
    }

    /// <summary>Sets, moves or cancels the timer.</summary>
    public void Update(bool force = false)
    {
        var schedule = _awake.Config.Schedule;
        var next = schedule.Enabled && schedule.WakeToStart ? ScheduleEvaluator.NextStart(schedule, DateTime.Now) : null;
        if (next != _armedFor || force || State == WakeTimerState.Unsupported)
        {
            Arm(next);
        }

        if (State is WakeTimerState.Armed or WakeTimerState.NotAllowed)
        {
            State = WakeTimersAllowed() ? WakeTimerState.Armed : WakeTimerState.NotAllowed;
        }

        OnPropertyChanged(string.Empty);
    }

    public void Dispose()
    {
        _timer.Stop();
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        SystemEvents.TimeChanged -= OnTimeChanged;
        if (_handle != 0)
        {
            // Closing the last handle also cancels the timer: no wake after the program exits.
            PowerPlan.CancelWaitableTimer(_handle);
            PowerPlan.CloseHandle(_handle);
            _handle = 0;
        }
    }

    private static bool WakeTimersAllowed() =>
        PowerPlan.ActiveScheme() is not { } scheme
        || PowerPlan.Read(scheme, PowerPlan.SleepSubgroup, PowerPlan.WakeTimers) is not { } value
        || value.Ac == 1;

    private void Arm(DateTime? next)
    {
        _armedFor = null;
        if (_handle != 0)
        {
            PowerPlan.CancelWaitableTimer(_handle);
        }

        if (next is not { } when)
        {
            State = WakeTimerState.Off;
            return;
        }

        if (_handle == 0)
        {
            _handle = PowerPlan.CreateWaitableTimerEx(0, null, 0, PowerPlan.TimerAllAccess);
            if (_handle == 0)
            {
                State = WakeTimerState.Unsupported;
                return;
            }
        }

        var due = when.ToUniversalTime().ToFileTimeUtc();
        var ok = PowerPlan.SetWaitableTimer(_handle, ref due, 0, 0, 0, true);

        // Success with ERROR_NOT_SUPPORTED: the timer runs, but the hardware cannot wake the computer by it.
        if (!ok || System.Runtime.InteropServices.Marshal.GetLastPInvokeError() == PowerPlan.ErrorNotSupported)
        {
            State = WakeTimerState.Unsupported;
            return;
        }

        _armedFor = when;
        State = WakeTimerState.Armed;
    }

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume)
        {
            _timer.Dispatcher.BeginInvoke(() => Update());
        }
    }

    private void OnTimeChanged(object? sender, EventArgs e) => _timer.Dispatcher.BeginInvoke(() => Update(force: true));
}
