using CoffeCup.Core.Commands;
using CoffeCup.Core.Web;

namespace CoffeCup.Core.Tests;

public sealed class CommandPipeTests
{
    private static string NewName() => "CoffeCup-test-" + Guid.NewGuid().ToString("N")[..12];

    [Fact]
    public async Task Request_reaches_the_running_copy()
    {
        var name = NewName();
        var received = new List<RemoteRequest>();
        var server = new CommandPipeServer(name, r =>
        {
            lock (received)
            {
                received.Add(r);
            }

            return Task.CompletedTask;
        });
        await using (server)
        {
            server.Start();
            Assert.Equal(CommandPipe.Ok, await CommandPipe.SendAsync(name, new RemoteRequest("timer", 90), TimeSpan.FromSeconds(10)));
            Assert.Equal(CommandPipe.Ok, await CommandPipe.SendAsync(name, new RemoteRequest("until", Until: new TimeSpan(7, 30, 0)), TimeSpan.FromSeconds(10)));
        }

        Assert.Equal(new[] { new RemoteRequest("timer", 90), new RemoteRequest("until", Until: new TimeSpan(7, 30, 0)) }, received);
    }

    [Fact]
    public async Task Handler_error_is_replied()
    {
        var name = NewName();
        var server = new CommandPipeServer(name, _ => throw new InvalidOperationException("busy"));
        await using (server)
        {
            server.Start();
            Assert.Equal("error: busy", await CommandPipe.SendAsync(name, new RemoteRequest("on"), TimeSpan.FromSeconds(10)));
        }
    }

    [Fact]
    public async Task No_running_copy_times_out()
    {
        await Assert.ThrowsAsync<TimeoutException>(() =>
            CommandPipe.SendAsync(NewName(), new RemoteRequest("on"), TimeSpan.FromMilliseconds(500)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("{\"action\":\"\"}")]
    [InlineData("[1,2]")]
    public void Bad_requests_are_rejected(string? line) => Assert.Null(CommandPipe.Decode(line));

    [Fact]
    public async Task Long_line_is_not_read_to_the_end()
    {
        using var stream = new MemoryStream(new byte[100_000]);
        Assert.Null(await CommandPipe.ReadLineAsync(stream, CancellationToken.None));
    }
}
