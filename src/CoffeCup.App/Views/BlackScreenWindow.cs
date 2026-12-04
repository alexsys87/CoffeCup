using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace CoffeCup.App.Views;

/// <summary>
/// Black window over all monitors (OLED-safe "screen off" when the monitor cannot be turned off).
/// Closes on a key, a click or a real mouse movement.
/// </summary>
public sealed class BlackScreenWindow : Window
{
    private Point? _firstMouse;

    public BlackScreenWindow()
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Background = Brushes.Black;
        Cursor = Cursors.None;
        WindowStartupLocation = WindowStartupLocation.Manual;

        // Virtual screen in device-independent units; a margin covers rounding with mixed DPI.
        Left = SystemParameters.VirtualScreenLeft - 8;
        Top = SystemParameters.VirtualScreenTop - 8;
        Width = SystemParameters.VirtualScreenWidth + 16;
        Height = SystemParameters.VirtualScreenHeight + 16;
    }

    protected override void OnKeyDown(KeyEventArgs e) => Close();

    protected override void OnMouseDown(MouseButtonEventArgs e) => Close();

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        _firstMouse ??= p;
        if (Math.Abs(p.X - _firstMouse.Value.X) > 20 || Math.Abs(p.Y - _firstMouse.Value.Y) > 20)
        {
            Close();
        }
    }

    protected override void OnDeactivated(EventArgs e)
    {
        base.OnDeactivated(e);
        // Another window took the focus (e.g. a notification): stay on top.
        Topmost = true;
    }
}
