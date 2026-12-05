namespace CoffeCup.Core.Awake;

public enum ProcessRuleKind
{
    /// <summary>"python": a process with this name runs.</summary>
    Name,

    /// <summary>"python train.py" or "* train.py": a process (with this name, or any) whose command line contains the text.</summary>
    CommandLine,

    /// <summary>"title:Rendering": a visible window whose title contains the text.</summary>
    WindowTitle,
}

/// <summary>A running process as the platform layer sees it; <see cref="CommandLine"/> is null when not read or not readable.</summary>
public sealed record ProcessDetail(string Name, int Id, string? CommandLine);

/// <summary>
/// One line of the "running programs" trigger. A bare name (<c>python</c>) matches by process name as before;
/// <c>python train.py</c> also needs the text in the command line, <c>* train.py</c> looks at every process,
/// a name with spaces goes in quotes (<c>"My App" --render</c>), and <c>title:Rendering</c> matches a window title.
/// Text comparisons ignore case.
/// </summary>
public sealed record ProcessRule(ProcessRuleKind Kind, string Name, string Text)
{
    public const string AnyName = "*";
    public const string TitlePrefix = "title:";

    /// <summary>Text for the status line and the history ("python train.py", "title:Rendering").</summary>
    public string Label => Kind switch
    {
        ProcessRuleKind.Name => Name,
        ProcessRuleKind.CommandLine => Name.Contains(' ', StringComparison.Ordinal) ? $"\"{Name}\" {Text}" : $"{Name} {Text}",
        _ => TitlePrefix + Text,
    };

    /// <summary>Needs the command lines of processes called <see cref="Name"/> (of all processes for "*").</summary>
    public bool NeedsCommandLine => Kind == ProcessRuleKind.CommandLine;

    public static ProcessRule? Parse(string? line)
    {
        var s = line?.Trim() ?? string.Empty;
        if (s.Length == 0)
        {
            return null;
        }

        if (s.StartsWith(TitlePrefix, StringComparison.OrdinalIgnoreCase))
        {
            var title = s[TitlePrefix.Length..].Trim();
            return title.Length > 0 ? new ProcessRule(ProcessRuleKind.WindowTitle, string.Empty, title) : null;
        }

        string name, rest;
        if (s.StartsWith('"'))
        {
            var close = s.IndexOf('"', 1);
            if (close < 0)
            {
                return null;
            }

            name = s[1..close];
            rest = s[(close + 1)..];
        }
        else
        {
            var space = s.IndexOfAny([' ', '\t']);
            (name, rest) = space < 0 ? (s, string.Empty) : (s[..space], s[space..]);
        }

        name = name == AnyName ? AnyName : AwakeEngine.NormalizeProcessName(name);
        rest = rest.Trim();
        if (name.Length == 0 || (name == AnyName && rest.Length == 0))
        {
            return null;
        }

        return rest.Length == 0
            ? new ProcessRule(ProcessRuleKind.Name, name, string.Empty)
            : new ProcessRule(ProcessRuleKind.CommandLine, name, rest);
    }

    /// <summary>
    /// Splits the text of the settings box into rules: one per line; a line that is a plain list of names
    /// ("python, ffmpeg") is also split at commas and semicolons, as the box always allowed.
    /// </summary>
    public static List<string> SplitLines(string text)
    {
        var result = new List<string>();
        foreach (var raw in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            // "python, ffmpeg" is a list of names; "python train.py, fast" is one rule with a comma in its text.
            var pieces = raw.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var plainList = !raw.StartsWith(TitlePrefix, StringComparison.OrdinalIgnoreCase)
                && pieces.All(p => p.IndexOfAny([' ', '\t', '"']) < 0);
            var parts = plainList ? pieces : [raw];
            foreach (var part in parts)
            {
                if (Parse(part) is { } rule && !result.Contains(rule.Label, StringComparer.OrdinalIgnoreCase))
                {
                    result.Add(rule.Label);
                }
            }
        }

        return result;
    }

    /// <summary>The label of the first rule that matches, or null.</summary>
    public static string? FindMatch(IEnumerable<ProcessRule> rules, MetricsSample sample)
    {
        HashSet<string>? names = null;
        foreach (var rule in rules)
        {
            switch (rule.Kind)
            {
                case ProcessRuleKind.Name:
                    names ??= new HashSet<string>(sample.RunningProcesses.Select(AwakeEngine.NormalizeProcessName), StringComparer.OrdinalIgnoreCase);
                    if (names.Contains(rule.Name))
                    {
                        return rule.Label;
                    }

                    break;
                case ProcessRuleKind.CommandLine:
                    if (sample.ProcessDetails?.Any(p => rule.MatchesProcess(p)) == true)
                    {
                        return rule.Label;
                    }

                    break;
                case ProcessRuleKind.WindowTitle:
                    if (sample.WindowTitles?.Any(t => t.Contains(rule.Text, StringComparison.OrdinalIgnoreCase)) == true)
                    {
                        return rule.Label;
                    }

                    break;
            }
        }

        return null;
    }

    private bool MatchesProcess(ProcessDetail p) =>
        p.CommandLine is { } commandLine
        && (Name == AnyName || string.Equals(AwakeEngine.NormalizeProcessName(p.Name), Name, StringComparison.OrdinalIgnoreCase))
        && commandLine.Contains(Text, StringComparison.OrdinalIgnoreCase);
}
