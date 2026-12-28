using System.Net.WebSockets;
using System.Threading.Channels;
using MatCloud.Core.Business;
using MatCloud.Core.Data;

namespace MatCloud.Core.Bridging;

/// <summary>
/// Something changed that may end a bridge: a device or an account went or changed, an app was switched, a bridge was given back. Raised after the change is
/// saved; the watch asks the database then at once (in memory: one instance; another one notices with its next round).
/// </summary>
public static class BridgeSignals
{
    internal static event Action? Changed;

    public static void Raise() => Changed?.Invoke();
}

/// <summary>
/// Holds every live tunnel to its right to exist: at every <see cref="BridgeSignals"/> and with every ping (30 s) one query asks which bridges, devices and
/// accounts are still what they were; the tunnel of any other ends with all its streams.
/// </summary>
public sealed class BridgeWatch(BridgeSettings settings, BridgeRegistry registry, IServiceScopeFactory scopes, IHostApplicationLifetime lifetime, ILogger<BridgeWatch> logger)
    : BackgroundService
{
    private readonly Channel<bool> _wake = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });

    private bool _warned;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (settings.InvalidDomain is not null)
        {
            logger.LogWarning("{Variable} is no host name; there are no bridges.", BridgeSettings.DomainVariable);
        }

        if (!settings.Enabled)
        {
            return;
        }

        void Wake() => _wake.Writer.TryWrite(true);
        BridgeSignals.Changed += Wake;
        await using var stopping = lifetime.ApplicationStopping.Register(registry.Stop);
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await RunOnceAsync(stoppingToken);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    logger.LogWarning(exception, "The check of the bridges failed; it tries again with the next round.");
                }

                using var round = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                round.CancelAfter(settings.PingInterval);
                try
                {
                    await _wake.Reader.ReadAsync(round.Token);
                }
                catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
                {
                    // the next round
                }
            }
        }
        catch (OperationCanceledException)
        {
            // MatCloud stops
        }
        finally
        {
            BridgeSignals.Changed -= Wake;
        }
    }

    internal async Task RunOnceAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        settings.SetOwnAddress(await SystemService.PublicUrlAsync(db, ct));
        if (!settings.Ready && !_warned)
        {
            logger.LogWarning("There are no bridges yet: MatCloud does not know its own address and could not tell it from a bridge. Set {PublicUrl}, or the public address in Administration › System.",
                MatPlatform.MatPlatformSettings.PublicUrlVariable);
        }

        _warned = !settings.Ready;
        var tunnels = registry.All();
        if (!settings.Ready)
        {
            foreach (var tunnel in tunnels)
            {
                tunnel.End(WebSocketCloseStatus.PolicyViolation, "ended");
            }

            return;
        }

        if (tunnels.Count == 0)
        {
            return;
        }

        var valid = await BridgeService.StillValidAsync(db, [.. tunnels.Select(t => t.Identity)], ct);
        foreach (var tunnel in tunnels.Where(t => !valid.Contains(t.Identity)))
        {
            logger.LogInformation("The bridge {Name} ends: its device, account, app or name is no longer what it was.", tunnel.Identity.Name);
            tunnel.End(WebSocketCloseStatus.PolicyViolation, "ended");
        }
    }
}
