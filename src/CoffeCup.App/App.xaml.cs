using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Threading;
using CoffeCup.App.Localization;
using CoffeCup.App.Services;
using CoffeCup.App.ViewModels;
using CoffeCup.App.Views;
using CoffeCup.App.Views.Pages;
using CoffeCup.Core.Commands;
using CoffeCup.Core.Web;
using Microsoft.Extensions.DependencyInjection;
using Wpf.Ui;

namespace CoffeCup.App;

public partial class App : Application
{
    /// <summary>Exit codes of a command-line launch (<c>CoffeCup.exe --timer 90</c>).</summary>
    public const int ExitBadArguments = 1;
    public const int ExitNoAnswer = 2;
    public const int ExitRejected = 3;

    private static readonly TimeSpan CommandTimeout = TimeSpan.FromSeconds(15);

    private ServiceProvider? _services;
    private SingleInstance? _singleInstance;
    private TrayIcon? _tray;
    private MainWindow? _window;
    private CommandPipeServer? _commands;
    private TimerWarningWindow? _timerWarning;

    /// <summary>Set while the application shuts down: the window then really closes.</summary>
    public static bool IsExiting { get; private set; }

    public static new App Current => (App)Application.Current;

    /// <summary>Started by CI with <see cref="SmokeTest.Argument"/>: no dialogs, exit code tells the result.</summary>
    public static bool IsSmokeTest { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        IsSmokeTest = e.Args.Contains(SmokeTest.Argument, StringComparer.OrdinalIgnoreCase);
        DispatcherUnhandledException += OnUnhandledException;
        TaskScheduler.UnobservedTaskException += (_, args) => args.SetObserved();

        var commandLine = CommandLine.Parse(e.Args);
        if (commandLine.Help || commandLine.Error != null)
        {
            ShowUsage(commandLine.Error);
            Shutdown(commandLine.Error is null ? 0 : ExitBadArguments);
            return;
        }

        var command = commandLine.Command;
        _singleInstance = new SingleInstance();
        if (!_singleInstance.TryAcquire(activateExisting: command is null))
        {
            // Another copy is running: it shows its window or executes the command.
            Shutdown(command is null ? 0 : SendToRunningCopy(command));
            return;
        }

        _services = ConfigureServices();
        var settings = _services.GetRequiredService<SettingsService>();

        // Language first: windows and pages created below read their texts at construction.
        AppearanceService.ApplyLanguage(settings.Settings.Language);
        AutostartService.Repair();

        _window = _services.GetRequiredService<MainWindow>();
        var appearance = _services.GetRequiredService<AppearanceService>();
        appearance.Attach(_window);
        appearance.ApplyTheme(settings.Settings.Theme);
        MainWindow = _window;

        var awake = _services.GetRequiredService<AwakeService>();
        _tray = new TrayIcon(new TrayActions(
            ShowMainWindow,
            awake.Toggle,
            awake.StartTimer,
            awake.ExtendUnlessOn,
            awake.TurnOffMonitor,
            awake.ShowBlackScreen,
            awake.CancelShutdown,
            () => _ = ExitAsync()))
        {
            Visible = true,
        };
        awake.StateChanged += (_, _) => UpdateTray();
        awake.Notification += (_, n) => Notify(n.Title, n.Text);
        awake.TimerWarning += (_, _) => ShowTimerWarning();

        // Created before the first evaluation so the history sees it.
        _services.GetRequiredService<HistoryService>();
        awake.Start();
        UpdateTray();

        // After the first evaluation: a lid action left changed by a crash is put back (or kept, if still needed).
        _services.GetRequiredService<LidService>().Start();
        _services.GetRequiredService<WakeTimerService>().Start();
        SessionEnding += (_, _) => _services?.GetRequiredService<LidService>().Dispose();

        var hotkeys = _services.GetRequiredService<HotkeyService>();
        hotkeys.Changed += (_, _) => _tray?.SetGestures(hotkeys.GestureText);
        hotkeys.Feedback += (_, text) => Notify("CoffeCup", text);
        hotkeys.Apply();

        _commands = new CommandPipeServer(CommandPipe.DefaultName, ExecuteCommandAsync);
        _commands.Start();

        // A command started the program: it stays in the tray unless the command is "show".
        var hidden = (command is not null && command.Action != "show")
            || settings.Settings.StartMinimized
            || e.Args.Contains(AutostartService.AutostartArgument, StringComparer.OrdinalIgnoreCase);
        if (!hidden)
        {
            _window.Show();
        }

        _singleInstance.OnActivationRequested(() => Dispatcher.BeginInvoke(ShowMainWindow));
        if (command is not null)
        {
            _ = ExecuteCommandAsync(command);
        }

        if (IsSmokeTest)
        {
            _window.Show();
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, async () =>
            {
                var code = await SmokeTest.RunAsync(
                    _window,
                    appearance,
                    awake,
                    _services.GetRequiredService<ScreenService>(),
                    _services.GetRequiredService<WebHostService>(),
                    hotkeys,
                    _services.GetRequiredService<WakeTimerService>(),
                    _services.GetRequiredService<LidService>());
                await ExitAsync(code);
            });
            return;
        }

        _ = _services.GetRequiredService<WebHostService>().ApplyAsync();
        _ = _services.GetRequiredService<UpdateService>().CheckOnStartupAsync();
    }

    public void ShowMainWindow()
    {
        if (_window is null || IsExiting)
        {
            return;
        }

        if (!_window.IsVisible)
        {
            _window.Show();
        }

        if (_window.WindowState == WindowState.Minimized)
        {
            _window.WindowState = WindowState.Normal;
        }

        _window.Activate();
        // Bring to front even if another app has the focus.
        _window.Topmost = true;
        _window.Topmost = false;
        _window.Focus();
    }

    /// <summary>The window was hidden to the tray: tell it once.</summary>
    public void OnHiddenToTray()
    {
        var settings = _services!.GetRequiredService<SettingsService>();
        if (!settings.Settings.TrayHintShown)
        {
            settings.Settings.TrayHintShown = true;
            settings.Save();
            _tray?.ShowBalloon("CoffeCup", Loc.Get("Tray_RunningHint"));
        }
    }

    public async Task ExitAsync(int exitCode = 0)
    {
        if (IsExiting)
        {
            return;
        }

        IsExiting = true;
        try
        {
            _timerWarning?.Close();
            _window?.Close();
            _tray?.Dispose();
            if (_services != null)
            {
                _services.GetRequiredService<HotkeyService>().Dispose();
                _services.GetRequiredService<LidService>().Dispose();
                _services.GetRequiredService<WakeTimerService>().Dispose();
                _services.GetRequiredService<HistoryService>().Dispose();
                _services.GetRequiredService<AwakeService>().Dispose();
                var web = _services.GetRequiredService<WebHostService>().DisposeAsync().AsTask();
                var commands = _commands?.DisposeAsync().AsTask() ?? Task.CompletedTask;
                await Task.WhenAny(Task.WhenAll(web, commands), Task.Delay(TimeSpan.FromSeconds(3)));
            }
        }
        finally
        {
            _singleInstance?.Dispose();
            Shutdown(exitCode);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _services?.Dispose();
        base.OnExit(e);
    }

    private void Notify(string title, string text)
    {
        if (_services?.GetRequiredService<SettingsService>().Settings.ShowNotifications == true)
        {
            _tray?.ShowBalloon(title, text);
        }
    }

    /// <summary>Shows the "timer ends soon" window (once; it closes by itself when no longer needed).</summary>
    public void ShowTimerWarning()
    {
        if (_services is null || IsExiting || _timerWarning is { IsVisible: true })
        {
            return;
        }

        _timerWarning = new TimerWarningWindow(_services.GetRequiredService<AwakeService>());
        _timerWarning.Closed += (_, _) => _timerWarning = null;
        _timerWarning.Show();
    }

    /// <summary>Runs a command from the command line or from another launch (pipe threads included).</summary>
    private Task ExecuteCommandAsync(RemoteRequest request)
    {
        if (!CommandLine.IsKnownAction(request.Action))
        {
            throw new NotSupportedException($"Unknown command \"{request.Action}\".");
        }

        return request.Action == "show"
            ? Dispatcher.InvokeAsync(ShowMainWindow).Task
            : _services!.GetRequiredService<AwakeService>().ExecuteAsync(request);
    }

    /// <summary>Hands the command to the running copy; returns the exit code of this launch.</summary>
    private static int SendToRunningCopy(RemoteRequest command)
    {
        try
        {
            // A pool thread: blocking the UI thread on an await that resumes on it would deadlock.
            var reply = Task.Run(() => CommandPipe.SendAsync(CommandPipe.DefaultName, command, CommandTimeout)).GetAwaiter().GetResult();
            return reply == CommandPipe.Ok ? 0 : ExitRejected;
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException)
        {
            return ExitNoAnswer;
        }
    }

    private static void ShowUsage(string? error)
    {
        if (IsSmokeTest)
        {
            return;
        }

        var text = Loc.Get("Cli_Usage");
        if (error != null)
        {
            text = Loc.Get("Cli_BadArguments") + Environment.NewLine + error + Environment.NewLine + Environment.NewLine + text;
        }

        MessageBox.Show(text, "CoffeCup", MessageBoxButton.OK, error is null ? MessageBoxImage.Information : MessageBoxImage.Warning);
    }

    private void UpdateTray()
    {
        if (_tray is null || IsExiting || _services is null)
        {
            return;
        }

        var awake = _services.GetRequiredService<AwakeService>();
        _tray.Update(awake.IsAwake, awake.IsManualOn, awake.TooltipText, awake.ShutdownPending);
    }

    private static ServiceProvider ConfigureServices()
    {
        var services = new ServiceCollection();

        services.AddSingleton(_ =>
        {
            var client = new HttpClient { Timeout = TimeSpan.FromSeconds(100) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("CoffeCup/1.0");
            return client;
        });

        services.AddSingleton<SettingsService>();
        services.AddSingleton<AppearanceService>();
        services.AddSingleton<IContentDialogService, ContentDialogService>();
        services.AddSingleton<DialogService>();
        services.AddSingleton<UpdateService>();
        services.AddSingleton<PowerRequest>();
        services.AddSingleton<ScreenService>();
        services.AddSingleton<MetricsSampler>();
        services.AddSingleton<AwakeService>();
        services.AddSingleton<WebHostService>();
        services.AddSingleton<HotkeyService>();
        services.AddSingleton<HistoryService>();
        services.AddSingleton<WakeTimerService>();
        services.AddSingleton<LidService>();

        services.AddSingleton<HomePageViewModel>();
        services.AddSingleton<SchedulePageViewModel>();
        services.AddSingleton<TriggersPageViewModel>();
        services.AddSingleton<DisplayPageViewModel>();
        services.AddSingleton<WebAccessPageViewModel>();
        services.AddSingleton<HistoryPageViewModel>();
        services.AddSingleton<SettingsPageViewModel>();
        services.AddSingleton<HomePage>();
        services.AddSingleton<SchedulePage>();
        services.AddSingleton<TriggersPage>();
        services.AddSingleton<DisplayPage>();
        services.AddSingleton<WebAccessPage>();
        services.AddSingleton<HistoryPage>();
        services.AddSingleton<SettingsPage>();
        services.AddSingleton<MainWindow>();

        return services.BuildServiceProvider();
    }

    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        var log = WriteErrorLog(e.Exception);
        var message = e.Exception.Message;
        if (log != null)
        {
            message += Environment.NewLine + Environment.NewLine + log;
        }

        e.Handled = true;
        if (IsSmokeTest)
        {
            // No dialog on a CI runner: the error is in error.log and the exit code fails the step.
            Shutdown(2);
            return;
        }

        MessageBox.Show(message, Loc.Get("Error_Title"), MessageBoxButton.OK, MessageBoxImage.Error);
    }

    /// <summary>Appends the full exception to %LOCALAPPDATA%\CoffeCup\error.log; returns the log path.</summary>
    private static string? WriteErrorLog(Exception exception)
    {
        try
        {
            var path = Path.Combine(SettingsService.DataFolder, "error.log");
            Directory.CreateDirectory(SettingsService.DataFolder);
            File.AppendAllText(path, $"[{DateTime.Now:O}] {exception}{Environment.NewLine}{Environment.NewLine}");
            return path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
