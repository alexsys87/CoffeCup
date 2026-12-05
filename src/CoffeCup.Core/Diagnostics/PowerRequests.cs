namespace CoffeCup.Core.Diagnostics;

/// <summary>One power request from <c>powercfg /requests</c>.</summary>
/// <param name="Category">DISPLAY, SYSTEM, AWAYMODE, EXECUTION, PERFBOOST, ACTIVELOCKSCREEN.</param>
/// <param name="Type">PROCESS, SERVICE, DRIVER, KERNEL CALLER…</param>
/// <param name="Name">Program file name ("chrome.exe"), service or driver as Windows names it.</param>
/// <param name="Path">The full text after the type (path of the program).</param>
/// <param name="Reason">What the program says it is doing, may be empty.</param>
public sealed record PowerRequestEntry(string Category, string Type, string Name, string Path, string Reason);

/// <summary>
/// Parses the output of <c>powercfg /requests</c>. Section headers ("SYSTEM:") and the bracketed types
/// ("[PROCESS]") are English in every Windows language; "None." is translated and is simply skipped.
/// </summary>
public static class PowerRequests
{
    public static IReadOnlyList<PowerRequestEntry> Parse(string? output)
    {
        var result = new List<PowerRequestEntry>();
        if (string.IsNullOrWhiteSpace(output))
        {
            return result;
        }

        var category = string.Empty;
        string? type = null, path = null;
        var reason = new List<string>();

        void Flush()
        {
            if (type != null && path != null)
            {
                result.Add(new PowerRequestEntry(category, type, ShortName(path), path, string.Join(' ', reason)));
            }

            type = null;
            path = null;
            reason.Clear();
        }

        foreach (var raw in output.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0)
            {
                continue;
            }

            if (IsSectionHeader(line))
            {
                Flush();
                category = line[..^1];
                continue;
            }

            var close = line.StartsWith('[') ? line.IndexOf(']', StringComparison.Ordinal) : -1;
            if (close > 1)
            {
                Flush();
                type = line[1..close].Trim();
                path = line[(close + 1)..].Trim();
                continue;
            }

            if (type != null)
            {
                reason.Add(line);
            }
        }

        Flush();
        return result;
    }

    /// <summary>"\Device\HarddiskVolume3\Program Files\App\app.exe" → "app.exe"; "…\svchost.exe (wuauserv)" → "svchost.exe (wuauserv)".</summary>
    public static string ShortName(string path)
    {
        var looksLikePath = path.StartsWith('\\') || (path.Length > 2 && path[1] == ':' && path[2] == '\\');
        if (!looksLikePath)
        {
            return path;
        }

        // A service name in parentheses may follow the path.
        var paren = path.IndexOf(" (", StringComparison.Ordinal);
        var file = paren > 0 ? path[..paren] : path;
        var suffix = paren > 0 ? path[paren..] : string.Empty;
        return file[(file.LastIndexOf('\\') + 1)..] + suffix;
    }

    private static bool IsSectionHeader(string line) =>
        line.Length > 1 && line[^1] == ':' && line[..^1].All(c => c is >= 'A' and <= 'Z');
}
