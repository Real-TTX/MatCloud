using System.Buffers;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text.Json;
using MatCloud.Contract;
using MatCloud.Contract.Bridge;
using MatCloud.Core.Bridging;
using MatCloud.Core.Data;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace MatCloud.Tests;

/// <summary>
/// MatCloud on real sockets with the bridge domain <c>bridge.test</c> and the accounts anna (administrator) and bert. A bridged host is reached with the Host
/// header, as behind a reverse proxy that keeps it.
/// </summary>
internal sealed class BridgeCloud : IAsyncDisposable
{
    public const string Domain = "bridge.test";

    /// <summary>MatCloud's own address: without one there are no bridges.</summary>
    public const string Own = "https://cloud.test";

    private readonly WebApplicationFactory<Program> _root;

    private BridgeCloud(TestDatabase test, WebApplicationFactory<Program> root, WebApplicationFactory<Program> app)
    {
        Test = test;
        _root = root;
        App = app;
        using var client = app.CreateClient();
        Address = client.BaseAddress!;
        Visitor = NewVisitor();
    }

    public TestDatabase Test { get; }

    public WebApplicationFactory<Program> App { get; }

    public Uri Address { get; }

    /// <summary>A visitor: no cookies, no redirects, no decompression.</summary>
    public HttpClient Visitor { get; }

    public BridgeRegistry Registry => App.Services.GetRequiredService<BridgeRegistry>();

    public User Anna { get; private set; } = null!;

    public User Bert { get; private set; } = null!;

    public static async Task<BridgeCloud> StartAsync(BridgeSettings? settings = null, IDictionary<string, string?>? variables = null,
        Action<Microsoft.AspNetCore.Server.Kestrel.Core.KestrelServerOptions>? kestrel = null)
    {
        var test = await TestDatabase.CreateAsync();
        var anna = await test.AddUserAsync("anna", admin: true, password: "anna-password");
        var bert = await test.AddUserAsync("bert", password: "bert-password");
        var root = TestApp.Create(test, settings: variables);
        var app = root.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddSingleton(settings ?? new BridgeSettings(Domain, Own))));
        app.UseKestrel(k =>
        {
            k.Listen(IPAddress.Loopback, 0);
            kestrel?.Invoke(k);
        });
        app.StartServer();
        return new BridgeCloud(test, root, app) { Anna = anna, Bert = bert };
    }

    public HttpClient NewVisitor()
        => new(new SocketsHttpHandler { UseCookies = false, AllowAutoRedirect = false, UseProxy = false, Expect100ContinueTimeout = TimeSpan.FromSeconds(20) })
        {
            BaseAddress = Address,
            Timeout = TimeSpan.FromSeconds(60),
        };

    public async Task<BridgeDevice> DeviceAsync(string device = "NAS", string app = CloudApps.MatDriveServer, string user = "anna")
    {
        var (client, login) = await TestApp.DeviceAsync(App, app, device, user, user + "-password");
        return new BridgeDevice(this, client, login);
    }

    /// <summary>A request of a visitor for the bridge <paramref name="name"/>.</summary>
    public static HttpRequestMessage To(string name, string path = "/", HttpMethod? method = null, HttpContent? content = null)
    {
        var request = new HttpRequestMessage(method ?? HttpMethod.Get, path) { Content = content };
        request.Headers.Host = $"{name}.{Domain}";
        return request;
    }

    public Task<HttpResponseMessage> GetAsync(string name, string path = "/") => Visitor.SendAsync(To(name, path), HttpCompletionOption.ResponseHeadersRead);

    public async ValueTask DisposeAsync()
    {
        Visitor.Dispose();
        await App.DisposeAsync();
        await _root.DisposeAsync();
        await Test.DisposeAsync();
    }

    public static async Task UntilAsync(Func<bool> condition, string what)
    {
        for (var i = 0; !condition(); i++)
        {
            Assert.True(i < 1000, "Not in time: " + what);
            await Task.Delay(10);
        }
    }
}

/// <summary>A device of an app on a server with its token.</summary>
internal sealed class BridgeDevice(BridgeCloud cloud, HttpClient client, DeviceLoginResponse login)
{
    public HttpClient Client => client;

    public string Token => login.Token;

    public async Task<(HttpStatusCode Code, BridgeStatus? Status, string? Field)> TakeAsync(string? name)
    {
        using var answer = await client.PutAsJsonAsync(BridgeContract.Bridge, new BridgeRequest(name), CloudContract.Json);
        if (answer.IsSuccessStatusCode)
        {
            return (answer.StatusCode, await answer.Content.ReadFromJsonAsync<BridgeStatus>(CloudContract.Json), null);
        }

        using var error = JsonDocument.Parse(await answer.Content.ReadAsStringAsync());
        return (answer.StatusCode, null, error.RootElement.TryGetProperty("field", out var field) ? field.GetString() : null);
    }

    public async Task<BridgeStatus> StatusAsync() => (await client.GetFromJsonAsync<BridgeStatus>(BridgeContract.Bridge, CloudContract.Json))!;

    /// <summary>A WebSocket of this device; the status when it is refused.</summary>
    public async Task<(ClientWebSocket? Socket, HttpStatusCode Refused)> OpenAsync(string path)
    {
        var socket = new ClientWebSocket();
        socket.Options.SetRequestHeader("Authorization", "Bearer " + Token);
        socket.Options.CollectHttpResponseDetails = true;
        try
        {
            await socket.ConnectAsync(new UriBuilder(new Uri(cloud.Address, path)) { Scheme = "ws" }.Uri, CancellationToken.None);
            return (socket, default);
        }
        catch (WebSocketException)
        {
            var status = socket.HttpStatusCode;
            socket.Dispose();
            return (null, status);
        }
    }

    /// <summary>Takes the name and connects the tunnel to an app at home.</summary>
    public async Task<TunnelClient> ConnectAsync(string name, int port)
    {
        Assert.Equal(HttpStatusCode.OK, (await TakeAsync(name)).Code);
        return await ReconnectAsync(name, port);
    }

    public async Task<TunnelClient> ReconnectAsync(string name, int port)
    {
        name = BridgeContract.NormalizeName(name);
        var before = cloud.Registry.Find(name);
        var (socket, refused) = await OpenAsync(BridgeContract.Tunnel);
        Assert.True(socket is not null, "refused: " + refused);
        await BridgeCloud.UntilAsync(() => cloud.Registry.Find(name) is { } now && now != before, "the tunnel is there");
        return new TunnelClient(this, socket, port);
    }
}

/// <summary>
/// The app's side of the tunnel as docs/BRIDGE.md of MatDesign says it, written for the tests: answers pings, picks every stream up and joins it to a TCP
/// connection to its own server; a close frame is the end of one direction, 1011 says that its server cannot be reached.
/// </summary>
internal sealed class TunnelClient : IAsyncDisposable
{
    private readonly BridgeDevice _device;
    private readonly ClientWebSocket _control;
    private readonly int _port;
    private readonly ConcurrentDictionary<Task, bool> _streams = new();

    public TunnelClient(BridgeDevice device, ClientWebSocket control, int port)
    {
        _device = device;
        _control = control;
        _port = port;
        Ended = RunAsync();
    }

    /// <summary>The control connection is over; the status of its close frame.</summary>
    public Task<WebSocketCloseStatus?> Ended { get; }

    /// <summary>What to do with an "open" instead of picking it up.</summary>
    public Func<string, Task>? OnOpen { get; set; }

    public bool AnswersPings { get; set; } = true;

    public int Pings;

    public int Opened;

    private async Task<WebSocketCloseStatus?> RunAsync()
    {
        var buffer = new byte[4096];
        try
        {
            while (true)
            {
                var received = await _control.ReceiveAsync(buffer.AsMemory(), CancellationToken.None);
                if (received.MessageType == WebSocketMessageType.Close)
                {
                    var status = _control.CloseStatus;
                    await _control.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None);
                    return status;
                }

                Assert.True(received.EndOfMessage);
                using var message = JsonDocument.Parse(buffer.AsMemory(0, received.Count));
                switch (message.RootElement.GetProperty("type").GetString())
                {
                    case "ping":
                        Interlocked.Increment(ref Pings);
                        if (AnswersPings)
                        {
                            await SendAsync("{\"type\":\"pong\"}");
                        }

                        break;
                    case "open":
                        var id = message.RootElement.GetProperty("id").GetString()!;
                        Interlocked.Increment(ref Opened);
                        var stream = Task.Run(() => OnOpen is { } instead ? instead(id) : PickUpAsync(id));
                        _streams[stream] = true;
                        break;
                }
            }
        }
        catch (Exception exception) when (exception is WebSocketException or OperationCanceledException or ObjectDisposedException)
        {
            return null;
        }
    }

    public Task SendAsync(string text) => _control.SendAsync(System.Text.Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, true, CancellationToken.None);

    /// <summary>The network of the app is gone: no close frame.</summary>
    public void Cut() => _control.Abort();

    public async Task PickUpAsync(string id)
    {
        var (socket, _) = await _device.OpenAsync(BridgeContract.Stream(id));
        if (socket is null)
        {
            return;
        }

        using (socket)
        using (var tcp = new TcpClient { NoDelay = true })
        {
            try
            {
                await tcp.ConnectAsync(IPAddress.Loopback, _port);
            }
            catch (SocketException)
            {
                await socket.CloseOutputAsync(WebSocketCloseStatus.InternalServerError, null, CancellationToken.None);
                return;
            }

            try
            {
                await Task.WhenAll(DownAsync(socket, tcp), UpAsync(tcp, socket));
            }
            catch (Exception exception) when (exception is WebSocketException or IOException or SocketException or ObjectDisposedException or OperationCanceledException)
            {
                // one side is gone: both end
            }
        }

        static async Task DownAsync(ClientWebSocket from, TcpClient to)
        {
            var buffer = new byte[16 * 1024];
            try
            {
                while (true)
                {
                    var received = await from.ReceiveAsync(buffer.AsMemory(), CancellationToken.None);
                    if (received.MessageType == WebSocketMessageType.Close)
                    {
                        to.Client.Shutdown(SocketShutdown.Send);
                        return;
                    }

                    await to.GetStream().WriteAsync(buffer.AsMemory(0, received.Count));
                }
            }
            catch
            {
                to.Client.Close(0);
                throw;
            }
        }

        static async Task UpAsync(TcpClient from, ClientWebSocket to)
        {
            var buffer = new byte[16 * 1024];
            try
            {
                int count;
                while ((count = await from.GetStream().ReadAsync(buffer)) > 0)
                {
                    await to.SendAsync(buffer.AsMemory(0, count), WebSocketMessageType.Binary, true, CancellationToken.None);
                }

                await to.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None);
            }
            catch
            {
                to.Abort();
                throw;
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        _control.Abort();
        await Ended;
        _control.Dispose();
    }
}

/// <summary>A small web app at home on a socket of its own.</summary>
internal sealed class HomeApp : IAsyncDisposable
{
    private readonly WebApplication _app;

    private HomeApp(WebApplication app) => _app = app;

    public int Port { get; private set; }

    public int Aborted;

    public int Slow;

    /// <summary>Lets the answer of <c>/events</c> go on.</summary>
    public TaskCompletionSource Next { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public static async Task<HomeApp> StartAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(k => k.Listen(IPAddress.Loopback, 0));
        var app = builder.Build();
        var home = new HomeApp(app);
        app.UseWebSockets();
        app.MapGet("/", () => "zu Hause");
        app.MapGet("/headers", (HttpContext http) => http.Request.Headers.ToDictionary(h => h.Key.ToLowerInvariant(), h => h.Value.ToString()));
        app.MapGet("/cookies", (HttpContext http) =>
        {
            http.Response.Headers.Append("Set-Cookie", "a=1; Domain=bridge.test; Path=/; HttpOnly");
            http.Response.Headers.Append("Set-Cookie", "domain=2; path=/x; domain=.bridge.test");
            http.Response.Headers.Append("Set-Cookie", "c=3; Secure");
            http.Response.Headers.ContentSecurityPolicy = "default-src 'self'";
            http.Response.Headers.Server = "home";
            return "ok";
        });
        app.MapPost("/hash", async (HttpContext http) =>
        {
            http.Features.Get<IHttpMaxRequestBodySizeFeature>()!.MaxRequestBodySize = null;
            return Convert.ToHexStringLower(await SHA256.HashDataAsync(http.Request.Body, http.RequestAborted));
        });
        app.MapPost("/patient", async (HttpContext http) =>
        {
            http.Features.Get<Microsoft.AspNetCore.Server.Kestrel.Core.Features.IHttpMinRequestBodyDataRateFeature>()!.MinDataRate = null;
            Interlocked.Increment(ref home.Slow);
            await http.Request.Body.CopyToAsync(Stream.Null, http.RequestAborted);
        });
        app.MapGet("/bytes/{size:int}", (int size) => Results.Bytes(Bytes(size), enableRangeProcessing: true));
        app.MapMethods("/head", ["HEAD"], (HttpContext http) =>
        {
            http.Response.ContentLength = 12345;
            http.Response.Headers["X-Home"] = "yes";
        });
        app.MapPost("/refuse", (HttpContext http) =>
        {
            http.Response.StatusCode = 413;
            http.Response.Headers.Connection = "close";
        });
        app.MapGet("/endless", async (HttpContext http) =>
        {
            Interlocked.Increment(ref home.Slow);
            var block = new byte[16 * 1024];
            try
            {
                while (true)
                {
                    await http.Response.Body.WriteAsync(block, http.RequestAborted);
                    await http.Response.Body.FlushAsync(http.RequestAborted);
                    await Task.Delay(5, http.RequestAborted);
                }
            }
            catch (OperationCanceledException)
            {
                Interlocked.Increment(ref home.Aborted);
            }
        });
        app.MapGet("/events", async (HttpContext http) =>
        {
            http.Response.ContentType = "text/event-stream";
            await http.Response.WriteAsync("data: eins\n\n");
            await http.Response.Body.FlushAsync();
            await home.Next.Task.WaitAsync(TimeSpan.FromSeconds(30));
            await http.Response.WriteAsync("data: zwei\n\n");
        });
        app.MapGet("/ws", async (HttpContext http) =>
        {
            using var socket = await http.WebSockets.AcceptWebSocketAsync(new WebSocketAcceptContext { SubProtocol = "echo" });
            var buffer = new byte[4096];
            while (true)
            {
                var received = await socket.ReceiveAsync(buffer.AsMemory(), http.RequestAborted);
                if (received.MessageType == WebSocketMessageType.Close)
                {
                    await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None);
                    return;
                }

                await socket.SendAsync(buffer.AsMemory(0, received.Count), received.MessageType, received.EndOfMessage, http.RequestAborted);
            }
        });
        app.MapFallback("{**path}", (HttpContext http) => $"zu Hause: {http.Request.Method} {http.Request.Path}{http.Request.QueryString}");
        await app.StartAsync();
        home.Port = new Uri(app.Urls.Single()).Port;
        return home;
    }

    public static byte[] Bytes(int size)
    {
        var bytes = new byte[size];
        new Random(size).NextBytes(bytes);
        return bytes;
    }

    public async ValueTask DisposeAsync()
    {
        using var now = new CancellationTokenSource(TimeSpan.FromSeconds(1));
        await _app.StopAsync(now.Token);
        await _app.DisposeAsync();
    }
}
