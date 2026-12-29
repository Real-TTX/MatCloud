using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using MatCloud.Contract;
using MatCloud.Contract.Bridge;
using MatCloud.Core.Bridging;
using MatCloud.Core.Business;
using MatCloud.Core.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatCloud.Tests;

/// <summary>The bridge without a database: names, hosts, headers.</summary>
public sealed class BridgeUnitTests
{
    [Theory]
    [InlineData("zuhause", true)]
    [InlineData("a-1", true)]
    [InlineData("123", true)]
    [InlineData("ab", false)]
    [InlineData("-abc", false)]
    [InlineData("abc-", false)]
    [InlineData("xn--abc", false)]
    [InlineData("ab--c", false)]
    [InlineData("abc--d", true)]
    [InlineData("Abc", false)]
    [InlineData("a.b", false)]
    [InlineData("a_b", false)]
    [InlineData("müller", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void ANameFollowsTheRules(string? name, bool valid) => Assert.Equal(valid, BridgeContract.IsValidName(name));

    [Fact]
    public void ANameIsAtMostFortyCharacters()
    {
        Assert.True(BridgeContract.IsValidName(new string('a', 40)));
        Assert.False(BridgeContract.IsValidName(new string('a', 41)));
        Assert.Equal("zuhause", BridgeContract.NormalizeName("  ZuHause "));
    }

    [Fact]
    public void AReservedNameAndTheOwnHostAreNoNames()
    {
        var settings = new BridgeSettings("example.org", "https://drive.example.org");
        Assert.NotNull(BridgeService.NameProblem("www", settings));
        Assert.NotNull(BridgeService.NameProblem("matcloud", settings));
        Assert.NotNull(BridgeService.NameProblem("drive", settings));
        Assert.Null(BridgeService.NameProblem("anna", settings));
        Assert.All(BridgeContract.ReservedNames, n => Assert.Equal(n, BridgeContract.NormalizeName(n)));
    }

    [Theory]
    [InlineData("anna.bridge.test", BridgeHost.Below, "anna")]
    [InlineData("ANNA.Bridge.Test.", BridgeHost.Below, "anna")]
    [InlineData("a.b.bridge.test", BridgeHost.Below, "a.b")]
    [InlineData(".bridge.test", BridgeHost.Below, "")]
    [InlineData("bridge.test", BridgeHost.Domain, "")]
    [InlineData("Bridge.test.", BridgeHost.Domain, "")]
    [InlineData("notbridge.test", BridgeHost.None, "")]
    [InlineData("bridge.test.evil.example", BridgeHost.None, "")]
    [InlineData("cloud.example", BridgeHost.None, "")]
    [InlineData("127.0.0.1", BridgeHost.None, "")]
    [InlineData("", BridgeHost.None, "")]
    [InlineData(null, BridgeHost.None, "")]
    public void AHostIsMatched(string? host, BridgeHost expected, string name)
    {
        Assert.Equal(expected, new BridgeSettings(" *.Bridge.TEST. ", "https://cloud.example").Match(host, out var found));
        Assert.Equal(name, found);
    }

    [Fact]
    public void TheOwnAddressIsNeverABridge()
    {
        var settings = new BridgeSettings("example.org", "https://cloud.example.org:8443/");
        Assert.Equal(BridgeHost.None, settings.Match("cloud.example.org", out _));
        Assert.Equal(BridgeHost.Below, settings.Match("other.example.org", out _));
        settings.SetOwnAddress("https://example.org");
        Assert.Equal(BridgeHost.None, settings.Match("example.org", out _));
        Assert.Equal(BridgeHost.None, settings.Match("cloud.example.org", out _));
    }

    [Fact]
    public void WithoutAnOwnAddressNoHostIsABridge()
    {
        var settings = new BridgeSettings("example.org", "cloud.example.org");
        Assert.True(settings.Enabled);
        Assert.False(settings.Ready);
        Assert.Equal(BridgeHost.None, settings.Match("cloud.example.org", out _));
        Assert.Equal(BridgeHost.None, settings.Match("example.org", out _));
        settings.SetOwnAddress("https://cloud.example.org");
        Assert.True(settings.Ready);
        Assert.Equal(BridgeHost.None, settings.Match("cloud.example.org", out _));
        Assert.Equal(BridgeHost.Below, settings.Match("anna.example.org", out _));
    }

    [Theory]
    [InlineData("203.0.113.7", "::ffff:203.0.113.7", true)]
    [InlineData("203.0.113.7", "203.0.113.8", false)]
    [InlineData("2001:db8:1:2::1", "2001:db8:1:2:ffff::9", true)]
    [InlineData("2001:db8:1:2::1", "2001:db8:1:3::1", false)]
    public void AVisitorIsAnAddressOrANetworkOfIPv6(string one, string other, bool same)
        => Assert.Equal(same, BridgeVisitors.VisitorOf(IPAddress.Parse(one)) == BridgeVisitors.VisitorOf(IPAddress.Parse(other)));

    [Theory]
    [InlineData(null, false, false)]
    [InlineData("  ", false, false)]
    [InlineData("bridge.test", true, false)]
    [InlineData("https://bridge.test", false, true)]
    [InlineData("bridge.test:8443", false, true)]
    [InlineData("10.0.0.1", false, true)]
    [InlineData("-x.test", false, true)]
    public void OnlyAHostNameSwitchesTheServiceOn(string? domain, bool enabled, bool invalid)
    {
        var settings = new BridgeSettings(domain);
        Assert.Equal(enabled, settings.Enabled);
        Assert.Equal(invalid, settings.InvalidDomain is not null);
        Assert.Equal(BridgeHost.None, new BridgeSettings(null).Match("anything", out _));
    }

    [Theory]
    [InlineData("bridge.example", "cloud.example", false)]
    [InlineData("bridge.cloud.example", "cloud.example", true)]
    [InlineData("example.org", "cloud.example.org", true)]
    [InlineData("b.example.co.uk", "c.other.co.uk", false)]
    [InlineData("b.example.co.uk", "c.example.co.uk", true)]
    [InlineData("bridge.example", "localhost", false)]
    [InlineData("bridge.example", "10.0.0.1", false)]
    public void ASharedDomainIsSeen(string domain, string own, bool shared) => Assert.Equal(shared, new BridgeSettings(domain).SharesDomainWith(own));

    [Theory]
    [InlineData("a=1; Domain=bridge.test; Path=/", "a=1; Path=/")]
    [InlineData("a=1;domain = .bridge.test ;Secure", "a=1;Secure")]
    [InlineData("domain=1; Path=/", "domain=1; Path=/")]
    [InlineData("a=domain=x; HttpOnly", "a=domain=x; HttpOnly")]
    [InlineData("a=1; Domain", "a=1")]
    public void ACookieLosesItsDomain(string cookie, string expected) => Assert.Equal(expected, BridgeTransformer.WithoutDomain(cookie));

    [Fact]
    public void TheMessagesAreWhatTheSpecSays()
    {
        Assert.Equal("{\"type\":\"ping\"}", JsonSerializer.Serialize(new BridgeMessage(BridgeMessage.Ping), CloudContract.Json));
        Assert.Equal("{\"type\":\"open\",\"id\":\"ab\"}", JsonSerializer.Serialize(new BridgeMessage(BridgeMessage.Open, "ab"), CloudContract.Json));
        Assert.Equal("/api/v1/bridge/tunnel/ab", BridgeContract.Stream("ab"));
        Assert.Equal(["matdrive", "matfile"], BridgeContract.Apps);
    }
}

/// <summary>These tests measure real seconds: beside all the others a small runner is too slow for them, so they run alone.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class BridgeClock
{
    public const string Name = "bridge clock";
}

/// <summary>The bridge end to end on real sockets: a visitor, MatCloud on Kestrel, the app's side of the tunnel, a web app behind it.</summary>
[Collection(BridgeClock.Name)]
public sealed class BridgeTunnelTests
{
    [DbFact]
    public async Task AVisitorReachesTheAppAtHomeAndNeverMatCloud()
    {
        await using var cloud = await BridgeCloud.StartAsync(variables: new Dictionary<string, string?> { ["MAT_FRAME_ANCESTORS"] = "https://os.example" });
        await using var home = await HomeApp.StartAsync();
        var nas = await cloud.DeviceAsync();
        await using var tunnel = await nas.ConnectAsync("Anna", home.Port);
        var status = await nas.StatusAsync();
        Assert.Equal(new BridgeStatus(true, "bridge.test", "anna", "https://anna.bridge.test", true), status);

        Assert.Equal("zu Hause", await (await cloud.GetAsync("anna")).Content.ReadAsStringAsync());
        Assert.Equal("zu Hause", await (await cloud.GetAsync("ANNA")).Content.ReadAsStringAsync());

        // MatCloud's own pages, files, API and tunnel do not exist there
        foreach (var path in new[] { "/Account/Login", "/health", "/api/v1/account", "/css/app.css", "/api/v1/bridge/tunnel?x=%2F1", "/_content/MatUi/js/matui.js" })
        {
            using var answer = await cloud.GetAsync("anna", path);
            Assert.Equal($"zu Hause: GET {path.Split('?')[0]}{(path.Contains('?') ? "?x=%2F1" : "")}", await answer.Content.ReadAsStringAsync());
            Assert.False(answer.Headers.Contains("X-Frame-Options"));
            Assert.False(answer.Headers.Contains("Content-Security-Policy"));
            Assert.False(answer.Headers.Contains("X-Content-Type-Options"));
            Assert.False(answer.Headers.Contains("Strict-Transport-Security"));
        }

        // the other way round: a bridge reached as itself is not left with a header of the visitor
        using (var sneaky = BridgeCloud.To("anna", "/Account/Login"))
        {
            sneaky.Headers.Add("X-Forwarded-Host", cloud.Address.Authority);
            Assert.StartsWith("zu Hause", await (await cloud.Visitor.SendAsync(sneaky)).Content.ReadAsStringAsync());
        }

        // behind a proxy that changes the Host and tells the public one
        using (var forwarded = new HttpRequestMessage(HttpMethod.Get, "/"))
        {
            forwarded.Headers.Add("X-Forwarded-Host", "anna.bridge.test");
            Assert.Equal("zu Hause", await (await cloud.Visitor.SendAsync(forwarded)).Content.ReadAsStringAsync());
        }

        // MatCloud itself is where it was, with its own headers
        using var own = await cloud.Visitor.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, own.StatusCode);
        Assert.Contains("frame-ancestors 'self' https://os.example", string.Join(' ', own.Headers.GetValues("Content-Security-Policy")));
    }

    [DbFact]
    public async Task TheHeadersComeFromMatCloudAndCookiesStayWithTheBridge()
    {
        await using var cloud = await BridgeCloud.StartAsync();
        await using var home = await HomeApp.StartAsync();
        var nas = await cloud.DeviceAsync();
        await using var tunnel = await nas.ConnectAsync("anna", home.Port);

        using var request = BridgeCloud.To("anna", "/headers");
        request.Headers.Add("X-Forwarded-For", ["6.6.6.6", "203.0.113.7"]);
        request.Headers.Add("X-Forwarded-Proto", "https");
        request.Headers.Add("X-Forwarded-Prefix", "/x");
        request.Headers.Add("X-Real-IP", "6.6.6.6");
        request.Headers.Add("Forwarded", "for=6.6.6.6");
        request.Headers.Add("X-Original-Host", "evil.example");
        request.Headers.Add("Authorization", "Basic YTpi");
        request.Headers.Add("Cookie", "a=1; b=2");
        request.Headers.Add("Accept-Encoding", "gzip");
        using var answer = await cloud.Visitor.SendAsync(request);
        var headers = JsonSerializer.Deserialize<Dictionary<string, string>>(await answer.Content.ReadAsStringAsync())!;
        Assert.Equal("anna.bridge.test", headers["host"]);
        Assert.Equal("anna.bridge.test", headers["x-forwarded-host"]);
        Assert.Equal("https", headers["x-forwarded-proto"]);
        Assert.Equal("203.0.113.7", headers["x-forwarded-for"]);
        Assert.Equal("Basic YTpi", headers["authorization"]);
        Assert.Equal("a=1; b=2", headers["cookie"]);
        Assert.Equal("gzip", headers["accept-encoding"]);
        Assert.DoesNotContain(headers.Keys, k => k is "x-real-ip" or "forwarded" or "x-forwarded-prefix" or "traceparent" || k.StartsWith("x-original"));

        using var cookies = await cloud.GetAsync("anna", "/cookies");
        Assert.Equal(["a=1; Path=/; HttpOnly", "domain=2; path=/x", "c=3; Secure"], cookies.Headers.GetValues("Set-Cookie"));
        Assert.Equal("default-src 'self'", cookies.Headers.GetValues("Content-Security-Policy").Single());
    }

    [DbFact]
    public async Task FiftyMegabytesGoUpAndDownUnchanged()
    {
        // more than MatCloud itself takes (32 MB)
        const int size = 50 * 1024 * 1024;
        await using var cloud = await BridgeCloud.StartAsync();
        await using var home = await HomeApp.StartAsync();
        var nas = await cloud.DeviceAsync();
        await using var tunnel = await nas.ConnectAsync("anna", home.Port);
        var bytes = HomeApp.Bytes(size);
        var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));

        using (var up = await cloud.Visitor.SendAsync(BridgeCloud.To("anna", "/hash", HttpMethod.Post, new ByteArrayContent(bytes))))
        {
            Assert.Equal(hash, await up.Content.ReadAsStringAsync());
        }

        // without a length, and with Expect: 100-continue
        using (var chunked = BridgeCloud.To("anna", "/hash", HttpMethod.Post, new StreamContent(new MemoryStream(bytes))))
        {
            chunked.Headers.TransferEncodingChunked = true;
            chunked.Headers.ExpectContinue = true;
            using var up = await cloud.Visitor.SendAsync(chunked);
            Assert.Equal(hash, await up.Content.ReadAsStringAsync());
        }

        using var down = await cloud.GetAsync("anna", "/bytes/" + size);
        Assert.Equal(size, down.Content.Headers.ContentLength);
        Assert.Equal(hash, Convert.ToHexStringLower(await SHA256.HashDataAsync(await down.Content.ReadAsStreamAsync())));
    }

    [DbFact]
    public async Task HeadRangesAndAnEarlyRefusalPass()
    {
        await using var cloud = await BridgeCloud.StartAsync();
        await using var home = await HomeApp.StartAsync();
        var nas = await cloud.DeviceAsync();
        await using var tunnel = await nas.ConnectAsync("anna", home.Port);

        using (var head = await cloud.Visitor.SendAsync(BridgeCloud.To("anna", "/head", HttpMethod.Head)))
        {
            Assert.Equal(12345, head.Content.Headers.ContentLength);
            Assert.Equal("yes", head.Headers.GetValues("X-Home").Single());
        }

        using (var range = BridgeCloud.To("anna", "/bytes/1000"))
        {
            range.Headers.Range = new(10, 19);
            using var part = await cloud.Visitor.SendAsync(range);
            Assert.Equal(HttpStatusCode.PartialContent, part.StatusCode);
            Assert.Equal("bytes 10-19/1000", part.Content.Headers.ContentRange!.ToString());
            Assert.Equal(HomeApp.Bytes(1000)[10..20], await part.Content.ReadAsByteArrayAsync());
        }

        // the app answers before the body is there: with Expect: 100-continue it is never sent
        using var refused = BridgeCloud.To("anna", "/refuse", HttpMethod.Post, new ByteArrayContent(new byte[1024 * 1024]));
        refused.Headers.ExpectContinue = true;
        using var answer = await cloud.Visitor.SendAsync(refused);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, answer.StatusCode);
        Assert.Equal("zu Hause", await (await cloud.GetAsync("anna")).Content.ReadAsStringAsync());
    }

    [DbFact]
    public async Task AWebSocketPasses()
    {
        await using var cloud = await BridgeCloud.StartAsync();
        await using var home = await HomeApp.StartAsync();
        var nas = await cloud.DeviceAsync();
        await using var tunnel = await nas.ConnectAsync("anna", home.Port);
        using var socket = new ClientWebSocket();
        socket.Options.SetRequestHeader("Host", "anna.bridge.test");
        socket.Options.AddSubProtocol("echo");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await socket.ConnectAsync(new UriBuilder(cloud.Address) { Scheme = "ws", Path = "/ws" }.Uri, timeout.Token);
        Assert.Equal("echo", socket.SubProtocol);
        var buffer = new byte[4096];
        foreach (var text in new[] { "hallo", "Welt", new string('x', 3000) })
        {
            await socket.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, true, timeout.Token);
            var received = await socket.ReceiveAsync(buffer, timeout.Token);
            Assert.Equal(text, Encoding.UTF8.GetString(buffer, 0, received.Count));
        }

        await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, null, timeout.Token);
        Assert.Equal("bye", socket.CloseStatusDescription);
        await BridgeCloud.UntilAsync(() => cloud.Registry.StreamCount == 0, "the stream of the WebSocket is given back");
    }

    [DbFact]
    public async Task AnEventArrivesBeforeTheAnswerEnds()
    {
        await using var cloud = await BridgeCloud.StartAsync();
        await using var home = await HomeApp.StartAsync();
        var nas = await cloud.DeviceAsync();
        await using var tunnel = await nas.ConnectAsync("anna", home.Port);
        using var answer = await cloud.GetAsync("anna", "/events");
        using var reader = new StreamReader(await answer.Content.ReadAsStreamAsync());
        Assert.Equal("data: eins", await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.False(home.Next.Task.IsCompleted);
        home.Next.SetResult();
        Assert.Equal("\ndata: zwei\n\n", await reader.ReadToEndAsync());
    }

    [DbFact]
    public async Task FortyRequestsAtOnceGetTheirOwnAnswers()
    {
        await using var cloud = await BridgeCloud.StartAsync();
        await using var home = await HomeApp.StartAsync();
        var nas = await cloud.DeviceAsync();
        await using var tunnel = await nas.ConnectAsync("anna", home.Port);
        await Task.WhenAll(Enumerable.Range(1, 40).Select(async i =>
        {
            using var answer = await cloud.GetAsync("anna", "/bytes/" + (i * 5000));
            Assert.Equal(HomeApp.Bytes(i * 5000), await answer.Content.ReadAsByteArrayAsync());
        }));
        Assert.InRange(tunnel.Opened, 1, 40);

        // then the streams are used again
        var before = tunnel.Opened;
        for (var i = 0; i < 5; i++)
        {
            (await cloud.GetAsync("anna")).Dispose();
        }

        Assert.InRange(tunnel.Opened - before, 0, 1);
    }

    [DbFact]
    public async Task AVisitorWhoLeavesEndsTheRequestAtHome()
    {
        await using var cloud = await BridgeCloud.StartAsync();
        await using var home = await HomeApp.StartAsync();
        var nas = await cloud.DeviceAsync();
        await using var tunnel = await nas.ConnectAsync("anna", home.Port);
        var answer = await cloud.GetAsync("anna", "/endless");
        await (await answer.Content.ReadAsStreamAsync()).ReadExactlyAsync(new byte[100_000]);
        answer.Dispose();
        await BridgeCloud.UntilAsync(() => home.Aborted == 1, "the app sees that the visitor left");
        await BridgeCloud.UntilAsync(() => cloud.Registry.StreamCount == 0, "the stream is given back");
        Assert.Equal("zu Hause", await (await cloud.GetAsync("anna")).Content.ReadAsStringAsync());
    }

    [DbFact]
    public async Task AnUnknownNameAndAnOfflineOneLookTheSame()
    {
        await using var cloud = await BridgeCloud.StartAsync();
        var nas = await cloud.DeviceAsync();
        Assert.Equal(HttpStatusCode.OK, (await nas.TakeAsync("anna")).Code);
        using var offline = await cloud.GetAsync("anna", "/Account/Login");
        using var unknown = await cloud.GetAsync("nobody", "/Account/Login");
        using var deep = await cloud.GetAsync("a.b", "/Account/Login");
        Assert.All([offline, unknown, deep], a => Assert.Equal(HttpStatusCode.BadGateway, a.StatusCode));
        var page = await offline.Content.ReadAsStringAsync();
        Assert.Contains("Gerade nicht erreichbar", page);
        Assert.Equal(page, await unknown.Content.ReadAsStringAsync());
        Assert.Equal(page, await deep.Content.ReadAsStringAsync());
        Assert.Equal(offline.Headers.Select(h => h.Key).Order(), unknown.Headers.Select(h => h.Key).Order());
        Assert.False(offline.Headers.Contains("Content-Security-Policy"));
        using (var head = await cloud.Visitor.SendAsync(BridgeCloud.To("anna", "/", HttpMethod.Head)))
        {
            Assert.Equal(HttpStatusCode.BadGateway, head.StatusCode);
        }

        using var domain = new HttpRequestMessage(HttpMethod.Get, "/Account/Login");
        domain.Headers.Host = "Bridge.Test";
        Assert.Equal(HttpStatusCode.NotFound, (await cloud.Visitor.SendAsync(domain)).StatusCode);

        // the app is there, its own server is not: 1011
        using var closed = new TcpListener(IPAddress.Loopback, 0);
        closed.Start();
        var port = ((IPEndPoint)closed.LocalEndpoint).Port;
        closed.Stop();
        await using var tunnel = await nas.ReconnectAsync("anna", port);
        using var dead = await cloud.GetAsync("anna");
        Assert.Equal(HttpStatusCode.BadGateway, dead.StatusCode);
        Assert.Equal(page, await dead.Content.ReadAsStringAsync());
        await BridgeCloud.UntilAsync(() => cloud.Registry.StreamCount == 0, "the stream is given back");
    }

    [DbFact]
    public async Task ADeviceThatIsRemovedEndsAnOpenDownloadAndItsTunnel()
    {
        await using var cloud = await BridgeCloud.StartAsync();
        await using var home = await HomeApp.StartAsync();
        var nas = await cloud.DeviceAsync();
        await using var tunnel = await nas.ConnectAsync("anna", home.Port);
        using var answer = await cloud.GetAsync("anna", "/endless");
        var stream = await answer.Content.ReadAsStreamAsync();
        await stream.ReadExactlyAsync(new byte[50_000]);

        using (var signOut = await nas.Client.PostAsync(CloudContract.DeviceLogout, null))
        {
            Assert.True(signOut.IsSuccessStatusCode, signOut.StatusCode.ToString());
        }

        await Assert.ThrowsAnyAsync<Exception>(async () =>
        {
            var buffer = new byte[16 * 1024];
            while (await stream.ReadAsync(buffer).AsTask().WaitAsync(TimeSpan.FromSeconds(10)) > 0)
            {
            }

            throw new InvalidOperationException("The download ended as if it was complete.");
        });
        Assert.Equal(WebSocketCloseStatus.PolicyViolation, await tunnel.Ended.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal(HttpStatusCode.BadGateway, (await cloud.GetAsync("anna")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await nas.OpenAsync(BridgeContract.Tunnel)).Refused);
        await BridgeCloud.UntilAsync(() => home.Aborted == 1 && cloud.Registry.StreamCount == 0, "nothing is left of it");
    }

    [DbFact]
    public async Task ATunnelEndsWithTheRightTheAccountTheAppAndTheBridge()
    {
        await using var cloud = await BridgeCloud.StartAsync();
        await using var home = await HomeApp.StartAsync();
        var admin = new Actor(cloud.Anna.Id, IsAdmin: true);
        await using var db = cloud.Test.NewContext();
        await BridgeService.SetAllowedAsync(db, admin, cloud.Bert.Id, true);
        var nas = await cloud.DeviceAsync("BERT-NAS", CloudApps.MatFileServer, "bert");

        async Task EndsAsync(TunnelClient tunnel, Func<Task> change)
        {
            Assert.Equal("zu Hause", await (await cloud.GetAsync("berts")).Content.ReadAsStringAsync());
            await change();
            await tunnel.Ended.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(HttpStatusCode.BadGateway, (await cloud.GetAsync("berts")).StatusCode);
        }

        // the right
        await using (var tunnel = await nas.ConnectAsync("berts", home.Port))
        {
            await EndsAsync(tunnel, () => BridgeService.SetAllowedAsync(db, admin, cloud.Bert.Id, false));
        }

        Assert.Equal(HttpStatusCode.Forbidden, (await nas.OpenAsync(BridgeContract.Tunnel)).Refused);
        var status = await nas.StatusAsync();
        Assert.False(status.Available);
        Assert.Equal(BridgeService.NotAllowedText, status.Reason);
        await BridgeService.SetAllowedAsync(db, admin, cloud.Bert.Id, true);

        // the app
        await using (var tunnel = await nas.ReconnectAsync("berts", home.Port))
        {
            await EndsAsync(tunnel, () => AppService.SetEnabledAsync(db, admin, CloudApps.MatFileServer, false));
        }

        await AppService.SetEnabledAsync(db, admin, CloudApps.MatFileServer, true);

        // the bridge, given back by the app
        await using (var tunnel = await nas.ReconnectAsync("berts", home.Port))
        {
            await EndsAsync(tunnel, async () => Assert.Equal(HttpStatusCode.NoContent, (await nas.Client.DeleteAsync(BridgeContract.Bridge)).StatusCode));
        }

        Assert.Equal(HttpStatusCode.NoContent, (await nas.Client.DeleteAsync(BridgeContract.Bridge)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await nas.OpenAsync(BridgeContract.Tunnel)).Refused);

        // the account is deleted
        await using (var tunnel = await nas.ConnectAsync("berts", home.Port))
        {
            await EndsAsync(tunnel, async () => Assert.True((await UserService.DeleteAsync(db, admin, cloud.Bert.Id)).Ok));
        }

        await using var check = cloud.Test.NewContext();
        Assert.False(await check.Bridges.AnyAsync());

        // its names stay held
        var other = await cloud.DeviceAsync();
        Assert.Equal((HttpStatusCode.Conflict, "name"), await TakenAsync(other, "berts"));

        static async Task<(HttpStatusCode, string?)> TakenAsync(BridgeDevice device, string name)
        {
            var (code, _, field) = await device.TakeAsync(name);
            return (code, field);
        }
    }

    [DbFact]
    public async Task AForeignDeviceCannotPickAStreamUp()
    {
        await using var cloud = await BridgeCloud.StartAsync();
        await using var home = await HomeApp.StartAsync();
        var nas = await cloud.DeviceAsync();
        var foreign = await cloud.DeviceAsync("OTHER-NAS");
        await using var tunnel = await nas.ConnectAsync("anna", home.Port);
        var refused = HttpStatusCode.OK;
        var again = HttpStatusCode.OK;
        tunnel.OnOpen = async id =>
        {
            refused = (await foreign.OpenAsync(BridgeContract.Stream(id))).Refused;
            var streaming = tunnel.PickUpAsync(id);
            await BridgeCloud.UntilAsync(() => home.Slow > 0 || cloud.Registry.StreamCount > 0, "picked up");
            await streaming;
            again = (await nas.OpenAsync(BridgeContract.Stream(id))).Refused;
        };

        // the right device still gets it afterwards
        using (var request = BridgeCloud.To("anna"))
        {
            request.Headers.ConnectionClose = true;
            Assert.Equal("zu Hause", await (await cloud.Visitor.SendAsync(request)).Content.ReadAsStringAsync());
        }

        Assert.Equal(HttpStatusCode.NotFound, refused);
        cloud.Registry.Find("anna")!.End(WebSocketCloseStatus.NormalClosure, "test");
        await BridgeCloud.UntilAsync(() => again != HttpStatusCode.OK, "the id was tried again");
        Assert.Equal(HttpStatusCode.NotFound, again);
        Assert.Equal(HttpStatusCode.NotFound, (await nas.OpenAsync(BridgeContract.Stream("nope"))).Refused);
    }

    [DbFact]
    public async Task ASecondControlConnectionReplacesTheFirst()
    {
        await using var cloud = await BridgeCloud.StartAsync();
        await using var home = await HomeApp.StartAsync();
        var nas = await cloud.DeviceAsync();
        await using var first = await nas.ConnectAsync("anna", home.Port);
        Assert.Equal("zu Hause", await (await cloud.GetAsync("anna")).Content.ReadAsStringAsync());
        Assert.Equal(1, cloud.Registry.StreamCount);
        await using var second = await nas.ReconnectAsync("anna", home.Port);
        Assert.Equal(WebSocketCloseStatus.PolicyViolation, await first.Ended.WaitAsync(TimeSpan.FromSeconds(10)));

        // the idle stream of the first is gone, and the end of the first did not take the second with it
        for (var i = 0; i < 5; i++)
        {
            Assert.Equal("zu Hause", await (await cloud.GetAsync("anna")).Content.ReadAsStringAsync());
        }

        Assert.Equal(1, second.Opened);
        Assert.Equal(1, cloud.Registry.StreamCount);

        // the network of the app breaks without a word
        second.Cut();
        await BridgeCloud.UntilAsync(() => !cloud.Registry.IsConnected("anna"), "the cut is seen");
        await BridgeCloud.UntilAsync(() => cloud.Registry.StreamCount == 0, "its streams are gone");
    }

    [DbFact]
    public async Task ASilentAppIsLetGoAndOneThatAnswersStays()
    {
        await using var cloud = await BridgeCloud.StartAsync(new BridgeSettings(BridgeCloud.Domain, BridgeCloud.Own)
        {
            PingInterval = TimeSpan.FromMilliseconds(100),
            PongTimeout = TimeSpan.FromMilliseconds(600),
        });
        var nas = await cloud.DeviceAsync();
        await using var tunnel = await nas.ConnectAsync("anna", 1);
        await tunnel.SendAsync("{\"type\":\"new-thing\",\"x\":1}");
        await tunnel.SendAsync("no json");
        await Task.Delay(1500);
        Assert.False(tunnel.Ended.IsCompleted);
        Assert.InRange(tunnel.Pings, 3, 20);
        tunnel.AnswersPings = false;
        Assert.Equal(WebSocketCloseStatus.NormalClosure, await tunnel.Ended.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.False((await nas.StatusAsync()).Connected);
    }

    [DbFact]
    public async Task AStreamNobodyPicksUpFailsInTimeAndTooManyAreRefused()
    {
        await using var cloud = await BridgeCloud.StartAsync(new BridgeSettings(BridgeCloud.Domain, BridgeCloud.Own) { PickUpTimeout = TimeSpan.FromMilliseconds(1500), MaxStreamsPerBridge = 3 });
        await using var home = await HomeApp.StartAsync();
        var nas = await cloud.DeviceAsync();
        await using var tunnel = await nas.ConnectAsync("anna", home.Port);
        var late = "";
        tunnel.OnOpen = id =>
        {
            late = id;
            return Task.CompletedTask;
        };
        var waiting = Enumerable.Range(0, 3).Select(_ => cloud.GetAsync("anna")).ToList();
        await BridgeCloud.UntilAsync(() => cloud.Registry.StreamCount == 3, "three wait");
        using (var busy = await cloud.GetAsync("anna"))
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, busy.StatusCode);
            Assert.NotNull(busy.Headers.RetryAfter);
        }

        Assert.All(await Task.WhenAll(waiting), a => Assert.Contains(a.StatusCode, new[] { HttpStatusCode.BadGateway, HttpStatusCode.GatewayTimeout }));
        await BridgeCloud.UntilAsync(() => cloud.Registry.StreamCount == 0, "the slots are given back");
        Assert.Equal(HttpStatusCode.NotFound, (await nas.OpenAsync(BridgeContract.Stream(late))).Refused);

        tunnel.OnOpen = null;
        Assert.Equal("zu Hause", await (await cloud.GetAsync("anna")).Content.ReadAsStringAsync());
    }

    [DbFact]
    public async Task OneVisitorLeavesStreamsForTheOthers()
    {
        await using var cloud = await BridgeCloud.StartAsync(new BridgeSettings(BridgeCloud.Domain, BridgeCloud.Own)
        {
            PickUpTimeout = TimeSpan.FromMilliseconds(1500),
            MaxStreamsPerBridge = 4,
            MaxRequestsPerVisitor = 2,
            MaxRequestsPerVisitorInAll = 3,
            MaxWaitingPerVisitor = 1,
        });
        await using var home = await HomeApp.StartAsync();
        var nas = await cloud.DeviceAsync();
        await using var tunnel = await nas.ConnectAsync("anna", home.Port);
        var second = await cloud.DeviceAsync("NAS-2");
        await using var other = await second.ConnectAsync("berta", home.Port);

        var first = await FromAsync("203.0.113.7", "/endless");
        using var held = await FromAsync("203.0.113.7", "/endless");
        var waiting = FromAsync("203.0.113.7", "/");
        await Task.Delay(200);
        Assert.False(waiting.IsCompleted);
        using (var tooMany = await FromAsync("203.0.113.7", "/"))
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, tooMany.StatusCode);
            Assert.NotNull(tooMany.Headers.RetryAfter);
        }

        // everybody else gets through, and the visitor too as soon as one of its own is over
        Assert.Equal(HttpStatusCode.OK, (await FromAsync("198.51.100.1", "/")).StatusCode);
        first.Dispose();
        Assert.Equal(HttpStatusCode.OK, (await waiting).StatusCode);

        // nobody waits for ever, and all bridges together have a limit as well
        using var again = await FromAsync("203.0.113.7", "/endless");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await FromAsync("203.0.113.7", "/")).StatusCode);
        using var there = await FromAsync("203.0.113.7", "/endless", "berta");
        Assert.Equal(HttpStatusCode.OK, there.StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await FromAsync("203.0.113.7", "/", "berta")).StatusCode);

        Task<HttpResponseMessage> FromAsync(string address, string path, string name = "anna")
        {
            var request = BridgeCloud.To(name, path);
            request.Headers.Add("X-Forwarded-For", address);
            return cloud.Visitor.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
        }
    }

    [DbFact]
    public async Task TheBridgesOfAnAccountShareALimit()
    {
        await using var cloud = await BridgeCloud.StartAsync(new BridgeSettings(BridgeCloud.Domain, BridgeCloud.Own) { MaxStreamsPerAccount = 2 });
        await using (var db = cloud.Test.NewContext())
        {
            await BridgeService.SetAllowedAsync(db, new Actor(cloud.Anna.Id, IsAdmin: true), cloud.Bert.Id, true);
        }

        await using var home = await HomeApp.StartAsync();
        await using var one = await (await cloud.DeviceAsync("NAS-1")).ConnectAsync("anna-1", home.Port);
        await using var two = await (await cloud.DeviceAsync("NAS-2")).ConnectAsync("anna-2", home.Port);
        await using var bert = await (await cloud.DeviceAsync("BERT-NAS", user: "bert")).ConnectAsync("bert", home.Port);
        var first = await cloud.GetAsync("anna-1", "/endless");
        using var held = await cloud.GetAsync("anna-1", "/endless");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await cloud.GetAsync("anna-2")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await cloud.GetAsync("bert")).StatusCode);
        first.Dispose();
        await BridgeCloud.UntilAsync(() => cloud.Registry.StreamCount == 2, "one of the account and the one of bert are left");
        Assert.Equal(HttpStatusCode.OK, (await cloud.GetAsync("anna-2")).StatusCode);
    }

    [DbFact]
    public async Task ABodyThatDoesNotComeLosesItsStream()
    {
        await using var cloud = await BridgeCloud.StartAsync(kestrel: k => k.Limits.MinRequestBodyDataRate = new(240, TimeSpan.FromSeconds(1.5)));
        await using var home = await HomeApp.StartAsync();
        var nas = await cloud.DeviceAsync();
        await using var tunnel = await nas.ConnectAsync("anna", home.Port);
        using var visitor = new TcpClient();
        await visitor.ConnectAsync(IPAddress.Loopback, cloud.Address.Port);
        await visitor.GetStream().WriteAsync("POST /patient HTTP/1.1\r\nHost: anna.bridge.test\r\nContent-Length: 100000\r\n\r\nx"u8.ToArray());
        await BridgeCloud.UntilAsync(() => home.Slow == 1, "the app reads the body");
        using var reader = new StreamReader(visitor.GetStream());
        var status = await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("HTTP/1.1 408 Request Timeout", status);
        await BridgeCloud.UntilAsync(() => cloud.Registry.StreamCount == 0, "the stream is given back");

        // a WebSocket has no such rate: it may be silent
        using var socket = new ClientWebSocket();
        socket.Options.AddSubProtocol("echo");
        socket.Options.SetRequestHeader("Host", "anna.bridge.test");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await socket.ConnectAsync(new UriBuilder(cloud.Address) { Scheme = "ws", Path = "/ws" }.Uri, timeout.Token);
        await Task.Delay(3500);
        await socket.SendAsync("da"u8.ToArray(), WebSocketMessageType.Text, true, timeout.Token);
        Assert.Equal(2, (await socket.ReceiveAsync(new byte[10], timeout.Token)).Count);
    }

    [DbFact]
    public async Task AHeaderWithUmlautsArrives()
    {
        await using var cloud = await BridgeCloud.StartAsync();
        await using var home = await HomeApp.StartAsync();
        var nas = await cloud.DeviceAsync();
        await using var tunnel = await nas.ConnectAsync("anna", home.Port);
        using var visitor = new HttpClient(new SocketsHttpHandler { UseProxy = false, RequestHeaderEncodingSelector = (_, _) => Encoding.UTF8 }) { BaseAddress = cloud.Address };
        using var request = BridgeCloud.To("anna", "/headers");
        request.Headers.TryAddWithoutValidation("Destination", "https://anna.bridge.test/dav/Müller €.txt");
        using var answer = await visitor.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        var headers = JsonSerializer.Deserialize<Dictionary<string, string>>(await answer.Content.ReadAsStringAsync())!;
        Assert.Equal("https://anna.bridge.test/dav/Müller €.txt", headers["destination"]);
    }

    [DbFact]
    public async Task PickUpsTimeoutsAndKicksAtOnceLeaveNothingBehind()
    {
        await using var cloud = await BridgeCloud.StartAsync(new BridgeSettings(BridgeCloud.Domain, BridgeCloud.Own) { PickUpTimeout = TimeSpan.FromMilliseconds(40) });
        await using var home = await HomeApp.StartAsync();
        var nas = await cloud.DeviceAsync();
        Assert.Equal(HttpStatusCode.OK, (await nas.TakeAsync("anna")).Code);
        for (var round = 0; round < 4; round++)
        {
            await using var tunnel = await nas.ReconnectAsync("anna", home.Port);
            tunnel.OnOpen = async id =>
            {
                await Task.Delay(Random.Shared.Next(10, 70));
                await tunnel.PickUpAsync(id);
            };
            var visitors = Enumerable.Range(0, 30).Select(async i =>
            {
                using var gone = new CancellationTokenSource(i % 5 == 0 ? 30 : 20_000);
                try
                {
                    using var answer = await cloud.Visitor.SendAsync(BridgeCloud.To("anna", "/bytes/50000"), gone.Token);
                    Assert.Contains(answer.StatusCode, new[] { HttpStatusCode.OK, HttpStatusCode.BadGateway, HttpStatusCode.GatewayTimeout });
                }
                catch (Exception exception) when (exception is OperationCanceledException or HttpRequestException)
                {
                    // left, or cut off by the kick
                }
            }).ToList();
            await Task.Delay(60);
            cloud.Registry.Find("anna")?.End(WebSocketCloseStatus.NormalClosure, "kick");
            await Task.WhenAll(visitors);
        }

        await BridgeCloud.UntilAsync(() => cloud.Registry.StreamCount == 0, "every slot is given back");
        Assert.Empty(cloud.Registry.All());
    }

    [DbFact]
    public async Task ASlowReaderAndATunnelLongerThanTheRateOfTheServerLive()
    {
        // Kestrel ends a connection that takes less than 240 bytes a second after 5 s: a paused film must not end
        await using var cloud = await BridgeCloud.StartAsync();
        await using var home = await HomeApp.StartAsync();
        var nas = await cloud.DeviceAsync();
        await using var tunnel = await nas.ConnectAsync("anna", home.Port);
        const int size = 30 * 1024 * 1024;
        using var answer = await cloud.GetAsync("anna", "/bytes/" + size);
        await Task.Delay(TimeSpan.FromSeconds(8));
        Assert.Equal(size, (await answer.Content.ReadAsByteArrayAsync()).Length);
        Assert.False(tunnel.Ended.IsCompleted);
    }
}

/// <summary>The names, the rights and the pages of the bridge.</summary>
public sealed class BridgeServiceTests
{
    [DbFact]
    public async Task NamesAreTakenHeldAndComeBack()
    {
        await using var cloud = await BridgeCloud.StartAsync();
        await using var db = cloud.Test.NewContext();
        var admin = new Actor(cloud.Anna.Id, IsAdmin: true);
        var bert = await cloud.DeviceAsync("BERT-NAS", user: "bert");

        // not allowed yet
        Assert.Equal(HttpStatusCode.Forbidden, (await bert.TakeAsync("bert")).Code);
        await BridgeService.SetAllowedAsync(db, admin, cloud.Bert.Id, true);
        foreach (var bad in new[] { null, "", "ab", "xn--abc", "a.b", "www", "Admin" })
        {
            var (code, _, field) = await bert.TakeAsync(bad);
            Assert.Equal((HttpStatusCode.BadRequest, "name"), (code, field));
        }

        var first = await bert.TakeAsync(" Haus ");
        Assert.Equal("https://haus.bridge.test", first.Status!.Address);
        Assert.False(first.Status.Connected);
        Assert.Equal(HttpStatusCode.OK, (await bert.TakeAsync("haus")).Code);

        // taken: another account, and another device of the same account
        var anna = await cloud.DeviceAsync();
        Assert.Equal(HttpStatusCode.Conflict, (await anna.TakeAsync("haus")).Code);
        var second = await cloud.DeviceAsync("BERT-NAS-2", CloudApps.MatFileServer, "bert");
        Assert.Equal(HttpStatusCode.Conflict, (await second.TakeAsync("haus")).Code);

        // a rename holds the old name for the account
        Assert.Equal("garten", (await bert.TakeAsync("garten")).Status!.Name);
        Assert.Equal(HttpStatusCode.Conflict, (await anna.TakeAsync("haus")).Code);
        Assert.Equal(HttpStatusCode.OK, (await second.TakeAsync("haus")).Code);

        // a year later anybody can have it
        Assert.Equal(HttpStatusCode.NoContent, (await second.Client.DeleteAsync(BridgeContract.Bridge)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await anna.TakeAsync("haus")).Code);
        await cloud.Test.ExecuteAsync("UPDATE \"Bridge\" SET \"ReleasedDate\" = now() - interval '366 days' WHERE \"UpdateState\" = 0");
        Assert.Equal(HttpStatusCode.OK, (await anna.TakeAsync("haus")).Code);
        Assert.Equal(2, await cloud.Test.ScalarAsync("SELECT count(*) FROM \"Bridge\" WHERE \"UpdateState\" = 0"));
        await BridgeService.CleanUpAsync(db);
        Assert.Equal(0, await cloud.Test.ScalarAsync("SELECT count(*) FROM \"Bridge\" WHERE \"UpdateState\" = 0"));

        // the device is signed out: its name waits for the next one of the account
        using (await bert.Client.PostAsync(CloudContract.DeviceLogout, null))
        {
        }

        Assert.Equal(HttpStatusCode.Conflict, (await anna.TakeAsync("garten")).Code);
        var fresh = await cloud.DeviceAsync("BERT-NAS", user: "bert");
        Assert.Null((await fresh.StatusAsync()).Name);
        Assert.Equal("garten", (await fresh.TakeAsync("garten")).Status!.Name);
        Assert.Equal(1, await cloud.Test.ScalarAsync($"SELECT count(*) FROM \"Bridge\" WHERE \"Name\" = 'garten'"));
    }

    [DbFact]
    public async Task AnAccountHasFiveBridgesAndTwoWhoWantOneNameGetItOnce()
    {
        await using var cloud = await BridgeCloud.StartAsync();
        var devices = await Task.WhenAll(Enumerable.Range(1, 6).Select(i => cloud.DeviceAsync("NAS-" + i)));
        var race = await Task.WhenAll(devices.Select(d => d.TakeAsync("begehrt")));
        Assert.Single(race, r => r.Code == HttpStatusCode.OK);
        Assert.Equal(5, race.Count(r => r.Code == HttpStatusCode.Conflict));
        foreach (var device in devices)
        {
            await device.Client.DeleteAsync(BridgeContract.Bridge);
        }

        var codes = new List<HttpStatusCode>();
        for (var i = 0; i < devices.Length; i++)
        {
            codes.Add((await devices[i].TakeAsync("nas-" + i)).Code);
        }

        Assert.Equal(5, codes.Count(c => c == HttpStatusCode.OK));
        Assert.Equal(HttpStatusCode.Forbidden, codes[^1]);

        // renaming one of the five still works
        Assert.Equal(HttpStatusCode.OK, (await devices[0].TakeAsync("anders")).Code);
    }

    [DbFact]
    public async Task OnlyTheAppsOnAServerAndOnlyWithADomain()
    {
        await using var cloud = await BridgeCloud.StartAsync(new BridgeSettings(null));
        var nas = await cloud.DeviceAsync();
        var status = await nas.StatusAsync();
        Assert.False(status.Available);
        Assert.Null(status.Domain);
        Assert.Equal(BridgeService.SwitchedOffText, status.Reason);
        Assert.Equal(HttpStatusCode.Forbidden, (await nas.TakeAsync("anna")).Code);
        Assert.Equal(HttpStatusCode.Forbidden, (await nas.OpenAsync(BridgeContract.Tunnel)).Refused);
        var note = await cloud.DeviceAsync("ANNA-PC", CloudApps.Note);
        Assert.Equal(HttpStatusCode.Forbidden, (await note.Client.GetAsync(BridgeContract.Bridge)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await cloud.Visitor.GetAsync(BridgeContract.Bridge)).StatusCode);

        // a host is only a bridge where there is a domain
        Assert.Equal(HttpStatusCode.OK, (await cloud.GetAsync("anna", "/health")).StatusCode);
    }

    [DbFact]
    public async Task WithoutAnOwnAddressMatCloudStaysReachableAndHasNoBridges()
    {
        // the host of MatCloud lies below the domain, and nobody ever set its address
        await using var cloud = await BridgeCloud.StartAsync(new BridgeSettings(BridgeCloud.Domain));
        using (var login = await cloud.GetAsync("cloud", "/Account/Login"))
        {
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        }

        var nas = await cloud.DeviceAsync();
        Assert.Equal(BridgeService.NoAddressText, (await nas.StatusAsync()).Reason);
        Assert.Equal(HttpStatusCode.Forbidden, (await nas.TakeAsync("anna")).Code);
        using var anna = await BrowserAsync(cloud, "anna");
        Assert.Contains("öffentliche Adresse", WebUtility.HtmlDecode(await anna.GetStringAsync("/Admin/Bridges")));

        // with the address the bridges begin at once, and end with it
        var admin = new Actor(cloud.Anna.Id, IsAdmin: true);
        await using var db = cloud.Test.NewContext();
        await SystemService.SetPublicUrlAsync(db, admin, "https://cloud.bridge.test");
        var settings = cloud.App.Services.GetRequiredService<BridgeSettings>();
        await BridgeCloud.UntilAsync(() => settings.Ready, "the address is known");
        await using var tunnel = await nas.ConnectAsync("anna", 1);
        Assert.Equal(HttpStatusCode.OK, (await cloud.GetAsync("cloud", "/Account/Login")).StatusCode);
        Assert.Equal(HttpStatusCode.BadGateway, (await cloud.GetAsync("anna", "/Account/Login")).StatusCode);
        await SystemService.SetPublicUrlAsync(db, admin, null);
        Assert.Equal(WebSocketCloseStatus.PolicyViolation, await tunnel.Ended.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    [DbFact]
    public async Task TheOwnAddressIsKnownBeforeTheFirstRequest()
    {
        await using var cloud = await BridgeCloud.StartAsync(new BridgeSettings(BridgeCloud.Domain));
        await using var db = cloud.Test.NewContext();
        await SystemService.SetPublicUrlAsync(db, new Actor(cloud.Anna.Id, IsAdmin: true), "https://cloud.bridge.test");
        var fresh = new BridgeSettings(BridgeCloud.Domain);
        var builder = Microsoft.AspNetCore.Builder.WebApplication.CreateSlimBuilder();
        builder.Services.AddSingleton(fresh);
        builder.Services.AddScoped(_ => cloud.Test.NewContext());
        await using var app = builder.Build();
        await app.LoadBridgesAsync();
        Assert.True(fresh.Ready);
    }

    [DbFact]
    public async Task ThePagesShowAndRemoveABridge()
    {
        await using var cloud = await BridgeCloud.StartAsync(new BridgeSettings("bridge.cloud.example", "https://cloud.example"), new Dictionary<string, string?> { ["MAT_PUBLIC_URL"] = "https://cloud.example" });
        var admin = new Actor(cloud.Anna.Id, IsAdmin: true);
        await using (var db = cloud.Test.NewContext())
        {
            await BridgeService.SetAllowedAsync(db, admin, cloud.Bert.Id, true);
        }

        var nas = await cloud.DeviceAsync("BERT-NAS", user: "bert");
        Assert.Equal(HttpStatusCode.OK, (await nas.TakeAsync("berts")).Code);
        await using var tunnel = await nas.ReconnectAsync("berts", 1);
        using var bert = await BrowserAsync(cloud, "bert");
        var own = await bert.GetStringAsync("/Account/Bridges");
        Assert.Contains("https://berts.bridge.cloud.example", own);
        Assert.Contains("BERT-NAS", own);
        Assert.Contains(">Verbunden<", own);
        Assert.Equal(HttpStatusCode.NotFound, (await bert.GetAsync("/Admin/Bridges")).StatusCode);

        using var anna = await BrowserAsync(cloud, "anna");
        Assert.Contains("Noch keine Brücke", WebUtility.HtmlDecode(await anna.GetStringAsync("/Account/Bridges")));
        var all = WebUtility.HtmlDecode(await anna.GetStringAsync("/Admin/Bridges"));
        Assert.Contains("berts", all);
        Assert.Contains("eigene Domain", all);

        // the switch of the account
        var edit = await anna.GetStringAsync("/Admin/Users/Edit?id=" + cloud.Bert.Id);
        Assert.Contains("name=\"MayBridge\"", edit);

        // another account cannot remove it, its own can, and the tunnel ends
        var id = await cloud.Test.ScalarAsync("SELECT \"Id\" FROM \"Bridge\"");
        using (var foreign = await PostAsync(anna, "/Account/Bridges?handler=Remove&id=" + id, all))
        {
            Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        }

        using (var removed = await PostAsync(bert, "/Account/Bridges?handler=Remove&id=" + id, own))
        {
            Assert.True(removed.StatusCode is HttpStatusCode.Redirect or HttpStatusCode.OK, removed.StatusCode.ToString());
        }

        Assert.Equal(WebSocketCloseStatus.PolicyViolation, await tunnel.Ended.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Null((await nas.StatusAsync()).Name);
        Assert.Contains("Noch keine Brücke", WebUtility.HtmlDecode(await anna.GetStringAsync("/Admin/Bridges")));
    }

    private static async Task<HttpClient> BrowserAsync(BridgeCloud cloud, string user)
    {
        var client = new HttpClient(new SocketsHttpHandler { UseProxy = false, CookieContainer = new CookieContainer() }) { BaseAddress = cloud.Address };
        var page = await client.GetStringAsync("/Account/Login");
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = Token(page), ["UserName"] = user, ["Password"] = user + "-password",
        });
        using var answer = await client.PostAsync("/Account/Login", form);
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        Assert.DoesNotContain("/Login", answer.RequestMessage!.RequestUri!.AbsolutePath);
        return client;
    }

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, string path, string page)
        => client.PostAsync(path, new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = Token(page) }));

    private static string Token(string page) => Regex.Match(page, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
}
