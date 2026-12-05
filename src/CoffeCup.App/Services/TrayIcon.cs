using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Interop;
using CoffeCup.App.Localization;
using CoffeCup.App.Native;
using Wpf.Ui.Controls;
using MenuItem = System.Windows.Controls.MenuItem;
using WinForms = System.Windows.Forms;

namespace CoffeCup.App.Services;

/// <summary>
/// Notification-area icon (as in LanMirror): the reliable WinForms NotifyIcon for the icon itself and a
/// WPF ContextMenu styled by WPF-UI for the menu. Menu texts are bound to <see cref="Loc"/>.
/// </summary>
public sealed class TrayIcon : IDisposable
{
    private readonly WinForms.NotifyIcon _icon;
    private readonly ContextMenu _menu;
    private readonly MenuItem _toggleItem;
    private readonly MenuItem _cancelShutdownItem;
    private readonly MenuItem _extendItem;
    private readonly MenuItem _monitorOffItem;
    private readonly MenuItem _blackScreenItem;
    private readonly System.Drawing.Icon _iconOn = LoadIcon("tray-on.ico");
    private readonly System.Drawing.Icon _iconOff = LoadIcon("tray-off.ico");

    public TrayIcon(TrayActions actions)
    {
        _icon = new WinForms.NotifyIcon { Icon = _iconOff, Text = "CoffeCup", Visible = false };
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == WinForms.MouseButtons.Left)
            {
                actions.Show();
            }
        };
        _icon.MouseUp += (_, e) =>
        {
            if (e.Button == WinForms.MouseButtons.Right)
            {
                ShowMenu();
            }
        };
        _icon.BalloonTipClicked += (_, _) => actions.Show();

        _menu = new ContextMenu { Placement = PlacementMode.MousePoint, StaysOpen = false };
        _menu.Items.Add(Item("Tray_Open", SymbolRegular.Window24, actions.Show, bold: true));
        _menu.Items.Add(new Separator());
        _toggleItem = Item("Tray_TurnOn", SymbolRegular.Play24, actions.Toggle);
        _menu.Items.Add(_toggleItem);
        var timer = Item("Tray_Timer", SymbolRegular.Timer24, () => { });
        foreach (var hours in new[] { 1, 2, 3, 4 })
        {
            var h = hours;
            var sub = new MenuItem();
            sub.SetBinding(HeaderedItemsControl.HeaderProperty, new Binding($"[Timer_Hours{h}]") { Source = Loc.Instance });
            sub.Click += (_, _) => actions.Timer(TimeSpan.FromHours(h));
            timer.Items.Add(sub);
        }

        timer.Items.Add(new Separator());
        _extendItem = Item("Home_Extend", SymbolRegular.Add24, () => actions.Extend(TimeSpan.FromMinutes(30)));
        timer.Items.Add(_extendItem);
        _menu.Items.Add(timer);
        _menu.Items.Add(new Separator());
        _monitorOffItem = Item("Tray_MonitorOff", SymbolRegular.Desktop24, actions.MonitorOff);
        _menu.Items.Add(_monitorOffItem);
        _blackScreenItem = Item("Tray_BlackScreen", SymbolRegular.DarkTheme24, actions.BlackScreen);
        _menu.Items.Add(_blackScreenItem);
        _cancelShutdownItem = Item("Tray_CancelShutdown", SymbolRegular.DismissCircle24, actions.CancelShutdown);
        _cancelShutdownItem.Visibility = Visibility.Collapsed;
        _menu.Items.Add(_cancelShutdownItem);
        _menu.Items.Add(new Separator());
        _menu.Items.Add(Item("Tray_Exit", SymbolRegular.Power24, actions.Exit));
    }

    public bool Visible
    {
        get => _icon.Visible;
        set => _icon.Visible = value;
    }

    public void Update(bool awake, bool manualOn, string tooltip, bool shutdownPending)
    {
        _icon.Icon = awake ? _iconOn : _iconOff;
        _toggleItem.SetBinding(HeaderedItemsControl.HeaderProperty, new Binding(manualOn ? "[Tray_TurnOff]" : "[Tray_TurnOn]") { Source = Loc.Instance });
        _toggleItem.Icon = new SymbolIcon { Symbol = manualOn ? SymbolRegular.Stop24 : SymbolRegular.Play24 };
        _cancelShutdownItem.Visibility = shutdownPending ? Visibility.Visible : Visibility.Collapsed;

        // NotifyIcon.Text is limited to 127 characters.
        _icon.Text = tooltip.Length > 127 ? tooltip[..127] : tooltip;
    }

    /// <summary>Shows the global hotkeys next to the menu items they run.</summary>
    public void SetGestures(Func<HotkeyAction, string> gesture)
    {
        _toggleItem.InputGestureText = gesture(HotkeyAction.Toggle);
        _extendItem.InputGestureText = gesture(HotkeyAction.Extend);
        _monitorOffItem.InputGestureText = gesture(HotkeyAction.MonitorOff);
        _blackScreenItem.InputGestureText = gesture(HotkeyAction.BlackScreen);
    }

    public void ShowBalloon(string title, string text)
    {
        if (_icon.Visible)
        {
            _icon.ShowBalloonTip(4000, title, text, WinForms.ToolTipIcon.Info);
        }
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        _iconOn.Dispose();
        _iconOff.Dispose();
    }

    private static MenuItem Item(string key, SymbolRegular symbol, Action action, bool bold = false)
    {
        var item = new MenuItem { Icon = new SymbolIcon { Symbol = symbol } };
        item.SetBinding(HeaderedItemsControl.HeaderProperty, new Binding($"[{key}]") { Source = Loc.Instance });
        if (bold)
        {
            item.FontWeight = FontWeights.SemiBold;
        }

        item.Click += (_, _) => action();
        return item;
    }

    private void ShowMenu()
    {
        _menu.IsOpen = true;
        // Without this the menu would not close when the user clicks elsewhere.
        if (PresentationSource.FromVisual(_menu) is HwndSource source)
        {
            NativeMethods.SetForegroundWindow(source.Handle);
        }

        _menu.Focus();
    }

    private static System.Drawing.Icon LoadIcon(string name)
    {
        var info = Application.GetResourceStream(new Uri($"pack://application:,,,/Assets/{name}"));
        if (info is null)
        {
            return System.Drawing.SystemIcons.Application;
        }

        using var stream = info.Stream;
        return new System.Drawing.Icon(stream, WinForms.SystemInformation.SmallIconSize);
    }
}

/// <summary>What the tray menu does.</summary>
public sealed record TrayActions(
    Action Show,
    Action Toggle,
    Action<TimeSpan> Timer,
    Action<TimeSpan> Extend,
    Action MonitorOff,
    Action BlackScreen,
    Action CancelShutdown,
    Action Exit);
