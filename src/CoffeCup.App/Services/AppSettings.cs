using CoffeCup.Core.Awake;

namespace CoffeCup.App.Services;

/// <summary>
/// Theme choice. Not named "ThemeMode": .NET 9+ WPF has System.Windows.ThemeMode,
/// and the two clash in files that import System.Windows.
/// </summary>
public enum AppTheme
{
    System,
    Light,
    Dark,
}

public enum LanguageMode
{
    System,
    English,
    Russian,
}

/// <summary>User preferences persisted between runs (settings.json).</summary>
public sealed class AppSettings
{
    /// <summary>Format version of settings.json, see <see cref="SettingsService"/> migrations.</summary>
    public const int CurrentVersion = 1;

    public int Version { get; set; }

    public AppTheme Theme { get; set; } = AppTheme.System;

    public LanguageMode Language { get; set; } = LanguageMode.System;

    public WindowPlacement? Window { get; set; }

    /// <summary>Schedule, triggers, display and power rules.</summary>
    public AwakeConfig Awake { get; set; } = new();

    /// <summary>Manual state at exit, restored at the next start when <see cref="RememberManualState"/> is on.</summary>
    public ManualMode ManualMode { get; set; }

    public DateTimeOffset? TimerUntil { get; set; }

    public bool RememberManualState { get; set; } = true;

    /// <summary>Start hidden in the notification area.</summary>
    public bool StartMinimized { get; set; }

    /// <summary>The close button hides the window to the notification area.</summary>
    public bool CloseToTray { get; set; } = true;

    public bool ShowNotifications { get; set; } = true;

    /// <summary>The "still running in the tray" hint was shown once.</summary>
    public bool TrayHintShown { get; set; }

    /// <summary>Last value typed into "custom timer", minutes.</summary>
    public int CustomTimerMinutes { get; set; } = 90;

    public WebSettings Web { get; set; } = new();

    public HotkeySettings Hotkeys { get; set; } = new();

    /// <summary>Look for a new release on GitHub at startup (at most about once a day).</summary>
    public bool CheckForUpdates { get; set; } = true;

    /// <summary>Also offer releases marked as pre-release. Off by default.</summary>
    public bool IncludePrereleaseUpdates { get; set; }

    /// <summary>When the last successful update check happened.</summary>
    public DateTimeOffset? LastUpdateCheck { get; set; }

    /// <summary>
    /// The lid action of the power plan before <see cref="LidService"/> changed it; null while it is not changed.
    /// Kept here so that the next start puts it back after a crash.
    /// </summary>
    public LidOverride? LidOverride { get; set; }
}

/// <summary>Original "when I close the lid" values of a power plan (0 do nothing, 1 sleep, 2 hibernate, 3 shut down).</summary>
public sealed class LidOverride
{
    public Guid Scheme { get; set; }

    public uint Ac { get; set; }

    public uint Dc { get; set; }
}

/// <summary>Main window bounds (in the "normal" state) and whether it was maximized.</summary>
public sealed class WindowPlacement
{
    public double Left { get; set; }

    public double Top { get; set; }

    public double Width { get; set; }

    public double Height { get; set; }

    public bool Maximized { get; set; }
}

/// <summary>Web interface and API.</summary>
public sealed class WebSettings
{
    public bool Enabled { get; set; } = true;

    /// <summary>Reachable from other devices; otherwise only from this computer.</summary>
    public bool AllowLan { get; set; }

    public int Port { get; set; } = 8765;

    /// <summary>Optional PIN for the API; empty means none.</summary>
    public string Pin { get; set; } = string.Empty;
}

public enum HotkeyAction
{
    Toggle,
    Extend,
    MonitorOff,
    BlackScreen,
}

/// <summary>Global hotkeys as text ("Ctrl+Alt+Shift+C"); empty means not assigned.</summary>
public sealed class HotkeySettings
{
    public bool Enabled { get; set; } = true;

    /// <summary>"Keep awake" on / off.</summary>
    public string Toggle { get; set; } = "Ctrl+Alt+Shift+C";

    /// <summary>+30 minutes to the timer (or a 30-minute timer).</summary>
    public string Extend { get; set; } = "Ctrl+Alt+Shift+T";

    public string MonitorOff { get; set; } = "Ctrl+Alt+Shift+M";

    public string BlackScreen { get; set; } = "Ctrl+Alt+Shift+B";

    public string Get(HotkeyAction action) => action switch
    {
        HotkeyAction.Toggle => Toggle,
        HotkeyAction.Extend => Extend,
        HotkeyAction.MonitorOff => MonitorOff,
        HotkeyAction.BlackScreen => BlackScreen,
        _ => string.Empty,
    } ?? string.Empty;

    public void Set(HotkeyAction action, string value)
    {
        switch (action)
        {
            case HotkeyAction.Toggle:
                Toggle = value;
                break;
            case HotkeyAction.Extend:
                Extend = value;
                break;
            case HotkeyAction.MonitorOff:
                MonitorOff = value;
                break;
            case HotkeyAction.BlackScreen:
                BlackScreen = value;
                break;
        }
    }
}
