using CoffeCup.Core.Awake;

namespace CoffeCup.Core.Tests;

public sealed class ProcessRuleTests
{
    private static readonly string[] ExpectedLines = ["python", "ffmpeg", "qbittorrent", "python train.py, fast", "title:Render, final"];

    private static MetricsSample Sample(string[]? names = null, ProcessDetail[]? details = null, string[]? titles = null) =>
        new(0, 0, 0, names ?? [], TimeSpan.Zero, ProcessDetails: details, WindowTitles: titles);

    [Theory]
    [InlineData("python", ProcessRuleKind.Name, "python", "")]
    [InlineData("  C:\\Tools\\ffmpeg.exe ", ProcessRuleKind.Name, "ffmpeg", "")]
    [InlineData("python train.py", ProcessRuleKind.CommandLine, "python", "train.py")]
    [InlineData("python.exe   scripts/train.py --epochs 5", ProcessRuleKind.CommandLine, "python", "scripts/train.py --epochs 5")]
    [InlineData("* train.py", ProcessRuleKind.CommandLine, "*", "train.py")]
    [InlineData("\"My App\" --render", ProcessRuleKind.CommandLine, "My App", "--render")]
    [InlineData("title: Rendering ", ProcessRuleKind.WindowTitle, "", "Rendering")]
    [InlineData("TITLE:OBS", ProcessRuleKind.WindowTitle, "", "OBS")]
    public void Parses(string line, ProcessRuleKind kind, string name, string text) =>
        Assert.Equal(new ProcessRule(kind, name, text), ProcessRule.Parse(line));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("*")]
    [InlineData("title:")]
    [InlineData("\"unclosed --x")]
    public void Rejects(string? line) => Assert.Null(ProcessRule.Parse(line));

    [Theory]
    [InlineData("python")]
    [InlineData("python train.py")]
    [InlineData("* train.py")]
    [InlineData("\"My App\" --render")]
    [InlineData("title:Rendering")]
    public void Label_parses_back_to_the_same_rule(string line)
    {
        var rule = ProcessRule.Parse(line)!;
        Assert.Equal(line, rule.Label);
        Assert.Equal(rule, ProcessRule.Parse(rule.Label));
    }

    [Fact]
    public void Split_lines_keeps_old_comma_lists_and_new_rules()
    {
        var lines = ProcessRule.SplitLines("python, ffmpeg;qbittorrent\r\npython train.py, fast\n\ntitle:Render, final\nPython\n");
        Assert.Equal(ExpectedLines, lines);
    }

    [Fact]
    public void Name_rule_matches_running_name()
    {
        var rules = AwakeEngine.ParseRules(["ffmpeg", "Python.exe"]);
        Assert.Equal("Python", ProcessRule.FindMatch(rules, Sample(names: ["explorer", "python"])));
        Assert.Null(ProcessRule.FindMatch(rules, Sample(names: ["explorer"])));
    }

    [Fact]
    public void Command_line_rule_needs_the_text()
    {
        var rules = AwakeEngine.ParseRules(["python train.py"]);
        var languageServer = new ProcessDetail("python", 10, "python -m pylsp");
        var training = new ProcessDetail("python", 11, "\"C:\\Python\\python.exe\" C:\\work\\TRAIN.py --epochs 5");
        Assert.Null(ProcessRule.FindMatch(rules, Sample(names: ["python"], details: [languageServer])));
        Assert.Equal("python train.py", ProcessRule.FindMatch(rules, Sample(names: ["python"], details: [languageServer, training])));
    }

    [Fact]
    public void Command_line_rule_checks_the_name_unless_any()
    {
        var job = new ProcessDetail("node", 5, "node render.js");
        Assert.Null(ProcessRule.FindMatch(AwakeEngine.ParseRules(["python render.js"]), Sample(details: [job])));
        Assert.Equal("* render.js", ProcessRule.FindMatch(AwakeEngine.ParseRules(["* render.js"]), Sample(details: [job])));
        Assert.Null(ProcessRule.FindMatch(AwakeEngine.ParseRules(["* render.js"]), Sample(details: [job with { CommandLine = null }])));
    }

    [Fact]
    public void Title_rule_matches_window_titles()
    {
        var rules = AwakeEngine.ParseRules(["title:rendering"]);
        Assert.Equal("title:rendering", ProcessRule.FindMatch(rules, Sample(titles: ["Blender - Rendering 45%"])));
        Assert.Null(ProcessRule.FindMatch(rules, Sample(titles: ["Blender"])));
        Assert.Null(ProcessRule.FindMatch(rules, Sample()));
    }

    [Fact]
    public void Engine_reports_the_matching_rule()
    {
        var config = new AwakeConfig { Triggers = { ProcessesEnabled = true, Processes = ["python train.py"], LingerMinutes = 0 } };
        var engine = new AwakeEngine(config);
        var d = engine.Evaluate(DateTimeOffset.Now, Sample(names: ["python"], details: [new ProcessDetail("python", 1, "python train.py")]));
        Assert.Equal(new[] { AwakeReason.Process }, d.Reasons);
        Assert.Equal("python train.py", d.Process);
    }
}
