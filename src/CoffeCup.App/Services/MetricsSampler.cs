using CoffeCup.App.Native;
using CoffeCup.Core.Awake;
using CoffeCup.Core.Monitoring;

namespace CoffeCup.App.Services;

/// <summary>Collects a <see cref="MetricsSample"/>; called every few seconds from a background thread.</summary>
public sealed class MetricsSampler : IDisposable
{
    private static readonly TimeSpan ProcessInterval = TimeSpan.FromSeconds(5);
    private readonly CpuMeter _cpu = new();
    private readonly Lazy<GpuMeter> _gpu = new(() => new GpuMeter());
    private readonly NetworkMeter _network = new();
    private readonly AudioMeter _audio = new();
    private IReadOnlyCollection<string> _processes = [];
    private IReadOnlyCollection<ProcessDetail>? _details;
    private IReadOnlyCollection<string>? _titles;
    private DateTime _processesAt = DateTime.MinValue;

    public bool GpuAvailable => _gpu.IsValueCreated && _gpu.Value.IsAvailable;

    /// <param name="rules">Rules of the "running programs" trigger; empty when the trigger is off.</param>
    /// <param name="wantAudio">The "sound is playing" trigger is on: listen to the output devices.</param>
    public MetricsSample Sample(IReadOnlyList<ProcessRule> rules, bool wantAudio)
    {
        var now = DateTime.UtcNow;
        if (rules.Count > 0 && now - _processesAt >= ProcessInterval)
        {
            _processes = ProcessList.RunningNames();
            _details = ReadDetails(rules);
            _titles = rules.Any(r => r.Kind == ProcessRuleKind.WindowTitle) ? ProcessInspector.WindowTitles() : null;
            _processesAt = now;
        }
        else if (rules.Count == 0)
        {
            _processes = [];
            _details = null;
            _titles = null;
        }

        var power = NativeMethods.GetSystemPowerStatus(out var status) ? status : default;
        var onBattery = power.ACLineStatus == 0;
        int? charge = power.BatteryLifePercent is <= 100 ? power.BatteryLifePercent : null;

        return new MetricsSample(_cpu.Sample(), _gpu.Value.Sample(), _network.Sample(), _processes, IdleTime(), onBattery, charge, _details, _titles, _audio.Sample(wantAudio));
    }

    /// <summary>Command lines only of the processes the rules name (of all for a "*" rule).</summary>
    private static List<ProcessDetail>? ReadDetails(IReadOnlyList<ProcessRule> rules)
    {
        var needed = rules.Where(r => r.NeedsCommandLine).ToList();
        if (needed.Count == 0)
        {
            return null;
        }

        var names = needed.Any(r => r.Name == ProcessRule.AnyName)
            ? null
            : new HashSet<string>(needed.Select(r => r.Name), StringComparer.OrdinalIgnoreCase);
        return ProcessInspector.Details(names);
    }

    public static TimeSpan IdleTime()
    {
        var info = new NativeMethods.LastInputInfo { Size = 8 };
        if (!NativeMethods.GetLastInputInfo(ref info))
        {
            return TimeSpan.Zero;
        }

        // Both are 32-bit tick counts; unsigned subtraction handles the 49.7-day wrap.
        var idleMs = unchecked((uint)Environment.TickCount - info.Time);
        return TimeSpan.FromMilliseconds(idleMs);
    }

    public void Dispose()
    {
        _audio.Dispose();
        if (_gpu.IsValueCreated)
        {
            _gpu.Value.Dispose();
        }
    }
}
