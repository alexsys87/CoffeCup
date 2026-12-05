using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CoffeCup.Core.Input;
using Combination = CoffeCup.Core.Input.Hotkey;

namespace CoffeCup.App.Views;

/// <summary>
/// A read-only text box that records a key combination: click it and press the keys. Backspace or Delete
/// clears it, Esc keeps the old value, Tab moves on. <see cref="IsRecording"/> is true while it has the
/// keyboard focus, so the global hotkeys can be released meanwhile.
/// </summary>
public sealed class HotkeyBox : TextBox
{
    public static readonly DependencyProperty HotkeyProperty = DependencyProperty.Register(
        nameof(Hotkey),
        typeof(string),
        typeof(HotkeyBox),
        new FrameworkPropertyMetadata(string.Empty, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((HotkeyBox)d).ShowValue()));

    public static readonly DependencyProperty IsRecordingProperty = DependencyProperty.Register(
        nameof(IsRecording),
        typeof(bool),
        typeof(HotkeyBox),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    public static readonly DependencyProperty EmptyTextProperty = DependencyProperty.Register(
        nameof(EmptyText),
        typeof(string),
        typeof(HotkeyBox),
        new PropertyMetadata(string.Empty, (d, _) => ((HotkeyBox)d).ShowValue()));

    public HotkeyBox()
    {
        IsReadOnly = true;
        IsReadOnlyCaretVisible = false;
        IsUndoEnabled = false;
        ContextMenu = null;
        Cursor = Cursors.Hand;
        InputMethod.SetIsInputMethodEnabled(this, false);
    }

    /// <summary>The combination as text ("Ctrl+Alt+Shift+C"), empty when not assigned.</summary>
    public string Hotkey
    {
        get => (string)GetValue(HotkeyProperty);
        set => SetValue(HotkeyProperty, value);
    }

    public bool IsRecording
    {
        get => (bool)GetValue(IsRecordingProperty);
        set => SetValue(IsRecordingProperty, value);
    }

    /// <summary>Shown when no combination is assigned.</summary>
    public string EmptyText
    {
        get => (string)GetValue(EmptyTextProperty);
        set => SetValue(EmptyTextProperty, value);
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        IsRecording = true;
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        IsRecording = false;
        ShowValue();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        var key = e.Key switch
        {
            Key.System => e.SystemKey,
            Key.ImeProcessed => e.ImeProcessedKey,
            _ => e.Key,
        };
        var modifiers = CurrentModifiers();

        if (key == Key.Tab && modifiers is HotkeyModifiers.None or HotkeyModifiers.Shift)
        {
            // Keyboard navigation stays possible.
            return;
        }

        e.Handled = true;
        if (modifiers == HotkeyModifiers.None && key is Key.Back or Key.Delete)
        {
            Commit(string.Empty);
            return;
        }

        if (modifiers == HotkeyModifiers.None && key == Key.Escape)
        {
            Keyboard.ClearFocus();
            return;
        }

        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
        {
            // Only modifiers so far: show them as a hint of what is being recorded.
            Text = Combination.FormatModifiers(modifiers) + "+…";
            return;
        }

        var hotkey = new Combination(modifiers, KeyInterop.VirtualKeyFromKey(key));
        if (hotkey.IsValid)
        {
            Commit(hotkey.ToString());
        }
        else
        {
            Text = hotkey.ToString();
        }
    }

    protected override void OnPreviewKeyUp(KeyEventArgs e)
    {
        base.OnPreviewKeyUp(e);
        if (CurrentModifiers() == HotkeyModifiers.None)
        {
            // Released without a complete combination: show the stored value again.
            ShowValue();
        }
    }

    private static HotkeyModifiers CurrentModifiers()
    {
        var m = HotkeyModifiers.None;
        var wpf = Keyboard.Modifiers;
        if (wpf.HasFlag(ModifierKeys.Control))
        {
            m |= HotkeyModifiers.Control;
        }

        if (wpf.HasFlag(ModifierKeys.Alt))
        {
            m |= HotkeyModifiers.Alt;
        }

        if (wpf.HasFlag(ModifierKeys.Shift))
        {
            m |= HotkeyModifiers.Shift;
        }

        if (wpf.HasFlag(ModifierKeys.Windows) || Keyboard.IsKeyDown(Key.LWin) || Keyboard.IsKeyDown(Key.RWin))
        {
            m |= HotkeyModifiers.Win;
        }

        return m;
    }

    private void Commit(string value)
    {
        Hotkey = value;
        GetBindingExpression(HotkeyProperty)?.UpdateSource();
        ShowValue();
    }

    private void ShowValue() => Text = string.IsNullOrEmpty(Hotkey) ? EmptyText : Hotkey;
}
