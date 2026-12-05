using System.Globalization;

namespace CoffeCup.Core.Input;

/// <summary>Modifier keys, with the values of RegisterHotKey's MOD_* flags.</summary>
[Flags]
public enum HotkeyModifiers
{
    None = 0,
    Alt = 0x1,
    Control = 0x2,
    Shift = 0x4,
    Win = 0x8,
}

/// <summary>
/// A global key combination such as "Ctrl+Alt+Shift+C", stored in settings as text. The key is a Windows
/// virtual-key code; only keys with a stable name on every keyboard layout are offered (letters, digits,
/// F1–F24, numpad digits, navigation keys, Space, Pause).
/// </summary>
public readonly record struct Hotkey(HotkeyModifiers Modifiers, int VirtualKey)
{
    private static readonly Dictionary<int, string> Names = BuildNames();
    private static readonly Dictionary<string, int> Codes = Names.ToDictionary(p => p.Value, p => p.Key, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Usable as a global hotkey: needs Ctrl, Alt or Win (Shift alone would swallow typing), except F13–F24,
    /// which no program uses for anything else.
    /// </summary>
    public bool IsValid =>
        Names.ContainsKey(VirtualKey)
        && ((Modifiers & (HotkeyModifiers.Control | HotkeyModifiers.Alt | HotkeyModifiers.Win)) != 0 || VirtualKey is >= 0x7C and <= 0x87);

    /// <summary>Name of a supported key ("C", "F5", "Num 7", "PageUp"), or null.</summary>
    public static string? KeyName(int virtualKey) => Names.GetValueOrDefault(virtualKey);

    /// <summary>"Ctrl+Alt+Shift+C"; accepts "Control", "Win"/"Windows", any case and spaces around "+".</summary>
    public static bool TryParse(string? text, out Hotkey hotkey)
    {
        hotkey = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var parts = text.Split('+', StringSplitOptions.TrimEntries);
        var modifiers = HotkeyModifiers.None;
        for (var i = 0; i < parts.Length - 1; i++)
        {
            var m = parts[i].ToLowerInvariant() switch
            {
                "ctrl" or "control" => HotkeyModifiers.Control,
                "alt" => HotkeyModifiers.Alt,
                "shift" => HotkeyModifiers.Shift,
                "win" or "windows" => HotkeyModifiers.Win,
                _ => HotkeyModifiers.None,
            };
            if (m == HotkeyModifiers.None || (modifiers & m) != 0)
            {
                return false;
            }

            modifiers |= m;
        }

        if (!Codes.TryGetValue(parts[^1], out var key))
        {
            return false;
        }

        hotkey = new Hotkey(modifiers, key);
        return true;
    }

    /// <summary>Modifiers in the order Windows shows them: Ctrl, Alt, Shift, Win.</summary>
    public static string FormatModifiers(HotkeyModifiers modifiers)
    {
        var parts = new List<string>(4);
        if (modifiers.HasFlag(HotkeyModifiers.Control))
        {
            parts.Add("Ctrl");
        }

        if (modifiers.HasFlag(HotkeyModifiers.Alt))
        {
            parts.Add("Alt");
        }

        if (modifiers.HasFlag(HotkeyModifiers.Shift))
        {
            parts.Add("Shift");
        }

        if (modifiers.HasFlag(HotkeyModifiers.Win))
        {
            parts.Add("Win");
        }

        return string.Join('+', parts);
    }

    public override string ToString()
    {
        var key = KeyName(VirtualKey) ?? "0x" + VirtualKey.ToString("X2", CultureInfo.InvariantCulture);
        var modifiers = FormatModifiers(Modifiers);
        return modifiers.Length > 0 ? modifiers + "+" + key : key;
    }

    private static Dictionary<int, string> BuildNames()
    {
        var names = new Dictionary<int, string>
        {
            [0x13] = "Pause",
            [0x20] = "Space",
            [0x21] = "PageUp",
            [0x22] = "PageDown",
            [0x23] = "End",
            [0x24] = "Home",
            [0x25] = "Left",
            [0x26] = "Up",
            [0x27] = "Right",
            [0x28] = "Down",
            [0x2D] = "Insert",
            [0x2E] = "Delete",
        };

        for (var c = 'A'; c <= 'Z'; c++)
        {
            names[c] = c.ToString();
        }

        for (var d = 0; d <= 9; d++)
        {
            names[0x30 + d] = d.ToString(CultureInfo.InvariantCulture);
            names[0x60 + d] = "Num " + d.ToString(CultureInfo.InvariantCulture);
        }

        for (var f = 1; f <= 24; f++)
        {
            names[0x6F + f] = "F" + f.ToString(CultureInfo.InvariantCulture);
        }

        return names;
    }
}
