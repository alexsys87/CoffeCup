using System.Net;
using System.Net.Sockets;
using System.Net.Http.Json;
using System.Text.Json;
using CoffeCup.Core.Web;

namespace CoffeCup.Core.Tests;

public sealed class WebServerTests
{
    private static readonly string[] ExpectedActions = ["timer", "until", "on"];

    private static readonly string[] ExpectedNewActions = ["toggle", "black-screen"];

    private sealed class FakeRemote : IAwakeRemote
    {
        public List<RemoteRequest> Requests { get; } = [];

        public RemoteStatus GetStatus() => new(Requests.Count > 0, false, Requests.Count > 0 ? "on" : "off", null, null,
            Requests.Count > 0 ? ["manual"] : [], null, "none", 12.5, null, 3, "ru", "1.0.0", "PC");

        public Task ExecuteAsync(RemoteRequest request)
        {
            Requests.Add(request);
            return Task.CompletedTask;
        }
    }

    private static async Task<(WebServer Server, HttpClient Client, FakeRemote Remote)> StartAsync(string? pin = null)
    {
        var remote = new FakeRemote();
        var server = new WebServer(remote);
        await server.StartAsync(new WebServerOptions { Port = 0, Pin = pin });
        var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{server.Port}/") };
        return (server, client, remote);
    }

    [Fact]
    public async Task Page_and_status_are_served()
    {
        var (server, client, _) = await StartAsync();
        await using (server)
        {
            Assert.NotEqual(0, server.Port);
            var html = await client.GetStringAsync("/");
            Assert.Contains("<title>CoffeCup</title>", html, StringComparison.Ordinal);

            using var doc = JsonDocument.Parse(await client.GetStringAsync("/api/status"));
            Assert.False(doc.RootElement.GetProperty("awake").GetBoolean());
            Assert.Equal("ru", doc.RootElement.GetProperty("language").GetString());
            Assert.Equal(12.5, doc.RootElement.GetProperty("cpuPercent").GetDouble());
        }
    }

    [Fact]
    public async Task Commands_reach_the_application()
    {
        var (server, client, remote) = await StartAsync();
        await using (server)
        {
            Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/api/timer?minutes=90", null)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/api/until?time=07:30", null)).StatusCode);
            var after = await client.PostAsync("/api/on", null);
            var status = await after.Content.ReadFromJsonAsync<JsonElement>();

            Assert.True(status.GetProperty("awake").GetBoolean());
            Assert.Equal(ExpectedActions, remote.Requests.Select(r => r.Action));
            Assert.Equal(90, remote.Requests[0].Minutes);
            Assert.Equal(new TimeSpan(7, 30, 0), remote.Requests[1].Until);
        }
    }

    [Theory]
    [InlineData("/api/timer")]
    [InlineData("/api/timer?minutes=0")]
    [InlineData("/api/timer?minutes=abc")]
    [InlineData("/api/until?time=25:00")]
    [InlineData("/api/shutdown")]
    public async Task Bad_commands_are_rejected(string url)
    {
        var (server, client, remote) = await StartAsync();
        await using (server)
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync(url, null)).StatusCode);
            Assert.Empty(remote.Requests);
        }
    }

    [Fact]
    public async Task Commands_need_post()
    {
        var (server, client, remote) = await StartAsync();
        await using (server)
        {
            Assert.Equal(HttpStatusCode.MethodNotAllowed, (await client.GetAsync("/api/on")).StatusCode);
            Assert.Empty(remote.Requests);
        }
    }

    [Fact]
    public async Task Pin_is_required_when_set()
    {
        var (server, client, remote) = await StartAsync("4321");
        await using (server)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/status")).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync("/api/on?pin=1111", null)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/")).StatusCode);

            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/on");
            request.Headers.Add("X-Pin", "4321");
            Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(request)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/api/off?pin=4321", null)).StatusCode);
            Assert.Equal(2, remote.Requests.Count);
        }
    }

    [Fact]
    public async Task Cross_site_posts_are_refused()
    {
        var (server, client, remote) = await StartAsync();
        await using (server)
        {
            using var evil = new HttpRequestMessage(HttpMethod.Post, "/api/off");
            evil.Headers.Add("Origin", "https://evil.example");
            Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(evil)).StatusCode);

            using var own = new HttpRequestMessage(HttpMethod.Post, "/api/off");
            own.Headers.Add("Origin", client.BaseAddress!.GetLeftPart(UriPartial.Authority));
            Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(own)).StatusCode);
            Assert.Single(remote.Requests);
        }
    }

    [Fact]
    public async Task Local_mode_answers_on_ipv4_and_ipv6_loopback()
    {
        // "localhost" is tried as ::1 first; without an IPv6 listener Windows needs ~2 s to fall back to IPv4.
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();

        await using var server = new WebServer(new FakeRemote());
        await server.StartAsync(new WebServerOptions { Port = port });
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"http://127.0.0.1:{port}/api/status")).StatusCode);
        if (Socket.OSSupportsIPv6)
        {
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"http://[::1]:{port}/api/status")).StatusCode);
        }
    }

    [Fact]
    public async Task Toggle_and_black_screen_are_commands()
    {
        var (server, client, remote) = await StartAsync();
        await using (server)
        {
            Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/api/toggle", null)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/api/black-screen", null)).StatusCode);
            Assert.Equal(ExpectedNewActions, remote.Requests.Select(r => r.Action));
        }
    }

    [Fact]
    public async Task Server_can_be_restarted_with_other_options()
    {
        var (server, _, _) = await StartAsync();
        await using (server)
        {
            await server.StopAsync();
            Assert.False(server.IsRunning);
            await server.StartAsync(new WebServerOptions { Port = 0 });
            Assert.True(server.IsRunning);
        }
    }
}
