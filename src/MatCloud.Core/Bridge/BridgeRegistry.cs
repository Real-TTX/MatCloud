using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Security.Cryptography;

namespace MatCloud.Core.Bridging;

/// <summary>
/// The live tunnels by name, and the streams that wait to be picked up. In memory: a bridge lives in the one instance of MatCloud its app is connected to.
/// </summary>
public sealed class BridgeRegistry(BridgeSettings settings)
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, BridgeTunnel> _tunnels = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, WaitingStream> _waiting = new(StringComparer.Ordinal);
    private readonly Lock _counts = new();
    private readonly Dictionary<long, int> _accounts = [];
    private int _streams;
    private bool _stopped;

    /// <summary>The streams of every bridge, waiting ones too.</summary>
    public int StreamCount => Volatile.Read(ref _streams);

    public BridgeTunnel? Find(string name)
    {
        lock (_gate)
        {
            return _tunnels.GetValueOrDefault(name);
        }
    }

    public bool IsConnected(string name) => Find(name) is not null;

    public IReadOnlyList<BridgeTunnel> All()
    {
        lock (_gate)
        {
            return [.. _tunnels.Values];
        }
    }

    /// <summary>A new control connection: it replaces the one the bridge had.</summary>
    internal BridgeTunnel Open(BridgeIdentity identity, WebSocket socket)
    {
        var tunnel = new BridgeTunnel(this, settings, identity, socket);
        BridgeTunnel? before;
        bool stopped;
        lock (_gate)
        {
            stopped = _stopped;
            _tunnels.Remove(identity.Name, out before);
            if (!stopped)
            {
                _tunnels[identity.Name] = tunnel;
            }
        }

        before?.End(WebSocketCloseStatus.PolicyViolation, "replaced");
        if (stopped)
        {
            tunnel.End(WebSocketCloseStatus.EndpointUnavailable, "restarting");
        }

        return tunnel;
    }

    /// <summary>A tunnel ended: it is found no more (the one that replaced it is), and who waits for a stream of it fails.</summary>
    internal void Forget(BridgeTunnel tunnel)
    {
        lock (_gate)
        {
            if (_tunnels.GetValueOrDefault(tunnel.Identity.Name) == tunnel)
            {
                _tunnels.Remove(tunnel.Identity.Name);
            }
        }

        foreach (var (id, waiting) in _waiting)
        {
            if (waiting.Tunnel == tunnel && _waiting.TryRemove(id, out _))
            {
                Fail(waiting, new IOException("The tunnel of the bridge ended."));
            }
        }
    }

    /// <summary>MatCloud stops: every tunnel ends (its apps come back later), so the open WebSockets do not hold the stop up.</summary>
    public void Stop()
    {
        lock (_gate)
        {
            _stopped = true;
        }

        foreach (var tunnel in All())
        {
            tunnel.End(WebSocketCloseStatus.EndpointUnavailable, "restarting");
        }
    }

    /// <summary>
    /// Asks the app for a new stream and waits until it is there. Whoever takes the entry out of <see cref="_waiting"/> decides: the pick-up, the end of the
    /// time (or of the visitor), or the end of the tunnel; the slot is given back exactly once.
    /// </summary>
    internal async Task<BridgeStream> OpenStreamAsync(BridgeTunnel tunnel, CancellationToken ct)
    {
        Reserve(tunnel);
        var waiting = new WaitingStream(tunnel);
        var id = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        _waiting[id] = waiting;
        if (!tunnel.Ask(id) && _waiting.TryRemove(id, out _))
        {
            Fail(waiting, new IOException("The tunnel of the bridge ended."));
        }

        try
        {
            return await waiting.Stream.Task.WaitAsync(settings.PickUpTimeout, ct);
        }
        catch (Exception exception) when (exception is TimeoutException or OperationCanceledException)
        {
            if (_waiting.TryRemove(id, out _))
            {
                Release(tunnel);
                throw exception is TimeoutException ? new IOException("The app did not pick the stream up in time.", exception) : exception;
            }

            // picked up at this very moment
            var stream = await waiting.Stream.Task;
            if (!ct.IsCancellationRequested)
            {
                return stream;
            }

            await stream.DisposeAsync();
            throw;
        }
    }

    /// <summary>The stream a device picks up; null when nobody waits for it or it is another device's (which then keeps waiting for its own).</summary>
    internal WaitingStream? PickUp(string id, long deviceId)
        => _waiting.TryGetValue(id, out var waiting) && waiting.Tunnel.Identity.DeviceId == deviceId && _waiting.TryRemove(id, out _) ? waiting : null;

    /// <summary>The WebSocket of a stream that was picked up is there: it runs until <see cref="BridgeStream.Completion"/>.</summary>
    internal BridgeStream Hand(WaitingStream waiting, WebSocket socket)
    {
        var tunnel = waiting.Tunnel;
        var stream = new BridgeStream(socket, ended =>
        {
            tunnel.Remove(ended);
            Release(tunnel);
        });
        if (tunnel.TryAdd(stream))
        {
            waiting.Stream.TrySetResult(stream);
        }
        else
        {
            stream.Abort();
            waiting.Stream.TrySetException(new IOException("The tunnel of the bridge ended."));
        }

        return stream;
    }

    /// <summary>A stream that waited will not come.</summary>
    internal void Fail(WaitingStream waiting, Exception exception)
    {
        Release(waiting.Tunnel);
        waiting.Stream.TrySetException(exception);
    }

    private void Reserve(BridgeTunnel tunnel)
    {
        var account = tunnel.Identity.UserId;
        lock (_counts)
        {
            var ofAccount = _accounts.GetValueOrDefault(account);
            if (tunnel.StreamCount >= settings.MaxStreamsPerBridge || ofAccount >= settings.MaxStreamsPerAccount || _streams >= settings.MaxStreams)
            {
                throw new BridgeBusyException();
            }

            tunnel.StreamCount++;
            _accounts[account] = ofAccount + 1;
            _streams++;
        }
    }

    private void Release(BridgeTunnel tunnel)
    {
        var account = tunnel.Identity.UserId;
        lock (_counts)
        {
            tunnel.StreamCount--;
            _streams--;
            if (--_accounts[account] == 0)
            {
                _accounts.Remove(account);
            }
        }
    }
}

/// <summary>A stream the app was asked for: the request of a visitor waits for it.</summary>
internal sealed class WaitingStream(BridgeTunnel tunnel)
{
    public BridgeTunnel Tunnel { get; } = tunnel;

    public TaskCompletionSource<BridgeStream> Stream { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
}
