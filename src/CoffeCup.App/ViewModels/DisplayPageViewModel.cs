using CommunityToolkit.Mvvm.Input;
using CoffeCup.App.Localization;
using CoffeCup.App.Services;
using CoffeCup.Core.Awake;

namespace CoffeCup.App.ViewModels;

/// <summary>Display while kept awake, and OLED protection.</summary>
public sealed partial class DisplayPageViewModel : LocalizedViewModel
{
    private readonly AwakeService _awake;
    private readonly ScreenService _screen;

    public DisplayPageViewModel(AwakeService awake, ScreenService screen)
    {
        _awake = awake;
        _screen = screen;
        IdleActions = Enum.GetValues<IdleAction>().Select(a => new LocalizedOption<IdleAction>(a, $"IdleAction_{a}")).ToList();
    }

    public IReadOnlyList<LocalizedOption<IdleAction>> IdleActions { get; }

    public bool KeepDisplayOn
    {
        get => D.KeepDisplayOn;
        set
        {
            D.KeepDisplayOn = value;
            Changed();
        }
    }

    public LocalizedOption<IdleAction> SelectedIdleAction
    {
        get => IdleActions.First(a => a.Value == D.IdleAction);
        set
        {
            if (value is null)
            {
                return;
            }

            D.IdleAction = value.Value;
            Changed();
        }
    }

    public int IdleMinutes
    {
        get => D.IdleMinutes;
        set
        {
            D.IdleMinutes = Math.Clamp(value, 1, 24 * 60);
            Changed();
        }
    }

    public bool ScreensaverMissing => D.IdleAction == IdleAction.Screensaver && !ScreenService.HasScreensaver();

    public string IdleSummary => !D.KeepDisplayOn
        ? Loc.Get("Display_SummaryWindows")
        : D.IdleAction == IdleAction.None
            ? Loc.Get("Display_SummaryNever")
            : Loc.Format("Display_SummaryIdle", D.IdleMinutes, Loc.Get($"IdleAction_{D.IdleAction}").ToLower(Loc.Instance.Culture));

    private DisplaySettings D => _awake.Config.Display;

    [RelayCommand]
    private void TestIdleAction() => _screen.Perform(D.IdleAction == IdleAction.None ? IdleAction.BlackScreen : D.IdleAction);

    private void Changed()
    {
        _awake.ConfigChanged();
        OnPropertyChanged(string.Empty);
    }
}
