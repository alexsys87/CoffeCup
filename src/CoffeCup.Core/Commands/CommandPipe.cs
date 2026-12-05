using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using CoffeCup.Core.Web;

namespace CoffeCup.Core.Commands;

/// <summary>
/// Hands a command from a second launch (<c>CoffeCup.exe --timer 90</c>) to the running copy over a named pipe.
/// The pipe is open only to the current user (<see cref="PipeOptions.CurrentUserOnly"/>). One request line
/// (JSON of <see cref="RemoteRequest"/>) goes in, one reply line comes back: <c>ok</c> or <c>error: …</c>.
/// </summary>
public static class CommandPipe
{
    public const string Ok = "ok";

    private const int MaxLineLength = 4096;

    /// <summary>One pipe per user and Windows session, like the single-instance mutex.</summary>
    public static string DefaultName { get; } =
        $"CoffeCup-7C4E2A90-{Environment.UserName}-{CurrentSessionId()}";

    /// <summary>Sends <paramref name="request"/> and returns the reply (<see cref="Ok"/> or an error text).</summary>
    /// <exception cref="TimeoutException">No running copy answered in time.</exception>
    public static async Task<string> SendAsync(string pipeName, RemoteRequest request, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(timeout);
        try
        {
            await using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

            // Retries while no server instance exists yet (the running copy is still starting).
            await client.ConnectAsync(cts.Token).ConfigureAwait(false);
            using var reader = new StreamReader(client, Encoding.UTF8, false, 1024, leaveOpen: true);
            await using var writer = new StreamWriter(client, new UTF8Encoding(false), 1024, leaveOpen: true) { AutoFlush = true };
            await writer.WriteLineAsync(JsonSerializer.Serialize(request, WebServer.Json).AsMemory(), cts.Token).ConfigureAwait(false);
            return await reader.ReadLineAsync(cts.Token).ConfigureAwait(false) ?? "error: no reply";
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"No answer on pipe \"{pipeName}\" within {timeout.TotalSeconds:0} s.");
        }
    }

    /// <summary>Reads one request line, or null when it is too long, empty or not a request.</summary>
    internal static RemoteRequest? Decode(string? line)
    {
        if (string.IsNullOrWhiteSpace(line) || line.Length > MaxLineLength)
        {
            return null;
        }

        try
        {
            var request = JsonSerializer.Deserialize<RemoteRequest>(line, WebServer.Json);
            return request is { Action.Length: > 0 } ? request : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    internal static async Task<string?> ReadLineAsync(Stream stream, CancellationToken cancellationToken)
    {
        // Byte by byte: the request is short, and a client never gets to send an unbounded line.
        var bytes = new List<byte>(128);
        var one = new byte[1];
        while (bytes.Count <= MaxLineLength)
        {
            if (await stream.ReadAsync(one, cancellationToken).ConfigureAwait(false) == 0)
            {
                return bytes.Count > 0 ? Encoding.UTF8.GetString(bytes.ToArray()) : null;
            }

            if (one[0] == (byte)'\n')
            {
                return Encoding.UTF8.GetString(bytes.ToArray()).TrimEnd('\r');
            }

            bytes.Add(one[0]);
        }

        return null;
    }

    private static int CurrentSessionId()
    {
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        return process.SessionId;
    }
}

/// <summary>The running copy's end of <see cref="CommandPipe"/>: serves one client at a time until disposed.</summary>
public sealed class CommandPipeServer : IAsyncDisposable
{
    private static readonly TimeSpan ClientTimeout = TimeSpan.FromSeconds(10);

    private readonly string _pipeName;
    private readonly Func<RemoteRequest, Task> _handler;
    private readonly CancellationTokenSource _stop = new();
    private Task? _loop;

    /// <param name="pipeName">Usually <see cref="CommandPipe.DefaultName"/>.</param>
    /// <param name="handler">Executes a request; an exception becomes the "error" reply.</param>
    public CommandPipeServer(string pipeName, Func<RemoteRequest, Task> handler)
    {
        _pipeName = pipeName;
        _handler = handler;
    }

    /// <summary>Raised (on a pool thread) when the pipe cannot be created, e.g. another program holds the name.</summary>
    public event EventHandler<Exception>? Failed;

    public void Start() => _loop ??= Task.Run(LoopAsync);

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        if (_loop != null)
        {
            try
            {
                await _loop.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }

        _stop.Dispose();
    }

    private async Task LoopAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            NamedPipeServerStream server;
            try
            {
                server = new NamedPipeServerStream(
                    _pipeName,
                    PipeDirection.InOut,
                    NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Failed?.Invoke(this, ex);
                return;
            }

            await using (server.ConfigureAwait(false))
            {
                try
                {
                    await server.WaitForConnectionAsync(_stop.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (IOException)
                {
                    continue;
                }

                await ServeAsync(server).ConfigureAwait(false);
            }
        }
    }

    private async Task ServeAsync(NamedPipeServerStream server)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        cts.CancelAfter(ClientTimeout);
        try
        {
            var request = CommandPipe.Decode(await CommandPipe.ReadLineAsync(server, cts.Token).ConfigureAwait(false));
            string reply;
            if (request is null)
            {
                reply = "error: bad request";
            }
            else
            {
                try
                {
                    await _handler(request).ConfigureAwait(false);
                    reply = CommandPipe.Ok;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    reply = "error: " + ex.Message.ReplaceLineEndings(" ");
                }
            }

            var bytes = Encoding.UTF8.GetBytes(reply + "\n");
            await server.WriteAsync(bytes, cts.Token).ConfigureAwait(false);
            await server.FlushAsync(cts.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
        {
            // The client went away or was too slow: serve the next one.
        }
    }
}
