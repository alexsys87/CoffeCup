using CoffeCup.Core.Commands;

namespace CoffeCup.Core.Tests;

public sealed class CommandLineTests
{
    [Theory]
    [InlineData("--on", "on")]
    [InlineData("/off", "off")]
    [InlineData("-toggle", "toggle")]
    [InlineData("--Monitor-Off", "monitor-off")]
    [InlineData("black-screen", "black-screen")]
    [InlineData("--show", "show")]
    public void Simple_commands(string arg, string action)
    {
        var r = CommandLine.Parse([arg]);
        Assert.Null(r.Error);
        Assert.Equal(action, r.Command?.Action);
    }

    [Theory]
    [InlineData(new[] { "--timer", "90" }, "timer", 90)]
    [InlineData(new[] { "--timer=2h" }, "timer", 120)]
    [InlineData(new[] { "/timer:1h30m" }, "timer", 90)]
    [InlineData(new[] { "--extend", "45m" }, "extend", 45)]
    [InlineData(new[] { "--autostart", "--timer", "1h5" }, "timer", 65)]
    public void Timer_commands(string[] args, string action, int minutes)
    {
        var r = CommandLine.Parse(args);
        Assert.Null(r.Error);
        Assert.Equal(action, r.Command?.Action);
        Assert.Equal(minutes, r.Command?.Minutes);
    }

    [Theory]
    [InlineData("--until 07:30")]
    [InlineData("--until=7.30")]
    [InlineData("/until:07:30")]
    public void Until_command(string args)
    {
        var r = CommandLine.Parse(args.Split(' '));
        Assert.Null(r.Error);
        Assert.Equal("until", r.Command?.Action);
        Assert.Equal(new TimeSpan(7, 30, 0), r.Command?.Until);
    }

    [Fact]
    public void No_command_just_starts_the_program()
    {
        Assert.Equal(new CommandLineResult(null), CommandLine.Parse([]));
        Assert.Equal(new CommandLineResult(null), CommandLine.Parse(["--autostart"]));
        Assert.Equal(new CommandLineResult(null), CommandLine.Parse(["--smoke-test"]));
    }

    [Theory]
    [InlineData("--help")]
    [InlineData("/?")]
    [InlineData("-h")]
    public void Help(string arg) => Assert.True(CommandLine.Parse([arg]).Help);

    [Theory]
    [InlineData("--timer")]
    [InlineData("--timer 0")]
    [InlineData("--timer abc")]
    [InlineData("--timer 10081")]
    [InlineData("--until 25:00")]
    [InlineData("--shutdown")]
    [InlineData("--on --off")]
    [InlineData("--on=1")]
    [InlineData("90")]
    public void Bad_arguments_are_reported(string args)
    {
        var r = CommandLine.Parse(args.Split(' '));
        Assert.NotNull(r.Error);
        Assert.Null(r.Command);
    }

    [Theory]
    [InlineData("90", 90)]
    [InlineData("90m", 90)]
    [InlineData("90min", 90)]
    [InlineData("2h", 120)]
    [InlineData("1h30m", 90)]
    [InlineData("1H30", 90)]
    [InlineData("168h", 10080)]
    public void Durations(string text, int minutes)
    {
        Assert.True(CommandLine.TryParseMinutes(text, out var m));
        Assert.Equal(minutes, m);
    }

    [Theory]
    [InlineData("")]
    [InlineData("h")]
    [InlineData("1h30x")]
    [InlineData("-5")]
    [InlineData("169h")]
    [InlineData("99999999999")]
    public void Bad_durations(string text) => Assert.False(CommandLine.TryParseMinutes(text, out _));
}
