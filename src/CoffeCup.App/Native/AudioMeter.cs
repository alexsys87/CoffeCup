using System.Runtime.InteropServices;

namespace CoffeCup.App.Native;

/// <summary>
/// "Is sound playing": reads the peak meters of all active output devices (WASAPI IAudioMeterInformation)
/// five times a second on a pool thread and remembers when sound was last heard. A single reading every
/// two seconds would often land in a quiet moment of speech or between notes.
/// </summary>
internal sealed class AudioMeter : IDisposable
{
    /// <summary>About -60 dBFS: silence and dithering noise stay below it.</summary>
    private const float Threshold = 0.001f;
    private const uint DeviceStateActive = 0x1;
    private const uint ClsCtxAll = 0x17;
    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan Recent = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan DeviceRefresh = TimeSpan.FromSeconds(15);

    private readonly object _lock = new();
    private Timer? _timer;
    private IMMDeviceEnumerator? _enumerator;
    private List<IAudioMeterInformation> _meters = [];
    private DateTime _devicesAt = DateTime.MinValue;
    private DateTime _lastSound = DateTime.MinValue;
    private bool _available = true;

    /// <summary>Sound was heard in the last few seconds; null when the audio system cannot be read.</summary>
    public bool? Sample(bool wanted)
    {
        lock (_lock)
        {
            if (!wanted)
            {
                Stop();
                return null;
            }

            _timer ??= new Timer(_ => Read(), null, TimeSpan.Zero, Poll);
            return _available ? DateTime.UtcNow - _lastSound < Recent : null;
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            Stop();
        }
    }

    private void Stop()
    {
        _timer?.Dispose();
        _timer = null;
        ReleaseMeters();
        if (_enumerator != null)
        {
            Marshal.ReleaseComObject(_enumerator);
            _enumerator = null;
        }

        _devicesAt = DateTime.MinValue;
    }

    private void Read()
    {
        // Skips a tick instead of queueing up when the previous one is still running.
        if (!Monitor.TryEnter(_lock))
        {
            return;
        }

        try
        {
            if (_timer is null)
            {
                return;
            }

            var now = DateTime.UtcNow;
            if (now - _devicesAt >= DeviceRefresh)
            {
                // Headphones or a monitor with speakers may come and go.
                LoadMeters();
                _devicesAt = now;
            }

            foreach (var meter in _meters)
            {
                if (meter.GetPeakValue(out var peak) == 0 && peak > Threshold)
                {
                    _lastSound = now;
                    break;
                }
            }

            _available = true;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or UnauthorizedAccessException)
        {
            // No audio service (some servers and CI runners): the trigger stays inactive.
            _available = false;
            ReleaseMeters();
        }
        finally
        {
            Monitor.Exit(_lock);
        }
    }

    private void LoadMeters()
    {
        ReleaseMeters();
        _enumerator ??= (IMMDeviceEnumerator)new MMDeviceEnumerator();
        Marshal.ThrowExceptionForHR(_enumerator.EnumAudioEndpoints(DataFlow.Render, DeviceStateActive, out var devices));
        try
        {
            Marshal.ThrowExceptionForHR(devices.GetCount(out var count));
            var meters = new List<IAudioMeterInformation>();
            for (uint i = 0; i < count; i++)
            {
                if (devices.Item(i, out var device) != 0)
                {
                    continue;
                }

                try
                {
                    var iid = typeof(IAudioMeterInformation).GUID;
                    if (device.Activate(ref iid, ClsCtxAll, 0, out var meter) == 0 && meter is IAudioMeterInformation m)
                    {
                        meters.Add(m);
                    }
                }
                finally
                {
                    Marshal.ReleaseComObject(device);
                }
            }

            _meters = meters;
        }
        finally
        {
            Marshal.ReleaseComObject(devices);
        }
    }

    private void ReleaseMeters()
    {
        foreach (var meter in _meters)
        {
            Marshal.ReleaseComObject(meter);
        }

        _meters = [];
    }

    private enum DataFlow
    {
        Render = 0,
    }

    [ComImport]
    [Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumerator
    {
    }

    [ComImport]
    [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig]
        int EnumAudioEndpoints(DataFlow dataFlow, uint stateMask, out IMMDeviceCollection devices);
    }

    [ComImport]
    [Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceCollection
    {
        [PreserveSig]
        int GetCount(out uint count);

        [PreserveSig]
        int Item(uint index, out IMMDevice device);
    }

    [ComImport]
    [Guid("D666063F-1587-4E43-81F1-B948E807363F")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig]
        int Activate(ref Guid iid, uint clsCtx, nint activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
    }

    [ComImport]
    [Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioMeterInformation
    {
        [PreserveSig]
        int GetPeakValue(out float peak);
    }
}
