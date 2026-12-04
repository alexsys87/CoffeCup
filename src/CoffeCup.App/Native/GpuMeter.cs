using System.Runtime.InteropServices;

namespace CoffeCup.App.Native;

/// <summary>
/// GPU load as Task Manager shows it: per GPU and engine type the utilization of all processes is summed,
/// the busiest engine wins. Uses the "GPU Engine" performance counters (Windows 10 1709+, WDDM 2.x).
/// </summary>
internal sealed class GpuMeter : IDisposable
{
    private readonly nint _query;
    private readonly nint _counter;
    private bool _available;

    public GpuMeter()
    {
        try
        {
            _available = NativeMethods.PdhOpenQuery(null, 0, out _query) == 0
                && NativeMethods.PdhAddEnglishCounter(_query, @"\GPU Engine(*)\Utilization Percentage", 0, out _counter) == 0;
            if (_available)
            {
                // The first sample only primes the rate counters.
                _ = NativeMethods.PdhCollectQueryData(_query);
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            _available = false;
        }
    }

    public bool IsAvailable => _available;

    public double? Sample()
    {
        if (!_available || NativeMethods.PdhCollectQueryData(_query) != 0)
        {
            return null;
        }

        const uint format = NativeMethods.PdhFmtDouble | NativeMethods.PdhFmtNoCap100;
        uint size = 0;
        var status = NativeMethods.PdhGetFormattedCounterArray(_counter, format, ref size, out _, 0);
        if (status != NativeMethods.PdhMoreData || size == 0)
        {
            return status == 0 ? 0 : null;
        }

        var buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            if (NativeMethods.PdhGetFormattedCounterArray(_counter, format, ref size, out var count, buffer) != 0)
            {
                return null;
            }

            // PDH_FMT_COUNTERVALUE_ITEM_W: name pointer, then PDH_FMT_COUNTERVALUE aligned to 8 bytes
            // (CStatus at +8, the double at +16); 24 bytes per item on x86 and x64.
            const int itemSize = 24;
            var perEngine = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < count; i++)
            {
                var item = buffer + (i * itemSize);
                var status2 = Marshal.ReadInt32(item, 8);
                if (status2 != 0)
                {
                    continue;
                }

                var name = Marshal.PtrToStringUni(Marshal.ReadIntPtr(item)) ?? string.Empty;
                var value = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(item, 16));
                var key = EngineKey(name);
                perEngine[key] = perEngine.GetValueOrDefault(key) + value;
            }

            return perEngine.Count == 0 ? 0 : Math.Clamp(perEngine.Values.Max(), 0, 100);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    public void Dispose()
    {
        if (_available)
        {
            _ = NativeMethods.PdhCloseQuery(_query);
            _available = false;
        }
    }

    /// <summary>"pid_1234_luid_0x0_0x1_phys_0_eng_3_engtype_3D" → "luid_0x0_0x1_phys_0_eng_3_engtype_3D".</summary>
    private static string EngineKey(string instance)
    {
        var at = instance.IndexOf("luid_", StringComparison.OrdinalIgnoreCase);
        return at >= 0 ? instance[at..] : instance;
    }
}
