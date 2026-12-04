using System.Text.Json;
using CoffeCup.Core.Awake;

namespace CoffeCup.Core.Web;

public static class RemoteStatusFactory
{
    public static RemoteStatus Create(AwakeEngine engine, AwakeDecision decision, MetricsSample sample, DateTimeOffset now, string language, string version) =>
        new(
            decision.KeepSystem,
            decision.KeepDisplay,
            Camel(engine.Mode.ToString()),
            engine.Mode == ManualMode.Timer ? engine.TimerUntil : null,
            engine.Mode == ManualMode.Timer && engine.TimerUntil is { } until ? Math.Max(0, (until - now).TotalSeconds) : null,
            decision.Reasons.Select(r => Camel(r.ToString())).ToList(),
            decision.Process,
            Camel(decision.PowerBlock.ToString()),
            Round(sample.CpuPercent),
            Round(sample.GpuPercent),
            Round(sample.NetworkBytesPerSecond / 1024),
            language,
            version,
            Environment.MachineName);

    private static string Camel(string name) => JsonNamingPolicy.CamelCase.ConvertName(name);

    private static double? Round(double? value) => value is { } v ? Math.Round(v, 1) : null;
}
