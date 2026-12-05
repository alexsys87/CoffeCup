using CoffeCup.Core.Input;

namespace CoffeCup.Core.Tests;

public sealed class HotkeyTests
{
    [Theory]
    [InlineData("Ctrl+Alt+Shift+C", HotkeyModifiers.Control | HotkeyModifiers.Alt | HotkeyModifiers.Shift, 0x43)]
    [InlineData("win + shift + f5", HotkeyModifiers.Win | HotkeyModifiers.Shift, 0x74)]
    [InlineData("Control+Num 7", HotkeyModifiers.Control, 0x67)]
    [InlineData("Alt+PageDown", HotkeyModifiers.Alt, 0x22)]
    [InlineData("F13", HotkeyModifiers.None, 0x7C)]
    [InlineData("Ctrl+0", HotkeyModifiers.Control, 0x30)]
    public void Parses(string text, HotkeyModifiers modifiers, int key)
    {
        Assert.True(Hotkey.TryParse(text, out var h));
        Assert.Equal(new Hotkey(modifiers, key), h);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Ctrl+")]
    [InlineData("Ctrl+Ctrl+C")]
    [InlineData("Hyper+C")]
    [InlineData("Ctrl+Escape")]
    [InlineData("Ctrl+C+D")]
    public void Rejects(string? text) => Assert.False(Hotkey.TryParse(text, out _));

    [Fact]
    public void Formats_in_the_windows_order()
    {
        Assert.Equal("Ctrl+Alt+Shift+Win+B", new Hotkey(HotkeyModifiers.Win | HotkeyModifiers.Shift | HotkeyModifiers.Alt | HotkeyModifiers.Control, 0x42).ToString());
        Assert.Equal("F24", new Hotkey(HotkeyModifiers.None, 0x87).ToString());
        Assert.True(Hotkey.TryParse(new Hotkey(HotkeyModifiers.Control, 0x64).ToString(), out var back));
        Assert.Equal(new Hotkey(HotkeyModifiers.Control, 0x64), back);
    }

    [Theory]
    [InlineData("Ctrl+C", true)]
    [InlineData("Win+Space", true)]
    [InlineData("Shift+C", false)]
    [InlineData("C", false)]
    [InlineData("F5", false)]
    [InlineData("F13", true)]
    [InlineData("Shift+F24", true)]
    public void Validity(string text, bool valid)
    {
        Assert.True(Hotkey.TryParse(text, out var h));
        Assert.Equal(valid, h.IsValid);
    }
}
