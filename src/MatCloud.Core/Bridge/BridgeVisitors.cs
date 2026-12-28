using System.Net;
using System.Net.Sockets;
using System.Threading.RateLimiting;

namespace MatCloud.Core.Bridging;

/// <summary>
/// How many requests one visitor runs at once, on one bridge and on all: nobody takes every stream of a bridge alone. A visitor is an address, with IPv6 its
/// /64 (a line has that many addresses). What is above the limit waits a little in turn, so a page with many pictures still comes whole.
/// </summary>
public sealed class BridgeVisitors : IDisposable
{
    private readonly PartitionedRateLimiter<(string Bridge, string Visitor)> _limiter;
    private readonly TimeSpan _wait;

    public BridgeVisitors(BridgeSettings settings)
    {
        _wait = settings.PickUpTimeout;
        _limiter = PartitionedRateLimiter.CreateChained(
            PartitionedRateLimiter.Create<(string Bridge, string Visitor), (string, string)>(key => RateLimitPartition.GetConcurrencyLimiter(key, _ => Limit(settings.MaxRequestsPerVisitor))),
            PartitionedRateLimiter.Create<(string Bridge, string Visitor), string>(key => RateLimitPartition.GetConcurrencyLimiter(key.Visitor, _ => Limit(settings.MaxRequestsPerVisitorInAll))));

        ConcurrencyLimiterOptions Limit(int requests)
            => new() { PermitLimit = requests, QueueLimit = settings.MaxWaitingPerVisitor, QueueProcessingOrder = QueueProcessingOrder.OldestFirst };
    }

    /// <summary>The place of a request until it is disposed; null when there is none in time (or the visitor left).</summary>
    public async Task<IDisposable?> EnterAsync(string bridge, IPAddress? address, CancellationToken ct)
    {
        var key = (bridge, VisitorOf(address));
        var lease = _limiter.AttemptAcquire(key);
        if (lease.IsAcquired)
        {
            return lease;
        }

        lease.Dispose();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(_wait);
        try
        {
            lease = await _limiter.AcquireAsync(key, 1, timeout.Token);
        }
        catch (OperationCanceledException)
        {
            return null;
        }

        if (lease.IsAcquired)
        {
            return lease;
        }

        lease.Dispose();
        return null;
    }

    internal static string VisitorOf(IPAddress? address)
    {
        if (address is null)
        {
            return string.Empty;
        }

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        return address.AddressFamily == AddressFamily.InterNetworkV6 ? Convert.ToHexStringLower(address.GetAddressBytes().AsSpan(0, 8)) : address.ToString();
    }

    public void Dispose() => _limiter.Dispose();
}
