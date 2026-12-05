using CommunityToolkit.Mvvm.Input;
using CoffeCup.App.Localization;
using CoffeCup.App.Services;

namespace CoffeCup.App.ViewModels;

/// <summary>One global hotkey on the settings page: its combination, recording state and problem, if any.</summary>
public sealed partial class HotkeyRowViewModel : LocalizedViewModel
{
    private readonly SettingsService _settings;
    private readonly HotkeyService _hotkeys;
    private bool _isRecording;

    public HotkeyRowViewModel(HotkeyAction action, SettingsService settings, HotkeyService hotkeys)
    {
        Action = action;
        _settings = settings;
        _hotkeys = hotkeys;
        hotkeys.Changed += (_, _) =>
        {
            OnPropertyChanged(nameof(Text));
            OnPropertyChanged(nameof(Problem));
        };
    }

    public HotkeyAction Action { get; }

    public string Title => Loc.Get($"Hotkey_{Action}");

    /// <summary>"Ctrl+Alt+Shift+C"; empty when not assigned.</summary>
    public string Text
    {
        get => _settings.Settings.Hotkeys.Get(Action);
        set
        {
            if (value == Text)
            {
                return;
            }

            _settings.Settings.Hotkeys.Set(Action, value ?? string.Empty);
            _settings.Save();
            _hotkeys.Apply();
        }
    }

    /// <summary>Set by the field while it records: the hotkeys are released meanwhile.</summary>
    public bool IsRecording
    {
        get => _isRecording;
        set
        {
            if (value == _isRecording)
            {
                return;
            }

            _isRecording = value;
            if (value)
            {
                _hotkeys.Suspend();
            }
            else
            {
                _hotkeys.Resume();
            }

            OnPropertyChanged();
        }
    }

    /// <summary>Why the hotkey does not work, or empty.</summary>
    public string Problem => _hotkeys.StateOf(Action) switch
    {
        HotkeyState.Busy => Loc.Get("Hotkey_Busy"),
        HotkeyState.Invalid => Loc.Get("Hotkey_Invalid"),
        _ => string.Empty,
    };

    [RelayCommand]
    private void Clear() => Text = string.Empty;
}
