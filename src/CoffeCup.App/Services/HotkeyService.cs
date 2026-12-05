using System.Windows.Interop;
using CoffeCup.App.Localization;
using CoffeCup.App.Native;
using CoffeCup.Core.Input;

namespace CoffeCup.App.Services;

public enum HotkeyState
{
    /// <summary>Not assigned, or all hotkeys are turned off.</summary>
    Off,

    /// <summary>Registered: works in every program.</summary>
    Active,

    /// <summary>The text is not a usable combination.</summary>
    Invalid,

    /// <summary>Windows or another program already uses the combination.</summary>
    Busy,
}

/// <summary>
/// Global hotkeys via RegisterHotKey on a message-only window. <see cref="Apply"/> re-registers from the
/// settings; <see cref="Suspend"/> releases them while a hotkey field records a new combination
/// (otherwise pressing the current combination would run the action instead of reaching the field).
/// </summary>
public sealed class HotkeyService : IDisposable
{
    private const int HwndMessage = -3;
    private static readonly TimeSpan ExtendBy = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan KeyReleaseDelay = TimeSpan.FromMilliseconds(600);

    private readonly SettingsService _settings;
    private readonly AwakeService _awake;
    private readonly Dictionary<HotkeyAction, HotkeyState> _states = [];
    private readonly HashSet<int> _registered = [];
    private HwndSource? _window;
    private int _suspended;

    public HotkeyService(SettingsService settings, AwakeService awake)
    {
        _settings = settings;
        _awake = awake;
        foreach (var action in Enum.GetValues<HotkeyAction>())
        {
            _states[action] = HotkeyState.Off;
        }
    }

    /// <summary>Raised after the hotkeys were registered again (states and texts may have changed).</summary>
    public event EventHandler? Changed;

    /// <summary>A hotkey changed the state: text for a short notification (the hotkey itself shows nothing).</summary>
    public event EventHandler<string>? Feedback;

    public HotkeyState StateOf(HotkeyAction action) => _states[action];

    /// <summary>Text of an active hotkey for menus, or empty.</summary>
    public string GestureText(HotkeyAction action) =>
        _states[action] == HotkeyState.Active && Hotkey.TryParse(_settings.Settings.Hotkeys.Get(action), out var h) ? h.ToString() : string.Empty;

    /// <summary>Registers the hotkeys from the settings (again). Call on the UI thread.</summary>
    public void Apply()
    {
        UnregisterAll();
        var settings = _settings.Settings.Hotkeys;
        foreach (var action in Enum.GetValues<HotkeyAction>())
        {
            var text = settings.Get(action);
            if (!settings.Enabled || string.IsNullOrWhiteSpace(text))
            {
                _states[action] = HotkeyState.Off;
            }
            else if (!Hotkey.TryParse(text, out var hotkey) || !hotkey.IsValid)
            {
                _states[action] = HotkeyState.Invalid;
            }
            else if (_suspended > 0)
            {
                // Keeps the last known state while a field records a combination.
            }
            else
            {
                var id = (int)action + 1;
                var ok = NativeMethods.RegisterHotKey(EnsureWindow(), id, (uint)hotkey.Modifiers | NativeMethods.ModNoRepeat, (uint)hotkey.VirtualKey);
                if (ok)
                {
                    _registered.Add(id);
                }

                _states[action] = ok ? HotkeyState.Active : HotkeyState.Busy;
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Releases all hotkeys until the matching <see cref="Resume"/>.</summary>
    public void Suspend()
    {
        if (_suspended++ == 0)
        {
            UnregisterAll();
        }
    }

    public void Resume()
    {
        if (_suspended > 0 && --_suspended == 0)
        {
            Apply();
        }
    }

    public void Dispose()
    {
        UnregisterAll();
        _window?.Dispose();
        _window = null;
    }

    private nint EnsureWindow()
    {
        if (_window is null)
        {
            var parameters = new HwndSourceParameters("CoffeCup hotkeys") { ParentWindow = HwndMessage, Width = 0, Height = 0, WindowStyle = 0 };
            _window = new HwndSource(parameters);
            _window.AddHook(WndProc);
        }

        return _window.Handle;
    }

    private void UnregisterAll()
    {
        if (_window is null)
        {
            _registered.Clear();
            return;
        }

        foreach (var id in _registered)
        {
            NativeMethods.UnregisterHotKey(_window.Handle, id);
        }

        _registered.Clear();
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == NativeMethods.WmHotkey && _registered.Contains((int)wParam))
        {
            handled = true;
            Run((HotkeyAction)((int)wParam - 1));
        }

        return 0;
    }

    private async void Run(HotkeyAction action)
    {
        switch (action)
        {
            case HotkeyAction.Toggle:
                _awake.Toggle();
                Feedback?.Invoke(this, Loc.Get(_awake.IsManualOn ? "Hotkey_TurnedOn" : "Hotkey_TurnedOff"));
                break;
            case HotkeyAction.Extend:
                _awake.ExtendUnlessOn(ExtendBy);
                Feedback?.Invoke(this, _awake.IsTimerRunning ? _awake.TimerText : Loc.Get("Hotkey_TurnedOn"));
                break;
            case HotkeyAction.MonitorOff:
                // The keys are still down: their release would wake the monitor at once.
                await Task.Delay(KeyReleaseDelay);
                _awake.TurnOffMonitor();
                break;
            case HotkeyAction.BlackScreen:
                await Task.Delay(KeyReleaseDelay);
                _awake.ShowBlackScreen();
                break;
        }
    }
}
