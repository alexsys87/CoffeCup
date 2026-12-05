using System.IO;
using System.Windows;
using CoffeCup.App.Helpers;
using CoffeCup.App.Views;
using CoffeCup.App.Native;
using CoffeCup.App.Views.Pages;
using CoffeCup.Core.Awake;
using CoffeCup.Core.Commands;
using CoffeCup.Core.Web;

namespace CoffeCup.App.Services;

/// <summary>
/// "--smoke-test": exercises the real UI on a CI runner (every page, both themes, both languages, timers,
/// the black screen, the timer warning, hotkeys, the command pipe, process rules, the wake timer, the power plan,
/// the timer-end command, the QR code), then starts the web interface and stays alive for <see cref="WebWindow"/> so the
/// workflow can call the API and check "powercfg /requests". Writes %LOCALAPPDATA%\CoffeCup\smoke.log.
/// </summary>
public static class SmokeTest
{
    public const string Argument = "--smoke-test";
    private static readonly TimeSpan WebWindow = TimeSpan.FromSeconds(45);

    public static string LogPath => Path.Combine(SettingsService.DataFolder, "smoke.log");

    public static async Task<int> RunAsync(MainWindow window, AppearanceService appearance, AwakeService awake, ScreenService screen, WebHostService web, HotkeyService hotkeys, WakeTimerService wake, LidService lid)
    {
        var log = new List<string>();
        void Step(string text) => log.Add($"{DateTime.Now:HH:mm:ss.fff} {text}");

        try
        {
            await Task.Delay(1000);
            foreach (var page in new[] { typeof(HomePage), typeof(SchedulePage), typeof(TriggersPage), typeof(DisplayPage), typeof(WebAccessPage), typeof(HistoryPage), typeof(SettingsPage) })
            {
                window.ShowPage(page);
                await Task.Delay(400);
                Step($"page {page.Name}");
            }

            foreach (var language in new[] { LanguageMode.English, LanguageMode.Russian })
            {
                AppearanceService.ApplyLanguage(language);
                await Task.Delay(300);
                Step($"language {language}");
            }

            foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark, AppTheme.System })
            {
                appearance.ApplyTheme(theme);
                await Task.Delay(300);
                Step($"theme {theme}");
            }

            awake.StartTimer(TimeSpan.FromHours(1));
            Expect(awake.IsAwake, "awake with a timer");
            awake.TurnOn();
            Expect(awake.IsAwake, "awake when turned on");
            awake.TurnOff();
            Expect(!awake.IsAwake, "may sleep when turned off");
            Step("manual modes");

            screen.ShowBlackScreen();
            await Task.Delay(500);
            screen.CloseBlackScreen();
            Step("black screen");

            // A timer shorter than the warning time: the window stays until the timer is turned off.
            awake.StartTimer(TimeSpan.FromMinutes(3));
            App.Current.ShowTimerWarning();
            await Task.Delay(500);
            Expect(Application.Current.Windows.OfType<TimerWarningWindow>().Any(w => w.IsVisible), "timer warning shown");
            awake.TurnOff();
            await Task.Delay(300);
            Expect(!Application.Current.Windows.OfType<TimerWarningWindow>().Any(w => w.IsVisible), "timer warning closed with the timer");
            Step("timer warning");

            // Registration may fail on a shared runner (another session holds the keys): log, do not fail.
            Step("hotkeys " + string.Join(", ", Enum.GetValues<HotkeyAction>().Select(a => $"{a}={hotkeys.StateOf(a)}")));

            Expect(await CommandPipe.SendAsync(CommandPipe.DefaultName, new RemoteRequest("timer", 25), TimeSpan.FromSeconds(10)) == CommandPipe.Ok, "pipe reply");
            Expect(awake.IsTimerRunning, "timer started through the pipe");
            Expect(await CommandPipe.SendAsync(CommandPipe.DefaultName, new RemoteRequest("off"), TimeSpan.FromSeconds(10)) == CommandPipe.Ok, "pipe reply");
            Expect(!awake.IsManualOn, "turned off through the pipe");
            Step("command pipe");

            // Process rules on real Windows: our own command line and window title are readable, and a
            // command-line rule makes the engine keep the computer awake.
            var own = ProcessInspector.CommandLine(Environment.ProcessId);
            Expect(own?.Contains(Argument, StringComparison.OrdinalIgnoreCase) == true, "own command line readable: " + own);
            Expect(ProcessInspector.WindowTitles().Contains("CoffeCup"), "window titles readable");
            var triggers = awake.Config.Triggers;
            var (enabled, rules) = (triggers.ProcessesEnabled, triggers.Processes);
            triggers.ProcessesEnabled = true;
            triggers.Processes = ["* " + Argument];
            awake.ConfigChanged();
            for (var i = 0; i < 30 && !awake.Decision.Reasons.Contains(AwakeReason.Process); i++)
            {
                await Task.Delay(500);
            }

            Expect(awake.Decision.Reasons.Contains(AwakeReason.Process), "command-line rule matched");
            Step("process rules: " + awake.Decision.Process);

            // A runner may have no audio device: the meter must answer without failing; the value is logged.
            triggers.AudioEnabled = true;
            awake.ConfigChanged();
            await Task.Delay(TimeSpan.FromSeconds(3));
            Step($"audio: {awake.LastSample.AudioPlaying?.ToString() ?? "unavailable"}");
            triggers.AudioEnabled = false;
            triggers.ProcessesEnabled = enabled;
            triggers.Processes = rules;
            awake.ConfigChanged();

            // Schedule with two windows a day and a day off; the wake timer is set for the next start.
            var schedule = awake.Config.Schedule;
            var savedDays = schedule.Days;
            var (scheduleOn, wakeOn) = (schedule.Enabled, schedule.WakeToStart);
            schedule.Days = Enumerable.Range(0, 7).Select(_ => new DaySchedule
            {
                Enabled = true,
                Start = new TimeSpan(3, 0, 0),
                End = new TimeSpan(4, 0, 0),
                Extra = [new TimeWindow { Start = new TimeSpan(5, 0, 0), End = new TimeSpan(6, 0, 0) }],
            }).ToList();
            var tomorrow = DateOnly.FromDateTime(DateTime.Today.AddDays(1));
            schedule.Exceptions.Add(new DayOffRange { From = tomorrow, To = tomorrow });
            schedule.Enabled = true;
            schedule.WakeToStart = true;
            awake.ConfigChanged();
            window.ShowPage(typeof(SchedulePage));
            await Task.Delay(400);
            Expect(wake.State != WakeTimerState.Off, "wake timer set");
            Expect(wake.State == WakeTimerState.Unsupported || wake.NextWake?.Date == DateTime.Today.AddDays(DateTime.Now.TimeOfDay < new TimeSpan(5, 0, 0) ? 0 : 2), "wake skips the day off: " + wake.NextWake);
            Step($"wake timer: {wake.State} {wake.NextWake:yyyy-MM-dd HH:mm}");
            schedule.Days = savedDays;
            schedule.Exceptions.Clear();
            (schedule.Enabled, schedule.WakeToStart) = (scheduleOn, wakeOn);
            awake.ConfigChanged();
            Expect(wake.State == WakeTimerState.Off || scheduleOn, "wake timer cancelled");

            // Power plan values are readable; the lid action is not changed on a runner.
            var scheme = PowerPlan.ActiveScheme();
            Step($"power plan {scheme}: lid present {lid.LidPresent}, lid action {(scheme is { } g ? PowerPlan.Read(g, PowerPlan.ButtonsSubgroup, PowerPlan.LidAction) : null)}, wake timers {(scheme is { } h ? PowerPlan.Read(h, PowerPlan.SleepSubgroup, PowerPlan.WakeTimers) : null)}");

            // The timer-end command runs when a real timer ends.
            var marker = Path.Combine(SettingsService.DataFolder, "timer-command.txt");
            File.Delete(marker);
            awake.Config.Power.TimerEndCommand = $"echo done> \"{marker}\"";
            awake.ConfigChanged();
            awake.StartTimer(TimeSpan.FromSeconds(2));
            for (var i = 0; i < 30 && !File.Exists(marker); i++)
            {
                await Task.Delay(500);
            }

            Expect(File.Exists(marker), "timer-end command ran");
            Expect(await awake.RunTimerEndCommandAsync(notify: false) is { Length: > 0 }, "command result");
            awake.Config.Power.TimerEndCommand = string.Empty;
            awake.ConfigChanged();
            Step("timer-end command");

            Expect(QrImage.Create("http://192.168.1.20:8765/") is { Width: > 20 }, "QR code");
            Step("QR code");

            await web.ApplyAsync();
            Expect(web.IsRunning, "web interface running: " + web.StatusText);
            Step($"web {web.FirstUrl}");

            await Task.Delay(WebWindow);
            Step("done");
            return 0;
        }
        catch (Exception ex)
        {
            Step("FAILED: " + ex);
            return 1;
        }
        finally
        {
            Directory.CreateDirectory(SettingsService.DataFolder);
            await File.WriteAllLinesAsync(LogPath, log);
        }
    }

    private static void Expect(bool condition, string what)
    {
        if (!condition)
        {
            throw new InvalidOperationException("Expected: " + what);
        }
    }
}
