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

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandledException;

        _services = ConfigureServices();
        var settings = _services.GetRequiredService<SettingsService>();

        // Language first: windows and pages created below read their texts at construction.
        AppearanceService.ApplyLanguage(settings.Settings.Language);

        var window = _services.GetRequiredService<MainWindow>();
        var appearance = _services.GetRequiredService<AppearanceService>();
        appearance.Attach(window);
        appearance.ApplyTheme(settings.Settings.Theme);

        MainWindow = window;
        window.Show();

        _ = _services.GetRequiredService<UpdateService>().CheckOnStartupAsync();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _services?.Dispose();
        base.OnExit(e);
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

        services.AddSingleton<HomePageViewModel>();
        services.AddSingleton<SettingsPageViewModel>();
        services.AddSingleton<HomePage>();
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

        MessageBox.Show(message, Loc.Get("Error_Title"), MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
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
