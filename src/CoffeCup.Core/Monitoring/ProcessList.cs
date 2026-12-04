using System.Diagnostics;

namespace CoffeCup.Core.Monitoring;

public static class ProcessList
{
    /// <summary>Distinct names of running processes (without ".exe").</summary>
    public static IReadOnlyCollection<string> RunningNames()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                try
                {
                    names.Add(p.ProcessName);
                }
                catch (InvalidOperationException)
                {
                    // Exited meanwhile.
                }
            }
        }

        return names;
    }
}
