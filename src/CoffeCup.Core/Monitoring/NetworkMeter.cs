using System.Net.NetworkInformation;

namespace CoffeCup.Core.Monitoring;

/// <summary>Traffic of all active physical adapters, bytes per second between two calls of <see cref="Sample"/>.</summary>
public sealed class NetworkMeter
{
    private long _lastBytes = -1;
    private long _lastTimestamp;

    /// <summary>Received + sent bytes per second since the previous call; null on the first call.</summary>
    public double? Sample()
    {
        var bytes = ReadTotalBytes();
        var timestamp = System.Diagnostics.Stopwatch.GetTimestamp();
        double? rate = null;
        if (_lastBytes >= 0 && bytes >= _lastBytes)
        {
            var seconds = (timestamp - _lastTimestamp) / (double)System.Diagnostics.Stopwatch.Frequency;
            if (seconds > 0)
            {
                rate = (bytes - _lastBytes) / seconds;
            }
        }

        _lastBytes = bytes;
        _lastTimestamp = timestamp;
        return rate;
    }

    private static long ReadTotalBytes()
    {
        long total = 0;
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up
                    || nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                {
                    continue;
                }

                try
                {
                    var stats = nic.GetIPStatistics();
                    total += stats.BytesReceived + stats.BytesSent;
                }
                catch (NetworkInformationException)
                {
                }
                catch (PlatformNotSupportedException)
                {
                }
            }
        }
        catch (NetworkInformationException)
        {
        }

        return total;
    }
}
