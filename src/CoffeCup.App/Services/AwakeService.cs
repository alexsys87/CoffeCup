using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Threading;
using CoffeCup.App.Localization;
using CoffeCup.App.Native;
using CoffeCup.App.ViewModels;
using CoffeCup.Core.Awake;
using CoffeCup.Core.Web;

namespace CoffeCup.App.Services;

/// <summary>
/// Heart of the app: samples the computer every two seconds, asks <see cref="AwakeEngine"/> what to do,
/// applies the power request, runs the OLED idle action and the timer-end action, and publishes the state
/// for the pages, the tray and the web interface.
/// </summary>
public sealed class AwakeService : LocalizedViewModel, IAwakeRemote, IDisposable
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(2);

    /// <summary>How long sleep or hibernation waits for the timer-end command.</summary>
    private static readonly TimeSpan CommandTimeout = TimeSpan.FromSeconds(60);

    private readonly SettingsService _settings;
    private readonly PowerRequest _power;
    private readonly ScreenService _screen;
    private readonly MetricsSampler _sampler;
    private readonly Dispatcher _dispatcher;
    private readonly CancellationTokenSource _stop = new();
    private volatile RemoteStatus _remoteStatus;
    private bool _started;

    public AwakeService(SettingsService settings, PowerRequest power, ScreenService screen, MetricsSampler sampler)
    {
        _settings = settings;
        _power = power;
        _screen = screen;
        _sampler = sampler;
        _dispatcher = Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;
        Engine = new AwakeEngine(settings.Settings.Awake);
        _remoteStatus = BuildRemoteStatus();
    }

    /// <summary>Raised on the UI thread after every evaluation.</summary>
    public event EventHandler? StateChanged;

    /// <summary>Raised for notifications worth a tray balloon (title, text).</summary>
    public event EventHandler<(string Title, string Text)>? Notification;

    /// <summary>Raised on the UI thread when the timer ends within <see cref="PowerSettings.TimerWarningMinutes"/>.</summary>
    public event EventHandler? TimerWarning;

    /// <summary>Raised on the UI thread after a page changed <see cref="Config"/> (see <see cref="ConfigChanged"/>).</summary>
    public event EventHandler? ConfigUpdated;

    public AwakeEngine Engine { get; }

    public AwakeConfig Config => _settings.Settings.Awake;

    public AwakeDecision Decision { get; private set; } = AwakeDecision.None;

    public MetricsSample LastSample { get; private set; } = MetricsSample.Empty;

    public bool IsAwake => Decision.KeepSystem;

    public bool IsManualOn => Engine.Mode != ManualMode.Off;

    public bool IsTimerRunning => Engine.Mode == ManualMode.Timer;

    public bool ShutdownPending { get; private set; }

    public bool GpuAvailable => _sampler.GpuAvailable;

    public string StatusTitle => Loc.Get(IsAwake ? "Status_Awake" : Decision.PowerBlock != PowerBlock.None ? "Status_Paused" : "Status_Sleepy");

    public string ReasonsText
    {
        get
        {
            var reasons = string.Join(", ", Decision.Reasons.Select(ReasonText));
            var text = reasons.Length > 0 ? Loc.Format("Status_Because", reasons) : Loc.Get("Status_NoReasons");
            return Decision.PowerBlock == PowerBlock.None ? text : Loc.Get($"PowerBlock_{Decision.PowerBlock}") + " · " + text;
        }
    }

    public string TimerText => Engine.Mode == ManualMode.Timer && Engine.TimerUntil is { } until
        ? Loc.Format("Status_TimerLeft", TimeText.FormatDuration(until - DateTimeOffset.Now), until.ToLocalTime().ToString("t", Loc.Instance.Culture))
        : string.Empty;

    public string ScheduleText => Decision.ScheduleNextChange is { } next
        ? Loc.Format(ScheduleEvaluator.IsActive(Config.Schedule, DateTime.Now) ? "Status_ScheduleUntil" : "Status_ScheduleFrom", next.ToString("ddd HH:mm", Loc.Instance.Culture))
        : string.Empty;

    /// <summary>Which "running programs" rule matches now (for the triggers page).</summary>
    public string ProcessMatchText => !Config.Triggers.ProcessesEnabled
        ? string.Empty
        : ProcessRule.FindMatch(AwakeEngine.ParseRules(Config.Triggers.Processes), LastSample) is { } match
            ? Loc.Format("Triggers_MatchNow", match)
            : Loc.Get("Triggers_MatchNone");

    public string AudioText => LastSample.AudioPlaying switch
    {
        true => Loc.Get("Audio_Playing"),
        false => Loc.Get("Audio_Silent"),
        null => Config.Triggers.AudioEnabled ? Loc.Get("Audio_Unavailable") : string.Empty,
    };

    public string CpuText => Percent(LastSample.CpuPercent);

    public string GpuText => Percent(LastSample.GpuPercent);

    public string NetworkText => LastSample.NetworkBytesPerSecond is { } bps ? Formatting.Size((long)bps) + Loc.Get("Unit_PerSecond") : "—";

    public string IdleText => TimeText.FormatDuration(LastSample.IdleTime);

    public string BatteryText => LastSample.BatteryPercent is { } p
        ? $"{p}% · " + Loc.Get(LastSample.OnBattery ? "Battery_OnBattery" : "Battery_OnAc")
        : Loc.Get("Battery_None");

    /// <summary>Short text for the tray tooltip.</summary>
    public string TooltipText
    {
        get
        {
            var text = "CoffeCup — " + StatusTitle;
            if (TimerText.Length > 0)
            {
                text += "\n" + TimerText;
            }
            else if (IsAwake)
            {
                text += "\n" + string.Join(", ", Decision.Reasons.Select(ReasonText));
            }

            return text;
        }
    }

    public void Start()
    {
        if (_started)
        {
            return;
        }

        _started = true;
        var s = _settings.Settings;
        if (s.RememberManualState)
        {
            Engine.Restore(s.ManualMode, s.TimerUntil, DateTimeOffset.Now);
        }

        Tick(LastSample);
        _ = Task.Run(SampleLoopAsync);
    }

    public void TurnOn() => Change(Engine.TurnOn);

    public void TurnOff() => Change(Engine.TurnOff);

    public void Toggle() => Change(() =>
    {
        if (Engine.Mode == ManualMode.Off)
        {
            Engine.TurnOn();
        }
        else
        {
            Engine.TurnOff();
        }
    });

    public void StartTimer(TimeSpan duration) => Change(() => Engine.StartTimer(DateTimeOffset.Now, duration));

    public void ExtendTimer(TimeSpan duration) => Change(() => Engine.ExtendTimer(DateTimeOffset.Now, duration));

    /// <summary>
    /// "+30 min" from a hotkey or the tray: extends the timer or starts one, but leaves "keep awake until
    /// turned off" as it is (a stray key press must not turn it into a short timer).
    /// </summary>
    public void ExtendUnlessOn(TimeSpan duration)
    {
        if (Engine.Mode != ManualMode.On)
        {
            ExtendTimer(duration);
        }
    }

    public void StartTimerUntil(TimeSpan timeOfDay) => Change(() => Engine.StartTimerUntil(TimeText.NextOccurrence(DateTimeOffset.Now, timeOfDay)));

    /// <summary>Saves the settings after a page changed <see cref="Config"/> and re-evaluates at once.</summary>
    public void ConfigChanged()
    {
        _settings.Save();
        Tick(LastSample);
        ConfigUpdated?.Invoke(this, EventArgs.Empty);
    }

    public void TurnOffMonitor() => _screen.TurnOffMonitor();

    public void ShowBlackScreen() => _screen.ShowBlackScreen();

    public void CancelShutdown()
    {
        RunHidden("shutdown.exe", "/a");
        ShutdownPending = false;
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Releases the power request (at exit).</summary>
    public void Dispose()
    {
        _stop.Cancel();
        _power.Release();
        _sampler.Dispose();
    }

    // ----- IAwakeRemote (called on Kestrel threads) -----

    public RemoteStatus GetStatus() => _remoteStatus;

    public Task ExecuteAsync(RemoteRequest request) => _dispatcher.InvokeAsync(() =>
    {
        switch (request.Action)
        {
            case "on":
                TurnOn();
                break;
            case "off":
                TurnOff();
                break;
            case "toggle":
                Toggle();
                break;
            case "timer" when request.Minutes is { } m:
                StartTimer(TimeSpan.FromMinutes(m));
                break;
            case "extend" when request.Minutes is { } m:
                ExtendTimer(TimeSpan.FromMinutes(m));
                break;
            case "until" when request.Until is { } t:
                StartTimerUntil(t);
                break;
            case "monitor-off":
                TurnOffMonitor();
                break;
            case "black-screen":
                ShowBlackScreen();
                break;
        }
    }).Task;

    protected override void OnCultureChanged()
    {
        base.OnCultureChanged();
        _remoteStatus = BuildRemoteStatus();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private static string Percent(double? value) => value is { } v ? $"{v:0}%" : "—";

    private string ReasonText(AwakeReason reason) => reason == AwakeReason.Process
        ? Loc.Format("Reason_Process", Decision.Process ?? "?")
        : Loc.Get($"Reason_{reason}");

    private void Change(Action action)
    {
        action();
        var s = _settings.Settings;
        s.ManualMode = Engine.Mode;
        s.TimerUntil = Engine.TimerUntil;
        _settings.Save();
        Tick(LastSample);
    }

    private async Task SampleLoopAsync()
    {
        using var timer = new PeriodicTimer(Interval);
        try
        {
            while (await timer.WaitForNextTickAsync(_stop.Token).ConfigureAwait(false))
            {
                MetricsSample sample;
                try
                {
                    var triggers = Config.Triggers;
                    sample = _sampler.Sample(triggers.ProcessesEnabled ? AwakeEngine.ParseRules(triggers.Processes) : [], triggers.AudioEnabled);
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or UnauthorizedAccessException)
                {
                    continue;
                }

                await _dispatcher.InvokeAsync(() => Tick(sample), DispatcherPriority.Background, _stop.Token);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void Tick(MetricsSample sample)
    {
        LastSample = sample;
        var previousMode = Engine.Mode;
        Decision = Engine.Evaluate(DateTimeOffset.Now, sample);
        _power.Apply(Decision.KeepSystem, Decision.KeepDisplay);

        if (Decision.IdleActionDue)
        {
            _screen.Perform(Config.Display.IdleAction);
        }

        if (Decision.TimerExpired)
        {
            OnTimerExpired();
        }

        if (Decision.TimerWarningDue)
        {
            TimerWarning?.Invoke(this, EventArgs.Empty);
        }

        if (previousMode != Engine.Mode)
        {
            _settings.Settings.ManualMode = Engine.Mode;
            _settings.Settings.TimerUntil = Engine.TimerUntil;
            _settings.Save();
        }

        _remoteStatus = BuildRemoteStatus();
        OnPropertyChanged(string.Empty);
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnTimerExpired()
    {
        var action = Config.Power.TimerEndAction;
        Notification?.Invoke(this, ("CoffeCup", Loc.Get($"TimerEnd_{action}_Notice")));

        // The command runs even when another rule keeps the computer awake: it belongs to the timer, not to sleep.
        var command = HasTimerEndCommand ? RunTimerEndCommandAsync(notify: true) : Task.FromResult(string.Empty);
        if (Decision.KeepSystem)
        {
            // Another rule (schedule, a trigger) still keeps the computer awake: do not force sleep or shutdown.
            return;
        }

        switch (action)
        {
            case TimerEndAction.Sleep:
            case TimerEndAction.Hibernate:
                _power.Release();
                _dispatcher.InvokeAsync(async () =>
                {
                    // Give the notification a moment before the screen goes dark, and the command time to finish.
                    await Task.WhenAll(Task.Delay(TimeSpan.FromSeconds(5)), Task.WhenAny(command, Task.Delay(CommandTimeout)));
                    if (!Decision.KeepSystem)
                    {
                        NativeMethods.SetSuspendState(action == TimerEndAction.Hibernate, false, false);
                    }
                });
                break;
            case TimerEndAction.Shutdown:
                RunHidden("shutdown.exe", $"/s /t 60 /c \"{Loc.Get("TimerEnd_ShutdownComment")}\"");
                ShutdownPending = true;
                break;
        }
    }

    public bool HasTimerEndCommand => !string.IsNullOrWhiteSpace(Config.Power.TimerEndCommand);

    /// <summary>
    /// Runs <see cref="PowerSettings.TimerEndCommand"/> hidden via cmd.exe and waits up to a minute for it; returns
    /// a line about the result. With <paramref name="notify"/> a failure is also shown as a notification.
    /// </summary>
    public async Task<string> RunTimerEndCommandAsync(bool notify)
    {
        var command = Config.Power.TimerEndCommand?.Trim() ?? string.Empty;
        if (command.Length == 0)
        {
            return string.Empty;
        }

        string result;
        var failed = true;
        try
        {
            using var process = Process.Start(new ProcessStartInfo("cmd.exe", $"/d /s /c \"{command}\"")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            });
            if (process is null)
            {
                result = Loc.Get("Command_NotStarted");
            }
            else
            {
                using var timeout = new CancellationTokenSource(CommandTimeout);
                try
                {
                    await process.WaitForExitAsync(timeout.Token);
                    failed = process.ExitCode != 0;
                    result = failed ? Loc.Format("Command_ExitCode", process.ExitCode) : Loc.Get("Command_Done");
                }
                catch (OperationCanceledException)
                {
                    // Still running: it is left alone, sleep or shutdown does not wait any longer.
                    failed = false;
                    result = Loc.Get("Command_StillRunning");
                }
            }
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            result = Loc.Get("Command_NotStarted") + " " + ex.Message;
        }

        if (notify && failed)
        {
            Notification?.Invoke(this, ("CoffeCup", Loc.Get("Command_Title") + ": " + result));
        }

        return result;
    }

    private RemoteStatus BuildRemoteStatus() => RemoteStatusFactory.Create(
        Engine,
        Decision,
        LastSample,
        DateTimeOffset.Now,
        Loc.Instance.Culture.TwoLetterISOLanguageName == "ru" ? "ru" : "en",
        Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "?");

    private static void RunHidden(string file, string arguments)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(file, arguments) { CreateNoWindow = true, UseShellExecute = false });
        }
        catch (System.ComponentModel.Win32Exception)
        {
        }
    }
}
