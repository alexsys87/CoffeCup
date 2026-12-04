using System.Windows;
using System.Windows.Interop;
using CoffeCup.App.Native;
using CoffeCup.App.Views;
using CoffeCup.Core.Awake;
using Microsoft.Win32;

namespace CoffeCup.App.Services;

/// <summary>Screen actions that protect OLED panels from a static picture.</summary>
public sealed class ScreenService
{
    private BlackScreenWindow? _black;

    public void Perform(IdleAction action)
    {
        switch (action)
        {
            case IdleAction.TurnOffMonitor:
                TurnOffMonitor();
                break;
            case IdleAction.Screensaver:
                StartScreensaver();
                break;
            case IdleAction.BlackScreen:
                ShowBlackScreen();
                break;
        }
    }

    /// <summary>Turns all monitors off; any input turns them back on.</summary>
    public void TurnOffMonitor()
    {
        // DefWindowProc of our own window handles SC_MONITORPOWER; posting avoids waiting on other windows.
        NativeMethods.PostMessage(MessageWindow(), NativeMethods.WmSysCommand, NativeMethods.ScMonitorPower, NativeMethods.MonitorOff);
    }

    /// <summary>Starts the screensaver chosen in Windows; without one shows a black screen instead.</summary>
    public void StartScreensaver()
    {
        if (!HasScreensaver())
        {
            ShowBlackScreen();
            return;
        }

        NativeMethods.PostMessage(MessageWindow(), NativeMethods.WmSysCommand, NativeMethods.ScScreenSave, 0);
    }

    /// <summary>A black topmost window over all monitors that closes on any input.</summary>
    public void ShowBlackScreen()
    {
        if (_black is { IsVisible: true })
        {
            return;
        }

        _black = new BlackScreenWindow();
        _black.Closed += (_, _) => _black = null;
        _black.Show();
        _black.Activate();
    }

    public void CloseBlackScreen() => _black?.Close();

    public static bool HasScreensaver()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop");
        return key?.GetValue("SCRNSAVE.EXE") is string path && path.Length > 0;
    }

    private static nint MessageWindow()
    {
        var window = Application.Current?.MainWindow;
        return window is null ? 0xFFFF : new WindowInteropHelper(window).EnsureHandle();
    }
}
