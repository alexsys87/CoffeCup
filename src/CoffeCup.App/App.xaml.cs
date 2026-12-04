using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Threading;
using CoffeCup.App.Localization;
using CoffeCup.App.Services;
using CoffeCup.App.ViewModels;
using CoffeCup.App.Views;
using CoffeCup.App.Views.Pages;
using Microsoft.Extensions.DependencyInjection;
using Wpf.Ui;

namespace CoffeCup.App;

public partial class App : Application
{
    private ServiceProvider? _services;
    private SingleInstance? _singleInstance;
    private TrayIcon? _tray;
    private MainWindow? _window;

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

        _singleInstance = new SingleInstance();
        if (!_singleInstance.TryAcquire())
        {
            // Another copy is running: it shows its window.
            Shutdown();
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
            awake.TurnOffMonitor,
            awake.ShowBlackScreen,
            awake.CancelShutdown,
            () => _ = ExitAsync()))
        {
            Visible = true,
        };
        awake.StateChanged += (_, _) => UpdateTray();
        awake.Notification += (_, n) => Notify(n.Title, n.Text);
        awake.Start();
        UpdateTray();

        var hidden = settings.Settings.StartMinimized || e.Args.Contains(AutostartService.AutostartArgument, StringComparer.OrdinalIgnoreCase);
        if (!hidden)
        {
            _window.Show();
        }

        _singleInstance.OnActivationRequested(() => Dispatcher.BeginInvoke(ShowMainWindow));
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
                    _services.GetRequiredService<WebHostService>());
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
            _window?.Close();
            _tray?.Dispose();
            if (_services != null)
            {
                _services.GetRequiredService<AwakeService>().Dispose();
                var web = _services.GetRequiredService<WebHostService>().DisposeAsync().AsTask();
                await Task.WhenAny(web, Task.Delay(TimeSpan.FromSeconds(3)));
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

        services.AddSingleton<HomePageViewModel>();
        services.AddSingleton<SchedulePageViewModel>();
        services.AddSingleton<TriggersPageViewModel>();
        services.AddSingleton<DisplayPageViewModel>();
        services.AddSingleton<WebAccessPageViewModel>();
        services.AddSingleton<SettingsPageViewModel>();
        services.AddSingleton<HomePage>();
        services.AddSingleton<SchedulePage>();
        services.AddSingleton<TriggersPage>();
        services.AddSingleton<DisplayPage>();
        services.AddSingleton<WebAccessPage>();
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
