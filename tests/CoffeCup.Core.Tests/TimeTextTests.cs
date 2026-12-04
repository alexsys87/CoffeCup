using CoffeCup.Core.Awake;

namespace CoffeCup.Core.Tests;

public sealed class TimeTextTests
{
    [Theory]
    [InlineData("7:00", 7, 0)]
    [InlineData("07.30", 7, 30)]
    [InlineData(" 23:59 ", 23, 59)]
    [InlineData("7", 7, 0)]
    [InlineData("730", 7, 30)]
    [InlineData("2330", 23, 30)]
    [InlineData("24:00", 0, 0)]
    public void Times_are_parsed(string text, int h, int m)
    {
        Assert.True(TimeText.TryParse(text, out var time));
        Assert.Equal(new TimeSpan(h, m, 0), time);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("25:00")]
    [InlineData("7:60")]
    [InlineData("7:5")]
    [InlineData("abc")]
    [InlineData("1:2:3")]
    public void Bad_times_are_rejected(string? text) => Assert.False(TimeText.TryParse(text, out _));

    [Fact]
    public void Formatting()
    {
        Assert.Equal("07:05", TimeText.Format(new TimeSpan(7, 5, 0)));
        Assert.Equal("1:05:09", TimeText.FormatDuration(new TimeSpan(1, 5, 9)));
        Assert.Equal("4:07", TimeText.FormatDuration(new TimeSpan(0, 4, 7)));
        Assert.Equal("0:00", TimeText.FormatDuration(TimeSpan.FromSeconds(-5)));
    }

    [Fact]
    public void Next_occurrence_moves_to_tomorrow_when_passed()
    {
        var now = new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.FromHours(3));
        Assert.Equal(now.Date.AddHours(12), TimeText.NextOccurrence(now, new TimeSpan(12, 0, 0)).DateTime);
        Assert.Equal(now.Date.AddDays(1).AddHours(7), TimeText.NextOccurrence(now, new TimeSpan(7, 0, 0)).DateTime);
    }
}
