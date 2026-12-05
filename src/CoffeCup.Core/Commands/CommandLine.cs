using System.Globalization;
using CoffeCup.Core.Awake;
using CoffeCup.Core.Web;

namespace CoffeCup.Core.Commands;

/// <summary>Result of <see cref="CommandLine.Parse"/>.</summary>
/// <param name="Command">The command to run, null when the arguments only start the program.</param>
/// <param name="Help">Usage was asked for (<c>--help</c>, <c>/?</c>).</param>
/// <param name="Error">What is wrong with the arguments, null when they are fine.</param>
public sealed record CommandLineResult(RemoteRequest? Command, bool Help = false, string? Error = null);

/// <summary>
/// Commands given to <c>CoffeCup.exe</c>: <c>--on</c>, <c>--off</c>, <c>--toggle</c>, <c>--timer 90</c>,
/// <c>--extend 30</c>, <c>--until 07:30</c>, <c>--monitor-off</c>, <c>--black-screen</c>, <c>--show</c>.
/// A running copy executes them; otherwise the program starts and executes the command itself.
/// </summary>
public static class CommandLine
{
    /// <summary>Longest timer accepted, the same as in the web API: one week.</summary>
    public const int MaxMinutes = 7 * 24 * 60;

    /// <summary>Arguments the program uses itself (autostart, CI); they are not commands.</summary>
    private static readonly HashSet<string> Ignored = new(StringComparer.OrdinalIgnoreCase) { "autostart", "smoke-test" };

    private static readonly HashSet<string> Simple = new(StringComparer.Ordinal) { "on", "off", "toggle", "monitor-off", "black-screen", "show" };

    /// <summary>An action this version can execute (a newer copy may send one it does not know).</summary>
    public static bool IsKnownAction(string action) => Simple.Contains(action) || action is "timer" or "extend" or "until";

    public static CommandLineResult Parse(IReadOnlyList<string> args)
    {
        RemoteRequest? command = null;
        for (var i = 0; i < args.Count; i++)
        {
            var (name, inlineValue) = Split(args[i]);
            if (name.Length == 0 || Ignored.Contains(name))
            {
                continue;
            }

            if (name is "help" or "?" or "h")
            {
                return new CommandLineResult(null, Help: true);
            }

            if (command != null)
            {
                return new CommandLineResult(null, Error: $"Only one command at a time: \"{args[i]}\" is extra.");
            }

            if (Simple.Contains(name))
            {
                if (inlineValue != null)
                {
                    return new CommandLineResult(null, Error: $"\"{name}\" takes no value.");
                }

                command = new RemoteRequest(name);
                continue;
            }

            if (name is not ("timer" or "extend" or "until"))
            {
                return new CommandLineResult(null, Error: $"Unknown command \"{args[i]}\".");
            }

            var value = inlineValue ?? (i + 1 < args.Count ? args[++i] : null);
            if (value is null)
            {
                return new CommandLineResult(null, Error: $"\"{name}\" needs a value.");
            }

            if (name == "until")
            {
                if (!TimeText.TryParse(value, out var time))
                {
                    return new CommandLineResult(null, Error: $"\"{value}\" is not a time of day (HH:MM).");
                }

                command = new RemoteRequest(name, Until: time);
            }
            else
            {
                if (!TryParseMinutes(value, out var minutes))
                {
                    return new CommandLineResult(null, Error: $"\"{value}\" is not a duration from 1 minute to 7 days (90, 90m, 2h, 1h30m).");
                }

                command = new RemoteRequest(name, minutes);
            }
        }

        return new CommandLineResult(command);
    }

    /// <summary>Minutes as "90", "90m", "2h", "1h30m" or "1h30" (1 to <see cref="MaxMinutes"/>).</summary>
    public static bool TryParseMinutes(string? text, out int minutes)
    {
        minutes = 0;
        var s = text?.Trim().ToLowerInvariant().Replace(" ", string.Empty, StringComparison.Ordinal) ?? string.Empty;
        if (s.Length == 0)
        {
            return false;
        }

        long total;
        var h = s.IndexOf('h', StringComparison.Ordinal);
        if (h >= 0)
        {
            var rest = s[(h + 1)..];
            if (rest.EndsWith('m'))
            {
                rest = rest[..^1];
            }

            if (!TryNumber(s[..h], out var hours))
            {
                return false;
            }

            var mins = 0L;
            if (rest.Length > 0 && !TryNumber(rest, out mins))
            {
                return false;
            }

            total = hours * 60 + mins;
        }
        else if (!TryNumber(s.EndsWith("min", StringComparison.Ordinal) ? s[..^3] : s.EndsWith('m') ? s[..^1] : s, out total))
        {
            return false;
        }

        if (total is < 1 or > MaxMinutes)
        {
            return false;
        }

        minutes = (int)total;
        return true;
    }

    private static bool TryNumber(string text, out long value) =>
        long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value) && text.Length <= 6;

    /// <summary>"--timer=90" → ("timer", "90"); "/On" → ("on", null).</summary>
    private static (string Name, string? Value) Split(string arg)
    {
        var a = arg.Trim();
        if (a.StartsWith("--", StringComparison.Ordinal))
        {
            a = a[2..];
        }
        else if (a.StartsWith('-') || a.StartsWith('/'))
        {
            a = a[1..];
        }

        var eq = a.IndexOfAny(['=', ':']);

        // "until:07:30" or "until=07:30": only the first separator splits.
        return eq > 0 ? (a[..eq].ToLowerInvariant(), a[(eq + 1)..]) : (a.ToLowerInvariant(), null);
    }
}
