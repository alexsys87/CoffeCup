using System.Windows;
using System.Windows.Interop;
using CoffeCup.App.Localization;
using CoffeCup.App.Native;
using CoffeCup.App.Services;
using CoffeCup.Core.Awake;

namespace CoffeCup.App.Views;

/// <summary>
/// "The timer ends in 5:00" above the notification area, without taking the focus: lets the user add time
/// or keep the computer awake before the timer-end action (sleep, hibernate, shut down) happens.
/// Closes by itself when the timer ends, is turned off or is extended past the warning time.
/// </summary>
public partial class TimerWarningWindow : Window
{
    /// <summary>Extended past the warning time by more than this: the warning is no longer needed.</summary>
    private static readonly TimeSpan CloseMargin = TimeSpan.FromMinutes(1);
    private readonly AwakeService _awake;

    public TimerWarningWindow(AwakeService awake)
    {
        _awake = awake;
        InitializeComponent();
        _awake.StateChanged += OnStateChanged;
        Loc.Instance.CultureChanged += OnCultureChanged;
        SizeChanged += (_, _) => PlaceAboveTray();
        Refresh();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        // Rounded corners as other Windows 11 flyouts; ignored on Windows 10.
        var round = NativeMethods.DwmCornerRound;
        NativeMethods.DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, NativeMethods.DwmWindowCornerPreference, ref round, sizeof(int));
    }

    protected override void OnClosed(EventArgs e)
    {
        _awake.StateChanged -= OnStateChanged;
        Loc.Instance.CultureChanged -= OnCultureChanged;
        base.OnClosed(e);
    }

    private void OnStateChanged(object? sender, EventArgs e)
    {
        var warning = TimeSpan.FromMinutes(_awake.Config.Power.TimerWarningMinutes);
        if (!_awake.IsTimerRunning || _awake.Engine.TimerUntil - DateTimeOffset.Now > warning + CloseMargin)
        {
            Close();
            return;
        }

        Refresh();
    }

    private void OnCultureChanged(object? sender, EventArgs e) => Refresh();

    private void Refresh()
    {
        var left = _awake.Engine.TimerUntil is { } until ? until - DateTimeOffset.Now : TimeSpan.Zero;
        TitleText.Text = Loc.Format("Warning_Title", TimeText.FormatDuration(left));
        ActionText.Text = Loc.Get($"Warning_Then_{_awake.Config.Power.TimerEndAction}");
    }

    private void PlaceAboveTray()
    {
        var area = SystemParameters.WorkArea;
        Left = area.Right - ActualWidth - 12;
        Top = area.Bottom - ActualHeight - 12;
    }

    private void OnExtend30(object sender, RoutedEventArgs e) => _awake.ExtendTimer(TimeSpan.FromMinutes(30));

    private void OnExtend60(object sender, RoutedEventArgs e) => _awake.ExtendTimer(TimeSpan.FromHours(1));

    private void OnKeepAwake(object sender, RoutedEventArgs e)
    {
        _awake.TurnOn();
        Close();
    }

    private void OnDismiss(object sender, RoutedEventArgs e) => Close();
}
