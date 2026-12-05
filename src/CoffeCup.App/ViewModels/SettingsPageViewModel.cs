using System.ComponentModel;
using System.Reflection;
using System.Runtime.InteropServices;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CoffeCup.App.Localization;
using CoffeCup.App.Services;
using CoffeCup.Core.Awake;

namespace CoffeCup.App.ViewModels;

public sealed partial class SettingsPageViewModel : LocalizedViewModel
{
    private readonly SettingsService _settings;
    private readonly AppearanceService _appearance;
    private readonly DialogService _dialogs;
    private readonly UpdateService _updates;

    [ObservableProperty]
    private LocalizedOption<AppTheme> _selectedTheme;

    [ObservableProperty]
    private LocalizedOption<LanguageMode> _selectedLanguage;

    private readonly AwakeService _awake;
    private readonly HotkeyService _hotkeys;

    private string _commandResult = string.Empty;

    public SettingsPageViewModel(SettingsService settings, AppearanceService appearance, DialogService dialogs, UpdateService updates, AwakeService awake, HotkeyService hotkeys, LidService lid)
    {
        _awake = awake;
        Lid = lid;
        _hotkeys = hotkeys;
        TimerEndActions = Enum.GetValues<TimerEndAction>().Select(a => new LocalizedOption<TimerEndAction>(a, $"TimerEnd_{a}")).ToList();
        TimerWarnings =
        [
            new LocalizedOption<int>(0, "Warning_Off"),
            new LocalizedOption<int>(1, "Warning_Min1"),
            new LocalizedOption<int>(2, "Warning_Min2"),
            new LocalizedOption<int>(5, "Warning_Min5"),
            new LocalizedOption<int>(10, "Warning_Min10"),
            new LocalizedOption<int>(15, "Warning_Min15"),
        ];
        Hotkeys = Enum.GetValues<HotkeyAction>().Select(a => new HotkeyRowViewModel(a, settings, hotkeys)).ToList();
        _settings = settings;
        _appearance = appearance;
        _dialogs = dialogs;
        _updates = updates;
        Updates = updates;
        updates.PropertyChanged += OnUpdatesChanged;

        Themes = Enum.GetValues<AppTheme>().Select(t => new LocalizedOption<AppTheme>(t, $"Theme_{t}")).ToList();
        Languages =
        [
            new LocalizedOption<LanguageMode>(LanguageMode.System, "Language_System"),
            new LocalizedOption<LanguageMode>(LanguageMode.English, "Language_English"),
            new LocalizedOption<LanguageMode>(LanguageMode.Russian, "Language_Russian"),
        ];

        _selectedTheme = Themes.First(t => t.Value == settings.Settings.Theme);
        _selectedLanguage = Languages.First(l => l.Value == settings.Settings.Language);
    }

    public UpdateService Updates { get; }

    public bool Autostart
    {
        get => AutostartService.IsEnabled();
        set
        {
            try
            {
                AutostartService.Set(value);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or System.IO.IOException)
            {
            }

            OnPropertyChanged();
        }
    }

    public bool StartMinimized { get => _settings.Settings.StartMinimized; set => SaveSetting(() => _settings.Settings.StartMinimized = value); }

    public bool CloseToTray { get => _settings.Settings.CloseToTray; set => SaveSetting(() => _settings.Settings.CloseToTray = value); }

    public bool RememberManualState { get => _settings.Settings.RememberManualState; set => SaveSetting(() => _settings.Settings.RememberManualState = value); }

    public bool ShowNotifications { get => _settings.Settings.ShowNotifications; set => SaveSetting(() => _settings.Settings.ShowNotifications = value); }

    public IReadOnlyList<LocalizedOption<TimerEndAction>> TimerEndActions { get; }

    public LocalizedOption<TimerEndAction> SelectedTimerEndAction
    {
        get => TimerEndActions.First(a => a.Value == _awake.Config.Power.TimerEndAction);
        set
        {
            if (value != null)
            {
                _awake.Config.Power.TimerEndAction = value.Value;
                _awake.ConfigChanged();
                OnPropertyChanged();
            }
        }
    }

    public IReadOnlyList<LocalizedOption<int>> TimerWarnings { get; }

    public LocalizedOption<int> SelectedTimerWarning
    {
        get
        {
            var minutes = _awake.Config.Power.TimerWarningMinutes;
            return TimerWarnings.FirstOrDefault(w => w.Value == minutes) ?? TimerWarnings.MinBy(w => Math.Abs(w.Value - minutes))!;
        }

        set
        {
            if (value != null)
            {
                _awake.Config.Power.TimerWarningMinutes = value.Value;
                _awake.ConfigChanged();
                OnPropertyChanged();
            }
        }
    }

    public IReadOnlyList<HotkeyRowViewModel> Hotkeys { get; }

    public bool HotkeysEnabled
    {
        get => _settings.Settings.Hotkeys.Enabled;
        set
        {
            _settings.Settings.Hotkeys.Enabled = value;
            _settings.Save();
            _hotkeys.Apply();
            OnPropertyChanged();
        }
    }

    [RelayCommand]
    private void RestoreDefaultHotkeys()
    {
        var defaults = new HotkeySettings();
        foreach (var action in Enum.GetValues<HotkeyAction>())
        {
            _settings.Settings.Hotkeys.Set(action, defaults.Get(action));
        }

        _settings.Save();
        _hotkeys.Apply();
    }

    public LidService Lid { get; }

    public bool KeepAwakeWithLidClosed
    {
        get => _awake.Config.Power.KeepAwakeWithLidClosed;
        set
        {
            _awake.Config.Power.KeepAwakeWithLidClosed = value;
            _awake.ConfigChanged();
            OnPropertyChanged();
        }
    }

    /// <summary>Command line run when the timer ends.</summary>
    public string TimerEndCommand
    {
        get => _awake.Config.Power.TimerEndCommand;
        set
        {
            _awake.Config.Power.TimerEndCommand = value?.Trim() ?? string.Empty;
            _awake.ConfigChanged();
            CommandResult = string.Empty;
            OnPropertyChanged();
            RunCommandNowCommand.NotifyCanExecuteChanged();
        }
    }

    public string CommandResult
    {
        get => _commandResult;
        private set => SetProperty(ref _commandResult, value);
    }

    private bool CanRunCommandNow() => _awake.HasTimerEndCommand;

    /// <summary>Tries the command without waiting for the timer.</summary>
    [RelayCommand(CanExecute = nameof(CanRunCommandNow), AllowConcurrentExecutions = false)]
    private async Task RunCommandNowAsync()
    {
        CommandResult = Loc.Get("Command_Running");
        CommandResult = await _awake.RunTimerEndCommandAsync(notify: false);
    }

    public bool OnlyOnAcPower
    {
        get => _awake.Config.Power.OnlyOnAcPower;
        set
        {
            _awake.Config.Power.OnlyOnAcPower = value;
            _awake.ConfigChanged();
            OnPropertyChanged();
        }
    }

    public int MinBatteryPercent
    {
        get => _awake.Config.Power.MinBatteryPercent;
        set
        {
            _awake.Config.Power.MinBatteryPercent = Math.Clamp(value, 0, 100);
            _awake.ConfigChanged();
            OnPropertyChanged();
        }
    }

    private void SaveSetting(Action apply, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        apply();
        _settings.Save();
        OnPropertyChanged(name);
    }

    public IReadOnlyList<LocalizedOption<AppTheme>> Themes { get; }

    public IReadOnlyList<LocalizedOption<LanguageMode>> Languages { get; }

    public string VersionText => Loc.Format(
        "Settings_Version",
        Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "?",
        RuntimeInformation.FrameworkDescription.Replace(".NET ", string.Empty, StringComparison.Ordinal));

    private bool CanCheckForUpdates() => !_updates.IsBusy;

    private bool CanDownloadUpdate() => _updates.CanDownload;

    private bool CanInstallUpdate() => _updates.HasDownload;

    [RelayCommand(CanExecute = nameof(CanCheckForUpdates))]
    private Task CheckForUpdatesAsync() => _updates.CheckAsync();

    [RelayCommand(CanExecute = nameof(CanDownloadUpdate))]
    private Task DownloadUpdateAsync() => _updates.DownloadAsync();

    [RelayCommand]
    private void CancelUpdate() => _updates.Cancel();

    [RelayCommand]
    private void OpenReleasePage() => _updates.OpenReleasePage();

    [RelayCommand]
    private void ShowUpdateInFolder() => _updates.ShowDownloadInFolder();

    /// <summary>Runs the downloaded MSI and closes the app so the installer can replace it.</summary>
    [RelayCommand(CanExecute = nameof(CanInstallUpdate))]
    private async Task InstallUpdateAsync()
    {
        if (await _dialogs.ConfirmAsync(Loc.Get("Update_InstallConfirmTitle"), Loc.Get("Update_InstallConfirmMessage"), Loc.Get("Update_Install"))
            && _updates.StartInstaller())
        {
            System.Windows.Application.Current.Shutdown();
        }
    }

    private void OnUpdatesChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(UpdateService.State) or nameof(UpdateService.LastCheck) or nameof(UpdateService.Download))
        {
            CheckForUpdatesCommand.NotifyCanExecuteChanged();
            DownloadUpdateCommand.NotifyCanExecuteChanged();
            InstallUpdateCommand.NotifyCanExecuteChanged();
        }
    }

    partial void OnSelectedThemeChanged(LocalizedOption<AppTheme> value)
    {
        _settings.Settings.Theme = value.Value;
        _settings.Save();
        _appearance.ApplyTheme(value.Value);
    }

    partial void OnSelectedLanguageChanged(LocalizedOption<LanguageMode> value)
    {
        _settings.Settings.Language = value.Value;
        _settings.Save();
        AppearanceService.ApplyLanguage(value.Value);
    }
}
