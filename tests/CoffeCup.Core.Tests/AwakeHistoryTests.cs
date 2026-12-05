using CoffeCup.Core.Awake;
using CoffeCup.Core.History;

namespace CoffeCup.Core.Tests;

public sealed class AwakeHistoryTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 7, 10, 0, 0, TimeSpan.FromHours(3));

    private static readonly string[] ExpectedDetails = ["python train.py", "ffmpeg"];

    private static AwakeDecision Awake(params AwakeReason[] reasons) => AwakeDecision.None with { KeepSystem = true, Reasons = reasons };

    private static AwakeDecision Process(string label) => AwakeDecision.None with { KeepSystem = true, Reasons = [AwakeReason.Process], Process = label };

    [Fact]
    public void Same_reasons_extend_one_period()
    {
        var h = new AwakeHistory();
        Assert.True(h.Update(T0, Awake(AwakeReason.Timer)));
        Assert.False(h.Update(T0.AddSeconds(2), Awake(AwakeReason.Timer)));
        Assert.False(h.Update(T0.AddSeconds(50), Awake(AwakeReason.Timer)));
        var e = Assert.Single(h.Entries);
        Assert.Equal(HistoryKind.Awake, e.Kind);
        Assert.Equal(T0, e.Start);
        Assert.Equal(T0.AddSeconds(50), e.End);
        Assert.Equal(new[] { AwakeReason.Timer }, e.Reasons);
    }

    [Fact]
    public void Other_reasons_or_a_long_gap_start_a_new_period()
    {
        var h = new AwakeHistory();
        h.Update(T0, Awake(AwakeReason.Timer));
        h.Update(T0.AddMinutes(0.5), Awake(AwakeReason.Timer));
        Assert.True(h.Update(T0.AddMinutes(1), Awake(AwakeReason.Timer, AwakeReason.Cpu)));
        h.Update(T0.AddMinutes(1.5), Awake(AwakeReason.Timer, AwakeReason.Cpu));
        Assert.True(h.Update(T0.AddMinutes(10), Awake(AwakeReason.Timer, AwakeReason.Cpu)));
        h.Update(T0.AddMinutes(10.5), Awake(AwakeReason.Timer, AwakeReason.Cpu));

        Assert.Equal(3, h.Entries.Count);
        Assert.Equal(TimeSpan.FromMinutes(0.5), h.Entries[0].Duration);
        Assert.Equal(T0.AddMinutes(1.5), h.Entries[1].End);
        Assert.Equal(T0.AddMinutes(10), h.Entries[2].Start);
    }

    [Fact]
    public void Process_rule_is_kept_and_splits_periods()
    {
        var h = new AwakeHistory();
        h.Update(T0, Process("python train.py"));
        h.Update(T0.AddSeconds(2), Process("python train.py"));
        h.Update(T0.AddSeconds(4), Process("ffmpeg"));
        h.Update(T0.AddSeconds(6), Process("ffmpeg"));
        Assert.Equal(ExpectedDetails, h.Entries.Select(e => e.Detail));
    }

    [Fact]
    public void Sleep_closes_awake_period_and_is_recorded()
    {
        var h = new AwakeHistory();
        h.Update(T0, Awake(AwakeReason.Manual));
        h.Update(T0.AddMinutes(1), Awake(AwakeReason.Manual));
        h.Suspended(T0.AddMinutes(1));
        Assert.True(h.Resumed(T0.AddHours(8)));
        Assert.False(h.Resumed(T0.AddHours(9)));

        Assert.Equal(new[] { HistoryKind.Awake, HistoryKind.Sleep }, h.Entries.Select(e => e.Kind));
        Assert.Equal(TimeSpan.FromMinutes(479), h.Entries[1].Duration);
    }

    [Fact]
    public void Period_ends_when_nothing_keeps_awake_and_instant_ones_are_dropped()
    {
        var h = new AwakeHistory();
        h.Update(T0, Awake(AwakeReason.Timer));
        Assert.True(h.Update(T0.AddSeconds(2), AwakeDecision.None));
        Assert.Empty(h.Entries);
        Assert.False(h.Update(T0.AddSeconds(4), AwakeDecision.None));
    }

    [Fact]
    public void Prune_drops_old_periods()
    {
        var old = new HistoryEntry(HistoryKind.Awake, T0.AddDays(-9), T0.AddDays(-8), [AwakeReason.Manual]);
        var recent = new HistoryEntry(HistoryKind.Awake, T0.AddDays(-1), T0.AddDays(-1).AddHours(1), [AwakeReason.Manual]);
        var h = new AwakeHistory([recent, old]);
        h.Prune(T0);
        Assert.Equal(new[] { recent }, h.Entries);
    }

    [Fact]
    public void Awake_time_within_a_day_counts_overlaps_only()
    {
        var entries = new[]
        {
            new HistoryEntry(HistoryKind.Awake, T0.AddHours(-11), T0.AddHours(-9), [AwakeReason.Schedule]), // 23:00–01:00
            new HistoryEntry(HistoryKind.Sleep, T0.AddHours(-9), T0.AddHours(-2), []),
            new HistoryEntry(HistoryKind.Awake, T0, T0.AddMinutes(30), [AwakeReason.Timer]),
        };
        var dayStart = new DateTimeOffset(2026, 12, 7, 0, 0, 0, TimeSpan.FromHours(3));
        Assert.Equal(TimeSpan.FromMinutes(90), AwakeHistory.AwakeWithin(entries, dayStart, dayStart.AddDays(1)));
    }

    [Fact]
    public void Saves_and_loads()
    {
        using var dir = new TempDir();
        var path = dir.File("history.json");
        var h = new AwakeHistory();
        h.Update(T0, Process("python train.py"));
        h.Update(T0.AddMinutes(1), Process("python train.py"));
        h.Save(path);

        var loaded = AwakeHistory.Load(path);
        var e = Assert.Single(loaded);
        Assert.Equal(new HistoryEntry(HistoryKind.Awake, T0, T0.AddMinutes(1), [AwakeReason.Process], "python train.py").Start, e.Start);
        Assert.Equal(T0.AddMinutes(1), e.End);
        Assert.Equal(new[] { AwakeReason.Process }, e.Reasons);
        Assert.Equal("python train.py", e.Detail);

        File.WriteAllText(path, "{ broken");
        Assert.Empty(AwakeHistory.Load(path));
        Assert.Empty(AwakeHistory.Load(dir.File("missing.json")));
    }
}
