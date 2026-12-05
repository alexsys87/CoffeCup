using CoffeCup.Core.Diagnostics;

namespace CoffeCup.Core.Tests;

public sealed class PowerRequestsTests
{
    private const string English = "DISPLAY:\r\nNone.\r\n\r\nSYSTEM:\r\n[DRIVER] Realtek High Definition Audio (HDAUDIO\\FUNC_01&VEN_10EC&DEV_0887\\4&2a3b1c5&0&0001)\r\nAn audio stream is currently in use.\r\n[PROCESS] \\Device\\HarddiskVolume3\\Program Files\\CoffeCup\\CoffeCup.exe\r\nCoffeCup: keep awake\r\n\r\nAWAYMODE:\r\nNone.\r\n\r\nEXECUTION:\r\n[PROCESS] \\Device\\HarddiskVolume3\\Windows\\System32\\svchost.exe (wuauserv)\r\nWindows Update\r\n\r\nPERFBOOST:\r\nNone.\r\n\r\nACTIVELOCKSCREEN:\r\nNone.\r\n";

    private const string Russian = "DISPLAY:\nНет.\n\nSYSTEM:\n[PROCESS] \\Device\\HarddiskVolume2\\Users\\me\\AppData\\Local\\app.exe\n\nAWAYMODE:\nНет.\n";

    [Fact]
    public void Parses_sections_types_names_and_reasons()
    {
        var r = PowerRequests.Parse(English);
        Assert.Equal(3, r.Count);

        Assert.Equal("SYSTEM", r[0].Category);
        Assert.Equal("DRIVER", r[0].Type);
        Assert.StartsWith("Realtek High Definition Audio (", r[0].Name, StringComparison.Ordinal);
        Assert.Equal("An audio stream is currently in use.", r[0].Reason);

        Assert.Equal("CoffeCup.exe", r[1].Name);
        Assert.Equal("CoffeCup: keep awake", r[1].Reason);

        Assert.Equal("EXECUTION", r[2].Category);
        Assert.Equal("svchost.exe (wuauserv)", r[2].Name);
        Assert.Equal("Windows Update", r[2].Reason);
    }

    [Fact]
    public void Translated_none_is_skipped_and_reason_may_be_empty()
    {
        var r = Assert.Single(PowerRequests.Parse(Russian));
        Assert.Equal("app.exe", r.Name);
        Assert.Equal(string.Empty, r.Reason);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Access denied.")]
    public void Nothing_to_parse(string? output) => Assert.Empty(PowerRequests.Parse(output));

    [Theory]
    [InlineData("C:\\Tools\\x.exe", "x.exe")]
    [InlineData("Legacy Kernel Caller", "Legacy Kernel Caller")]
    public void Short_names(string path, string name) => Assert.Equal(name, PowerRequests.ShortName(path));
}
