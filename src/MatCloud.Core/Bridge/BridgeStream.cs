using System.Net.WebSockets;

namespace MatCloud.Core.Bridging;

/// <summary>
/// One connection to an app through its stream WebSocket: what <see cref="System.Net.Http.SocketsHttpHandler"/> gets instead of a socket. Bytes go both ways
/// in binary frames; the close frame of the app is the end of what it sends (any status but 1000 is an error: the app could not reach its own server).
/// Disposing sends the own close frame, waits shortly for the app's and ends the WebSocket; <see cref="Abort"/> ends it at once. A send and a receive run
/// side by side, never two of a kind (<see cref="_sending"/>, <see cref="_receiving"/>: the closing runs against a call that is still open).
/// </summary>
internal sealed class BridgeStream(WebSocket socket, Action<BridgeStream> ended) : Stream
{
    private const int BufferSize = 16 * 1024;

    // after the end of a request the app may still send a little; more than this is a download nobody reads any more
    private const int DrainBytes = 64 * 1024;
    private static readonly TimeSpan CloseTimeout = TimeSpan.FromSeconds(2);

    private readonly SemaphoreSlim _sending = new(1, 1);
    private readonly SemaphoreSlim _receiving = new(1, 1);
    private readonly TaskCompletionSource _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private ReadOnlyMemory<byte> _rest;
    private volatile bool _endOfApp;
    private int _closing;
    private int _completed;

    /// <summary>Done when the stream is over, whoever ended it: the request that brought the WebSocket returns then.</summary>
    public Task Completion => _completion.Task;

    public override bool CanRead => true;

    public override bool CanWrite => true;

    public override bool CanSeek => false;

    public override long Length => throw new NotSupportedException();

    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

    /// <summary>Ends the stream at once: a read or write that is open fails.</summary>
    public void Abort()
    {
        if (Interlocked.Exchange(ref _completed, 1) != 0)
        {
            return;
        }

        socket.Abort();
        _completion.TrySetResult();
        ended(this);
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        await _receiving.WaitAsync(cancellationToken);
        try
        {
            if (_rest.IsEmpty && buffer.IsEmpty)
            {
                // the read without a buffer is how the connection pool waits for data: it must not lose any
                var own = new byte[BufferSize];
                _rest = own.AsMemory(0, await ReceiveAsync(own, cancellationToken));
                return 0;
            }

            if (_rest.IsEmpty)
            {
                return await ReceiveAsync(buffer, cancellationToken);
            }

            var count = Math.Min(_rest.Length, buffer.Length);
            _rest[..count].CopyTo(buffer);
            _rest = _rest[count..];
            return count;
        }
        finally
        {
            _receiving.Release();
        }
    }

    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (buffer.IsEmpty)
        {
            return;
        }

        await _sending.WaitAsync(cancellationToken);
        try
        {
            await socket.SendAsync(buffer, WebSocketMessageType.Binary, endOfMessage: true, cancellationToken);
        }
        catch (Exception exception) when (IsBroken(exception))
        {
            throw new IOException("The stream of the bridge broke.", exception);
        }
        finally
        {
            _sending.Release();
        }
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        => WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override void Flush()
    {
    }

    public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException("Only asynchronous.");

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException("Only asynchronous.");

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing && Interlocked.Exchange(ref _closing, 1) == 0 && !_completion.Task.IsCompleted)
        {
            _ = CloseAsync();
        }

        base.Dispose(disposing);
    }

    /// <summary>Data of the app, or 0 at its end.</summary>
    private async ValueTask<int> ReceiveAsync(Memory<byte> buffer, CancellationToken ct)
    {
        if (_endOfApp)
        {
            return 0;
        }

        try
        {
            while (true)
            {
                var received = await socket.ReceiveAsync(buffer, ct);
                if (received.MessageType == WebSocketMessageType.Close)
                {
                    _endOfApp = true;
                    return socket.CloseStatus is null or WebSocketCloseStatus.NormalClosure or WebSocketCloseStatus.Empty
                        ? 0
                        : throw new IOException("The app could not serve the stream of the bridge.");
                }

                if (received.MessageType != WebSocketMessageType.Binary)
                {
                    throw new IOException("The stream of the bridge carries binary messages only.");
                }

                if (received.Count > 0)
                {
                    return received.Count;
                }
            }
        }
        catch (Exception exception) when (IsBroken(exception))
        {
            throw new IOException("The stream of the bridge broke.", exception);
        }
    }

    /// <summary>The own close frame (after a send that is still open), then what the app still sends until its close frame; never longer than <see cref="CloseTimeout"/>.</summary>
    private async Task CloseAsync()
    {
        try
        {
            using var timeout = new CancellationTokenSource(CloseTimeout);
            await _sending.WaitAsync(timeout.Token);
            try
            {
                if (socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
                {
                    await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, timeout.Token);
                }
            }
            finally
            {
                _sending.Release();
            }

            var buffer = new byte[4096];
            for (var left = DrainBytes; left > 0 && !_endOfApp;)
            {
                await _receiving.WaitAsync(timeout.Token);
                try
                {
                    left -= await ReceiveAsync(buffer, timeout.Token);
                }
                finally
                {
                    _receiving.Release();
                }
            }
        }
        catch (Exception exception) when (exception is OperationCanceledException or IOException || IsBroken(exception))
        {
            // it ends anyway
        }
        finally
        {
            Abort();
        }
    }

    private static bool IsBroken(Exception exception) => exception is WebSocketException or ObjectDisposedException or InvalidOperationException;
}
