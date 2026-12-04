using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CoffeCup.App.Localization;
using CoffeCup.App.Services;
using CoffeCup.Core.Awake;

namespace CoffeCup.App.ViewModels;

/// <summary>Main page: current state, manual switch, timers and quick screen actions.</summary>
public sealed partial class HomePageViewModel : LocalizedViewModel
{
    private readonly SettingsService _settings;

    [ObservableProperty]
    private string _customMinutesText;

    [ObservableProperty]
    private string _untilText = "07:00";

    [ObservableProperty]
    private string _inputError = string.Empty;

    public HomePageViewModel(AwakeService awake, SettingsService settings)
    {
        Awake = awake;
        _settings = settings;
        _customMinutesText = settings.Settings.CustomTimerMinutes.ToString(Loc.Instance.Culture);
        awake.StateChanged += (_, _) => OnPropertyChanged(nameof(ToggleText));
    }

    public AwakeService Awake { get; }

    public string ToggleText => Loc.Get(Awake.IsManualOn ? "Home_TurnOff" : "Home_TurnOn");

    [RelayCommand]
    private void Toggle() => Awake.Toggle();

    /// <summary>Parameter: hours as text ("1".."4").</summary>
    [RelayCommand]
    private void Timer(string hours)
    {
        InputError = string.Empty;
        Awake.StartTimer(TimeSpan.FromHours(int.Parse(hours, System.Globalization.CultureInfo.InvariantCulture)));
    }

    [RelayCommand]
    private void Extend() => Awake.ExtendTimer(TimeSpan.FromMinutes(30));

    [RelayCommand]
    private void CustomTimer()
    {
        if (!int.TryParse(CustomMinutesText, out var minutes) || minutes is < 1 or > 7 * 24 * 60)
        {
            InputError = Loc.Get("Home_BadMinutes");
            return;
        }

        InputError = string.Empty;
        _settings.Settings.CustomTimerMinutes = minutes;
        Awake.StartTimer(TimeSpan.FromMinutes(minutes));
    }

    [RelayCommand]
    private void Until()
    {
        if (!TimeText.TryParse(UntilText, out var time))
        {
            InputError = Loc.Get("Home_BadTime");
            return;
        }

        InputError = string.Empty;
        UntilText = TimeText.Format(time);
        Awake.StartTimerUntil(time);
    }

    [RelayCommand]
    private void MonitorOff() => Awake.TurnOffMonitor();

    [RelayCommand]
    private void BlackScreen() => Awake.ShowBlackScreen();
}
