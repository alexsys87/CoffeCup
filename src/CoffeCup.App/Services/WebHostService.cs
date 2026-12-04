using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using CoffeCup.App.Localization;
using CoffeCup.App.ViewModels;
using CoffeCup.Core.Web;

namespace CoffeCup.App.Services;

/// <summary>Starts and stops the embedded web server according to <see cref="WebSettings"/>.</summary>
public sealed class WebHostService : LocalizedViewModel, IAsyncDisposable, IDisposable
{
    private readonly SettingsService _settings;
    private readonly WebServer _server;
    private string? _error;

    public WebHostService(SettingsService settings, AwakeService awake)
    {
        _settings = settings;
        _server = new WebServer(awake);
    }

    public bool IsRunning => _server.IsRunning;

    public string StatusText => _error != null
        ? Loc.Format("Web_StatusError", _error)
        : Loc.Get(IsRunning ? (_settings.Settings.Web.AllowLan ? "Web_StatusLan" : "Web_StatusLocal") : "Web_StatusOff");

    /// <summary>Addresses to open the page with: this computer first, then the LAN addresses.</summary>
    public IReadOnlyList<string> Urls
    {
        get
        {
            if (!IsRunning)
            {
                return [];
            }

            var port = _server.Port;
            var urls = new List<string> { $"http://localhost:{port}/" };
            if (_settings.Settings.Web.AllowLan)
            {
                urls.AddRange(LanAddresses().Select(a => $"http://{a}:{port}/"));
            }

            return urls;
        }
    }

    public string FirstUrl => Urls is [var first, ..] ? first : string.Empty;

    /// <summary>Applies the current settings (start, restart with other options, or stop).</summary>
    public async Task ApplyAsync()
    {
        var web = _settings.Settings.Web;
        _error = null;
        try
        {
            await _server.StopAsync();
            if (web.Enabled)
            {
                await _server.StartAsync(new WebServerOptions
                {
                    Port = web.Port,
                    AllowLan = web.AllowLan,
                    Pin = string.IsNullOrWhiteSpace(web.Pin) ? null : web.Pin.Trim(),
                });
            }
        }
        catch (Exception ex) when (ex is IOException or SocketException or InvalidOperationException or UnauthorizedAccessException)
        {
            _error = ex is IOException { InnerException: SocketException { SocketErrorCode: SocketError.AddressAlreadyInUse } } or SocketException { SocketErrorCode: SocketError.AddressAlreadyInUse }
                ? Loc.Format("Web_PortInUse", web.Port)
                : ex.Message;
        }

        OnPropertyChanged(string.Empty);
    }

    public ValueTask DisposeAsync() => _server.DisposeAsync();

    /// <summary>The DI container disposes synchronously at exit; the server is normally stopped by then.</summary>
    public void Dispose() => _server.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(3));

    private static IEnumerable<IPAddress> LanAddresses()
    {
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
            {
                continue;
            }

            foreach (var a in nic.GetIPProperties().UnicastAddresses)
            {
                if (a.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a.Address)
                    && !a.Address.ToString().StartsWith("169.254.", StringComparison.Ordinal))
                {
                    yield return a.Address;
                }
            }
        }
    }
}
