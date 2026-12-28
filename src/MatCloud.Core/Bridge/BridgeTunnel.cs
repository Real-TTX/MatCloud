using System.Diagnostics;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using MatCloud.Contract;
using MatCloud.Contract.Bridge;

namespace MatCloud.Core.Bridging;

/// <summary>Which bridge a tunnel serves: the row, its name and the device that opened it.</summary>
public sealed record BridgeIdentity(long BridgeId, string Name, long DeviceId, long UserId, string App);

/// <summary>The bridge (or the whole cloud) carries as many streams as it may: 503.</summary>
public sealed class BridgeBusyException() : IOException("The bridge carries as many streams as it may.");

/// <summary>
/// The live tunnel of a bridge: its control WebSocket (messages go out one after the other through a queue; pings, the wait for the pongs), its streams and
/// the HTTP client whose connections are those streams. When it ends – for whatever reason – every stream of it ends with it at once, and its client with the
/// idle connections is gone: a tunnel that comes after it starts empty.
/// </summary>
public sealed class BridgeTunnel
{
    private static readonly TimeSpan CloseTimeout = TimeSpan.FromSeconds(2);

    private readonly BridgeRegistry _registry;
    private readonly BridgeSettings _settings;
    private readonly WebSocket _socket;
    private readonly Channel<BridgeMessage> _messages = Channel.CreateUnbounded<BridgeMessage>(new UnboundedChannelOptions { SingleReader = true });
    private readonly CancellationTokenSource _end = new();
    private readonly Lock _gate = new();
    private readonly HashSet<BridgeStream> _streams = [];
    private bool _ended;
    private (WebSocketCloseStatus Status, string Text) _reason;
    private long _lastPong = Stopwatch.GetTimestamp();

    /// <summary>The streams reserved, waiting or open (counted by the registry).</summary>
    internal int StreamCount;

    internal BridgeTunnel(BridgeRegistry registry, BridgeSettings settings, BridgeIdentity identity, WebSocket socket)
    {
        _registry = registry;
        _settings = settings;
        _socket = socket;
        Identity = identity;
        Client = new HttpMessageInvoker(new SocketsHttpHandler
        {
            ConnectCallback = async (_, ct) => await _registry.OpenStreamAsync(this, ct),
            ConnectTimeout = settings.PickUpTimeout + TimeSpan.FromSeconds(5),
            PooledConnectionIdleTimeout = settings.PooledStreamTimeout,
            // as Kestrel read them: a WebDAV client may send a Destination with umlauts, and the default takes ASCII only
            RequestHeaderEncodingSelector = (_, _) => Encoding.UTF8,
            Expect100ContinueTimeout = TimeSpan.FromSeconds(5),
            UseProxy = false,
            UseCookies = false,
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.None,
            ActivityHeadersPropagator = DistributedContextPropagator.CreateNoOutputPropagator(),
        });
    }

    public BridgeIdentity Identity { get; }

    /// <summary>Forwards requests to the app over the streams of this tunnel.</summary>
    internal HttpMessageInvoker Client { get; }

    /// <summary>Ends the tunnel and everything it carries, once; the control connection says why in its close frame.</summary>
    public void End(WebSocketCloseStatus status, string text)
    {
        BridgeStream[] streams;
        lock (_gate)
        {
            if (_ended)
            {
                return;
            }

            _ended = true;
            _reason = (status, text);
            streams = [.. _streams];
        }

        // first no more questions, then those that were asked: nobody waits for an answer that cannot come
        _messages.Writer.TryComplete();
        _registry.Forget(this);
        foreach (var stream in streams)
        {
            stream.Abort();
        }

        _end.Cancel();
        Client.Dispose();
    }

    /// <summary>Takes a stream that was picked up; false when the tunnel ended meanwhile.</summary>
    internal bool TryAdd(BridgeStream stream)
    {
        lock (_gate)
        {
            return !_ended && _streams.Add(stream);
        }
    }

    internal void Remove(BridgeStream stream)
    {
        lock (_gate)
        {
            _streams.Remove(stream);
        }
    }

    /// <summary>Asks the app for a stream; false when the tunnel has ended.</summary>
    internal bool Ask(string id) => _messages.Writer.TryWrite(new BridgeMessage(BridgeMessage.Open, id));

    /// <summary>Runs the control connection until one side ends it. The request that brought the WebSocket stays here.</summary>
    internal async Task RunAsync(CancellationToken aborted)
    {
        await using var gone = aborted.Register(() => End(WebSocketCloseStatus.EndpointUnavailable, "gone"));
        var reading = ReadAsync();
        var writing = WriteAsync();
        var pinging = PingAsync();
        await Task.WhenAny(reading, writing, pinging);
        End(WebSocketCloseStatus.NormalClosure, "ended");

        // the close frame after the last message; a peer that takes nothing any more is cut off
        try
        {
            await writing.WaitAsync(CloseTimeout);
            if (_socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
            {
                using var timeout = new CancellationTokenSource(CloseTimeout);
                await _socket.CloseOutputAsync(_reason.Status, _reason.Text, timeout.Token);
                await reading.WaitAsync(timeout.Token);
            }
        }
        catch (Exception exception) when (exception is TimeoutException or OperationCanceledException or WebSocketException or ObjectDisposedException or InvalidOperationException)
        {
            // cut off below
        }

        _socket.Abort();
        await Task.WhenAll(reading, writing, pinging);
    }

    private async Task ReadAsync()
    {
        var buffer = new byte[BridgeMessage.MaxBytes];
        var length = 0;
        try
        {
            while (true)
            {
                var received = await _socket.ReceiveAsync(buffer.AsMemory(length), CancellationToken.None);
                if (received.MessageType != WebSocketMessageType.Text)
                {
                    return;
                }

                length += received.Count;
                if (!received.EndOfMessage)
                {
                    if (length == buffer.Length)
                    {
                        return;
                    }

                    continue;
                }

                if (TypeOf(buffer.AsSpan(0, length)) == BridgeMessage.Pong)
                {
                    Volatile.Write(ref _lastPong, Stopwatch.GetTimestamp());
                }

                length = 0;
            }
        }
        catch (Exception exception) when (exception is WebSocketException or ObjectDisposedException or InvalidOperationException or OperationCanceledException)
        {
            // the app is gone
        }
    }

    private static string? TypeOf(ReadOnlySpan<byte> message)
    {
        try
        {
            return JsonSerializer.Deserialize<BridgeMessage>(message, CloudContract.Json)?.Type;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The only sender of the control WebSocket: two sends at once are not allowed.</summary>
    private async Task WriteAsync()
    {
        try
        {
            await foreach (var message in _messages.Reader.ReadAllAsync(_end.Token))
            {
                await _socket.SendAsync(JsonSerializer.SerializeToUtf8Bytes(message, CloudContract.Json), WebSocketMessageType.Text, endOfMessage: true, CancellationToken.None);
            }
        }
        catch (Exception exception) when (exception is WebSocketException or ObjectDisposedException or InvalidOperationException or OperationCanceledException)
        {
            // the app is gone, or the tunnel ended
        }
    }

    private async Task PingAsync()
    {
        try
        {
            while (true)
            {
                await Task.Delay(_settings.PingInterval, _end.Token);
                if (Stopwatch.GetElapsedTime(Volatile.Read(ref _lastPong)) >= _settings.PongTimeout)
                {
                    return;
                }

                _messages.Writer.TryWrite(new BridgeMessage(BridgeMessage.Ping));
            }
        }
        catch (OperationCanceledException)
        {
            // the tunnel ended
        }
    }
}
