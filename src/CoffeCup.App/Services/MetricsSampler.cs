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
    private IReadOnlyCollection<string> _processes = [];
    private DateTime _processesAt = DateTime.MinValue;

    public bool GpuAvailable => _gpu.IsValueCreated && _gpu.Value.IsAvailable;

    public MetricsSample Sample(bool wantProcesses)
    {
        var now = DateTime.UtcNow;
        if (wantProcesses && now - _processesAt >= ProcessInterval)
        {
            _processes = ProcessList.RunningNames();
            _processesAt = now;
        }
        else if (!wantProcesses)
        {
            _processes = [];
        }

        var power = NativeMethods.GetSystemPowerStatus(out var status) ? status : default;
        var onBattery = power.ACLineStatus == 0;
        int? charge = power.BatteryLifePercent is <= 100 ? power.BatteryLifePercent : null;

        return new MetricsSample(_cpu.Sample(), _gpu.Value.Sample(), _network.Sample(), _processes, IdleTime(), onBattery, charge);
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
        if (_gpu.IsValueCreated)
        {
            _gpu.Value.Dispose();
        }
    }
}
