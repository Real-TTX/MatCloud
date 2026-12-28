using MatCloud.Contract;
using MatCloud.Contract.Bridge;
using MatCloud.Core.Bridging;
using MatCloud.Core.Business;
using MatCloud.Core.Data;

namespace MatCloud.Core.Api;

/// <summary>
/// The bridge for the devices of the apps on a server (<see cref="BridgeContract"/>): its name and state, the control connection and the streams. Mapped into
/// the group of the device routes: the token, the protocol header and the switch of the app are checked there.
/// </summary>
internal static class BridgeEndpoints
{
    /// <summary>A sign of life on an idle stream: a reverse proxy cuts what stands still for a minute.</summary>
    private static readonly TimeSpan KeepAlive = TimeSpan.FromSeconds(25);

    public static void Map(RouteGroupBuilder device)
    {
        var bridge = device.MapGroup(string.Empty).AddEndpointFilter(RequireAppAsync);
        bridge.MapGet(BridgeContract.Bridge, async (HttpContext http, AppDbContext db, BridgeSettings settings, BridgeRegistry registry) =>
            DeviceEndpoints.Json(await BridgeService.StatusAsync(db, DeviceEndpoints.ActorOf(http), settings, registry, http.RequestAborted)));
        bridge.MapPut(BridgeContract.Bridge, async (HttpContext http, AppDbContext db, BridgeSettings settings, BridgeRegistry registry, BridgeRequest? request) =>
        {
            var actor = DeviceEndpoints.ActorOf(http);
            var result = await BridgeService.TakeNameAsync(db, actor, settings, request?.Name, http.RequestAborted);
            return result.Ok
                ? DeviceEndpoints.Json(await BridgeService.StatusAsync(db, actor, settings, registry, http.RequestAborted))
                : DeviceEndpoints.Error(result.Status, result.Error!, result.Field);
        });
        bridge.MapDelete(BridgeContract.Bridge, async (HttpContext http, AppDbContext db) =>
        {
            await BridgeService.GiveBackAsync(db, DeviceEndpoints.ActorOf(http), http.RequestAborted);
            return Results.NoContent();
        });
        bridge.MapGet(BridgeContract.Tunnel, ConnectAsync);
        bridge.MapGet(BridgeContract.Tunnel + "/{id}", PickUpAsync);
    }

    /// <summary>The control connection: it stays until one side ends it.</summary>
    private static async Task<IResult> ConnectAsync(HttpContext http, AppDbContext db, BridgeSettings settings, BridgeRegistry registry)
    {
        var actor = DeviceEndpoints.ActorOf(http);
        if (await BridgeService.UnavailableAsync(db, actor.UserId, settings, http.RequestAborted) is { } reason)
        {
            return DeviceEndpoints.Error(StatusCodes.Status403Forbidden, reason);
        }

        if (await BridgeService.IdentityAsync(db, actor, http.RequestAborted) is not { } identity)
        {
            return DeviceEndpoints.Error(StatusCodes.Status409Conflict, "Dieses Gerät hat keine Brücke. Bitte zuerst einen Namen wählen.");
        }

        if (!http.WebSockets.IsWebSocketRequest)
        {
            return NoWebSocket();
        }

        BridgeEdge.Unlimit(http);
        using var socket = await http.WebSockets.AcceptWebSocketAsync(new WebSocketAcceptContext { KeepAliveInterval = KeepAlive });
        var tunnel = registry.Open(identity, socket);

        // what changed between the check above and now is seen by the watch
        BridgeSignals.Raise();
        await tunnel.RunAsync(http.RequestAborted);
        return Results.Empty;
    }

    /// <summary>The app brings a stream: the visitor who waits for it gets it, and the request stays until the stream is over.</summary>
    private static async Task<IResult> PickUpAsync(HttpContext http, BridgeRegistry registry, string id)
    {
        if (!http.WebSockets.IsWebSocketRequest)
        {
            return NoWebSocket();
        }

        if (registry.PickUp(id, DeviceEndpoints.ActorOf(http).DeviceId!.Value) is not { } waiting)
        {
            return DeviceEndpoints.Error(StatusCodes.Status404NotFound, "Auf diese Verbindung wartet niemand (mehr).");
        }

        System.Net.WebSockets.WebSocket socket;
        try
        {
            BridgeEdge.Unlimit(http);
            socket = await http.WebSockets.AcceptWebSocketAsync(new WebSocketAcceptContext { KeepAliveInterval = KeepAlive });
        }
        catch (Exception exception)
        {
            registry.Fail(waiting, new IOException("The app went away while it picked the stream up.", exception));
            throw;
        }

        using (socket)
        {
            var stream = registry.Hand(waiting, socket);
            await using var gone = http.RequestAborted.Register(stream.Abort);
            await stream.Completion;
        }

        return Results.Empty;
    }

    private static IResult NoWebSocket() => DeviceEndpoints.Error(StatusCodes.Status400BadRequest, "Diese Adresse ist für WebSockets.");

    private static async ValueTask<object?> RequireAppAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        context.HttpContext.Response.Headers.CacheControl = "no-store";
        var app = DeviceEndpoints.ActorOf(context.HttpContext).App;
        return BridgeContract.Apps.Contains(app, StringComparer.Ordinal)
            ? await next(context)
            : DeviceEndpoints.Error(StatusCodes.Status403Forbidden, $"{CloudApps.NameOf(app)} kann keine Brücke haben.");
    }
}
