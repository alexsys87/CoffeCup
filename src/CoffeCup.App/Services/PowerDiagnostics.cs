using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using CoffeCup.Core.Diagnostics;

namespace CoffeCup.App.Services;

public enum PowerCheckStatus
{
    Done,

    /// <summary>The user said no to the administrator prompt.</summary>
    Cancelled,

    Failed,
}

public sealed record PowerCheckResult(PowerCheckStatus Status, IReadOnlyList<PowerRequestEntry> Requests, string Output);

/// <summary>
/// "Who else keeps the computer awake": runs <c>powercfg /requests</c>, which Windows allows only to
/// administrators, so it asks for elevation each time. The output goes through a temporary file in UTF-8.
/// </summary>
public static class PowerDiagnostics
{
    private const int ErrorCancelled = 1223;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    public static async Task<PowerCheckResult> CheckAsync()
    {
        var file = Path.Combine(Path.GetTempPath(), $"CoffeCup-requests-{Guid.NewGuid():N}.txt");
        try
        {
            var start = new ProcessStartInfo("cmd.exe", $"/d /c chcp 65001 >nul & powercfg /requests > \"{file}\" 2>&1")
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
            };
            using (var process = Process.Start(start))
            {
                if (process is null)
                {
                    return new PowerCheckResult(PowerCheckStatus.Failed, [], string.Empty);
                }

                using var cts = new CancellationTokenSource(Timeout);
                await process.WaitForExitAsync(cts.Token);
            }

            var output = File.Exists(file) ? await File.ReadAllTextAsync(file, Encoding.UTF8) : string.Empty;
            var requests = PowerRequests.Parse(output);
            return new PowerCheckResult(output.Length > 0 ? PowerCheckStatus.Done : PowerCheckStatus.Failed, requests, output);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
        {
            return new PowerCheckResult(PowerCheckStatus.Cancelled, [], string.Empty);
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            return new PowerCheckResult(PowerCheckStatus.Failed, [], ex.Message);
        }
        finally
        {
            try
            {
                File.Delete(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }
}
