using System.Globalization;

namespace CoffeCup.Core.Awake;

/// <summary>Parses and formats times of day typed by the user ("7:00", "07.30", "2330", "24:00").</summary>
public static class TimeText
{
    public static bool TryParse(string? text, out TimeSpan time)
    {
        time = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var s = text.Trim().Replace('.', ':').Replace('-', ':');
        int hours, minutes;
        if (s.Contains(':'))
        {
            var parts = s.Split(':');
            if (parts.Length != 2
                || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out hours)
                || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out minutes)
                || parts[1].Length != 2)
            {
                return false;
            }
        }
        else if (s.All(char.IsAsciiDigit) && s.Length is >= 1 and <= 4)
        {
            // "7" → 07:00, "730" → 07:30, "2330" → 23:30.
            var value = int.Parse(s, CultureInfo.InvariantCulture);
            (hours, minutes) = s.Length <= 2 ? (value, 0) : (value / 100, value % 100);
        }
        else
        {
            return false;
        }

        if (hours == 24 && minutes == 0)
        {
            hours = 0;
        }

        if (hours is < 0 or > 23 || minutes is < 0 or > 59)
        {
            return false;
        }

        time = new TimeSpan(hours, minutes, 0);
        return true;
    }

    public static string Format(TimeSpan time) => $"{(int)time.TotalHours % 24:00}:{time.Minutes:00}";

    /// <summary>"1:05:09" / "45:12" style countdown.</summary>
    public static string FormatDuration(TimeSpan span)
    {
        if (span < TimeSpan.Zero)
        {
            span = TimeSpan.Zero;
        }

        return span.TotalHours >= 1
            ? $"{(int)span.TotalHours}:{span.Minutes:00}:{span.Seconds:00}"
            : $"{span.Minutes}:{span.Seconds:00}";
    }

    /// <summary>The next occurrence of <paramref name="time"/> after <paramref name="now"/> (tomorrow if already passed).</summary>
    public static DateTimeOffset NextOccurrence(DateTimeOffset now, TimeSpan time)
    {
        var candidate = new DateTimeOffset(now.Date + time, now.Offset);
        return candidate > now ? candidate : candidate.AddDays(1);
    }
}
