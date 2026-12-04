using System.IO;
using System.Windows;
using CoffeCup.App.Views;
using CoffeCup.App.Views.Pages;

namespace CoffeCup.App.Services;

/// <summary>
/// "--smoke-test": exercises the real UI on a CI runner (every page, both themes, both languages, timers,
/// the black screen), then starts the web interface and stays alive for <see cref="WebWindow"/> so the
/// workflow can call the API and check "powercfg /requests". Writes %LOCALAPPDATA%\CoffeCup\smoke.log.
/// </summary>
public static class SmokeTest
{
    public const string Argument = "--smoke-test";
    private static readonly TimeSpan WebWindow = TimeSpan.FromSeconds(45);

    public static string LogPath => Path.Combine(SettingsService.DataFolder, "smoke.log");

    public static async Task<int> RunAsync(MainWindow window, AppearanceService appearance, AwakeService awake, ScreenService screen, WebHostService web)
    {
        var log = new List<string>();
        void Step(string text) => log.Add($"{DateTime.Now:HH:mm:ss.fff} {text}");

        try
        {
            await Task.Delay(1000);
            foreach (var page in new[] { typeof(HomePage), typeof(SchedulePage), typeof(TriggersPage), typeof(DisplayPage), typeof(WebAccessPage), typeof(SettingsPage) })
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
