namespace CoffeCup.App.Native;

/// <summary>Total CPU load from GetSystemTimes between two calls.</summary>
internal sealed class CpuMeter
{
    private ulong _idle;
    private ulong _total;

    public double? Sample()
    {
        if (!NativeMethods.GetSystemTimes(out var idleTime, out var kernelTime, out var userTime))
        {
            return null;
        }

        // Kernel time includes idle time.
        var idle = idleTime.Value;
        var total = kernelTime.Value + userTime.Value;
        double? load = null;
        if (_total != 0 && total > _total)
        {
            var busy = (total - _total) - (idle - _idle);
            load = Math.Clamp(100.0 * busy / (total - _total), 0, 100);
        }

        _idle = idle;
        _total = total;
        return load;
    }
}
