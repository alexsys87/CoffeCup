using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using CoffeCup.Core.Awake;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CoffeCup.Core.Web;

/// <summary>State shown by the web page and returned by <c>GET /api/status</c>.</summary>
public sealed record RemoteStatus(
    bool Awake,
    bool KeepDisplay,
    string Mode,
    DateTimeOffset? TimerUntil,
    double? TimerRemainingSeconds,
    IReadOnlyList<string> Reasons,
    string? Process,
    string PowerBlock,
    double? CpuPercent,
    double? GpuPercent,
    double? NetworkKBps,
    string Language,
    string Version,
    string Machine);

/// <summary>A command from the web page or a script.</summary>
/// <param name="Action">on, off, toggle, timer, extend, until, monitor-off, black-screen; "show" from the command line only.</param>
public sealed record RemoteRequest(string Action, int? Minutes = null, TimeSpan? Until = null);

/// <summary>The application side of the web interface. Implementations marshal to their own thread.</summary>
public interface IAwakeRemote
{
    RemoteStatus GetStatus();

    Task ExecuteAsync(RemoteRequest request);
}

public sealed class WebServerOptions
{
    public int Port { get; init; } = 8765;

    /// <summary>Listen on all network interfaces (other devices); otherwise only on this computer.</summary>
    public bool AllowLan { get; init; }

    /// <summary>Optional PIN required by the API (header <c>X-Pin</c> or query <c>pin</c>).</summary>
    public string? Pin { get; init; }
}

/// <summary>
/// Embedded Kestrel server: a single-page UI at <c>/</c> and a small JSON API for scripts:
/// <c>GET /api/status</c>, <c>POST /api/on</c>, <c>/api/off</c>, <c>/api/timer?minutes=N</c>,
/// <c>/api/extend?minutes=N</c>, <c>/api/until?time=HH:mm</c>, <c>/api/toggle</c>, <c>/api/monitor-off</c>,
/// <c>/api/black-screen</c>.
/// </summary>
public sealed class WebServer : IAsyncDisposable
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    private readonly IAwakeRemote _remote;
    private WebApplication? _app;
    private WebServerOptions _options = new();

    public WebServer(IAwakeRemote remote) => _remote = remote;

    public bool IsRunning => _app != null;

    /// <summary>Actual port (useful when started with port 0).</summary>
    public int Port { get; private set; }

    public async Task StartAsync(WebServerOptions options, CancellationToken ct = default)
    {
        await StopAsync().ConfigureAwait(false);
        _options = options;
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            Args = [],
            ContentRootPath = AppContext.BaseDirectory,
            EnvironmentName = "Production",
        });
        builder.Logging.ClearProviders();
        // Embedded server: its lifetime is controlled by the app, not by console signals.
        builder.Services.AddSingleton<IHostLifetime, EmbeddedLifetime>();
        builder.WebHost.UseKestrel(k =>
        {
            k.AddServerHeader = false;
            if (options.AllowLan)
            {
                k.ListenAnyIP(options.Port);
            }
            else if (options.Port == 0)
            {
                // Dynamic ports (tests) cannot be used with ListenLocalhost.
                k.Listen(IPAddress.Loopback, 0);
            }
            else
            {
                // Both 127.0.0.1 and ::1: "localhost" resolves to ::1 first, and on Windows a refused
                // connection to ::1 takes about two seconds before the client falls back to IPv4.
                k.ListenLocalhost(options.Port);
            }
        });

        var app = builder.Build();
        app.Run(HandleAsync);
        await app.StartAsync(ct).ConfigureAwait(false);
        _app = app;

        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()?.Addresses.FirstOrDefault();
        Port = address != null && Uri.TryCreate(address.Replace("[::]", "localhost", StringComparison.Ordinal), UriKind.Absolute, out var uri)
            ? uri.Port
            : options.Port;
    }

    public async Task StopAsync()
    {
        var app = Interlocked.Exchange(ref _app, null);
        if (app is null)
        {
            return;
        }

        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            await app.StopAsync(cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            await app.DisposeAsync().ConfigureAwait(false);
        }
    }

    public ValueTask DisposeAsync() => new(StopAsync());

    private async Task HandleAsync(HttpContext ctx)
    {
        var request = ctx.Request;
        var path = request.Path.Value?.TrimEnd('/') ?? string.Empty;
        ctx.Response.Headers.CacheControl = "no-store";
        ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";

        if (path.Length == 0 || path == "/index.html")
        {
            if (!HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method))
            {
                ctx.Response.StatusCode = StatusCodes.Status405MethodNotAllowed;
                return;
            }

            ctx.Response.ContentType = "text/html; charset=utf-8";
            await ctx.Response.WriteAsync(WebPage.Html).ConfigureAwait(false);
            return;
        }

        if (!path.StartsWith("/api/", StringComparison.Ordinal))
        {
            await WriteJson(ctx, StatusCodes.Status404NotFound, new { error = "not found" }).ConfigureAwait(false);
            return;
        }

        if (!string.IsNullOrEmpty(_options.Pin) && !PinMatches(request))
        {
            await WriteJson(ctx, StatusCodes.Status401Unauthorized, new { error = "pin required" }).ConfigureAwait(false);
            return;
        }

        var action = path["/api/".Length..];
        if (action == "status")
        {
            if (!HttpMethods.IsGet(request.Method))
            {
                await WriteJson(ctx, StatusCodes.Status405MethodNotAllowed, new { error = "use GET" }).ConfigureAwait(false);
                return;
            }

            await WriteJson(ctx, StatusCodes.Status200OK, _remote.GetStatus()).ConfigureAwait(false);
            return;
        }

        if (!HttpMethods.IsPost(request.Method))
        {
            await WriteJson(ctx, StatusCodes.Status405MethodNotAllowed, new { error = "use POST" }).ConfigureAwait(false);
            return;
        }

        // A browser sends Origin with every cross-site POST; scripts do not. Refuse other sites' pages.
        if (request.Headers.Origin is { Count: > 0 } origin
            && !(Uri.TryCreate(origin.ToString(), UriKind.Absolute, out var o) && string.Equals(o.Authority, request.Host.Value, StringComparison.OrdinalIgnoreCase)))
        {
            await WriteJson(ctx, StatusCodes.Status403Forbidden, new { error = "cross-site request" }).ConfigureAwait(false);
            return;
        }

        if (ParseCommand(action, request.Query) is not { } command)
        {
            await WriteJson(ctx, StatusCodes.Status400BadRequest, new { error = "unknown action or bad arguments" }).ConfigureAwait(false);
            return;
        }

        await _remote.ExecuteAsync(command).ConfigureAwait(false);
        await WriteJson(ctx, StatusCodes.Status200OK, _remote.GetStatus()).ConfigureAwait(false);
    }

    internal static RemoteRequest? ParseCommand(string action, IQueryCollection query)
    {
        int? Minutes() => int.TryParse(query["minutes"], out var m) && m is > 0 and <= 7 * 24 * 60 ? m : null;

        switch (action)
        {
            case "on":
            case "off":
            case "toggle":
            case "monitor-off":
            case "black-screen":
                return new RemoteRequest(action);
            case "timer":
            case "extend":
                return Minutes() is { } minutes ? new RemoteRequest(action, minutes) : null;
            case "until":
                return TimeText.TryParse(query["time"], out var time) ? new RemoteRequest(action, Until: time) : null;
            default:
                return null;
        }
    }

    private bool PinMatches(HttpRequest request)
    {
        var given = request.Headers["X-Pin"].ToString();
        if (given.Length == 0)
        {
            given = request.Query["pin"].ToString();
        }

        var a = Encoding.UTF8.GetBytes(given);
        var b = Encoding.UTF8.GetBytes(_options.Pin ?? string.Empty);
        return CryptographicOperations.FixedTimeEquals(a, b);
    }

    private static Task WriteJson<T>(HttpContext ctx, int status, T value)
    {
        ctx.Response.StatusCode = status;
        ctx.Response.ContentType = "application/json; charset=utf-8";
        return ctx.Response.WriteAsync(JsonSerializer.Serialize(value, Json));
    }

    private sealed class EmbeddedLifetime : IHostLifetime
    {
        public Task WaitForStartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
