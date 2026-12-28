using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Primitives;
using Yarp.ReverseProxy.Forwarder;

namespace MatCloud.Core.Bridging;

/// <summary>
/// The front of the bridges, directly behind UseForwardedHeaders and before anything else of MatCloud: a request for a host below the bridge domain is
/// forwarded to the app of that name and never goes on, whatever its path. A name nobody has and one that is offline get the same page (502), so the names
/// cannot be listed; the bridge domain itself is 404. MatCloud asks the visitor for nothing and logs nothing of the request.
/// </summary>
public sealed class BridgeEdge(RequestDelegate next, BridgeSettings settings, BridgeRegistry registry, BridgeVisitors visitors, IHttpForwarder forwarder)
{
    // only the pool of the tunnel's client sees it: the connections of that client are the streams of the bridge
    private const string Destination = "http://bridge/";

    private readonly ForwarderRequestConfig _config = new()
    {
        ActivityTimeout = settings.IdleTimeout,
        Version = HttpVersion.Version11,
        VersionPolicy = HttpVersionPolicy.RequestVersionExact,
    };

    public Task InvokeAsync(HttpContext context)
    {
        // the host the request came with counts first: a page of a bridge may send X-Forwarded-Host with its own requests and would reach MatCloud
        var name = string.Empty;
        var host = context.Items[BridgeStartupFilter.HostItem] is HostString raw ? settings.Match(raw.Host, out name) : BridgeHost.None;
        if (host == BridgeHost.None)
        {
            host = settings.Match(context.Request.Host.Host, out name);
        }

        return host switch
        {
            BridgeHost.None => next(context),
            BridgeHost.Domain => AnswerAsync(context, StatusCodes.Status404NotFound, "Hier ist nichts", "Diese Adresse gibt es nicht."),
            _ => ForwardAsync(context, name),
        };
    }

    private async Task ForwardAsync(HttpContext context, string name)
    {
        if (!registry.IsConnected(name))
        {
            await OfflineAsync(context, StatusCodes.Status502BadGateway);
            return;
        }

        using var place = await visitors.EnterAsync(name, context.Connection.RemoteIpAddress, context.RequestAborted);
        if (place is null)
        {
            await BusyAsync(context);
            return;
        }

        // after the wait: the tunnel may be another one by now
        if (registry.Find(name) is not { } tunnel)
        {
            await OfflineAsync(context, StatusCodes.Status502BadGateway);
            return;
        }

        Unlimit(context, body: IsUpgrade(context));
        var port = context.Request.Host.Port;
        var publicHost = $"{name}.{settings.Domain}" + (port is null ? string.Empty : ":" + port.Value.ToString(CultureInfo.InvariantCulture));
        BridgeStartupFilter.KeepHeadersOfTheApp(context);
        var error = await forwarder.SendAsync(context, Destination, tunnel.Client, _config, new BridgeTransformer(publicHost), context.RequestAborted);
        if (error == ForwarderError.None || context.Response.HasStarted || context.RequestAborted.IsCancellationRequested)
        {
            return;
        }

        // the body of the visitor broke off or came too slowly: that is not the app's fault, the status (400, 408) says so
        if (error == ForwarderError.RequestBodyClient && context.Response.StatusCode is >= 400 and < 500)
        {
            return;
        }

        if (IsBusy(context.Features.Get<IForwarderErrorFeature>()?.Exception))
        {
            context.Response.Clear();
            await BusyAsync(context);
            return;
        }

        context.Response.Clear();
        await OfflineAsync(context, error == ForwarderError.RequestTimedOut ? StatusCodes.Status504GatewayTimeout : StatusCodes.Status502BadGateway);
    }

    /// <summary>
    /// No limit of MatCloud for what goes through: the size is the app's business, and a film that is paused or a slow line at home is no attack
    /// (<see cref="BridgeSettings.IdleTimeout"/> ends what stands still). Only the body of a request keeps the lowest rate of Kestrel, which does not count
    /// while the app reads slowly: else a visitor holds streams for nothing. <paramref name="body"/>: without it too, for a WebSocket.
    /// </summary>
    internal static void Unlimit(HttpContext context, bool body = true)
    {
        if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } size)
        {
            size.MaxRequestBodySize = null;
        }

        if (body && context.Features.Get<Microsoft.AspNetCore.Server.Kestrel.Core.Features.IHttpMinRequestBodyDataRateFeature>() is { } request)
        {
            request.MinDataRate = null;
        }

        if (context.Features.Get<Microsoft.AspNetCore.Server.Kestrel.Core.Features.IHttpMinResponseDataRateFeature>() is { } response)
        {
            response.MinDataRate = null;
        }
    }

    private static bool IsUpgrade(HttpContext context)
        => context.Features.Get<IHttpUpgradeFeature>()?.IsUpgradableRequest == true || context.Features.Get<IHttpExtendedConnectFeature>()?.IsExtendedConnect == true;

    private static bool IsBusy(Exception? exception)
    {
        for (var e = exception; e is not null; e = e.InnerException)
        {
            if (e is BridgeBusyException)
            {
                return true;
            }
        }

        return false;
    }

    private static Task BusyAsync(HttpContext context)
    {
        context.Response.Headers.RetryAfter = "5";
        return AnswerAsync(context, StatusCodes.Status503ServiceUnavailable, "Gerade zu viel los", "Bitte in ein paar Sekunden noch einmal versuchen.");
    }

    private static Task OfflineAsync(HttpContext context, int status)
        => AnswerAsync(context, status, "Gerade nicht erreichbar", "Bitte später noch einmal versuchen.");

    /// <summary>The look of the page is written into it: nothing of MatCloud's files is served under a bridged host.</summary>
    private const string Style = "body{margin:0;min-height:100vh;display:grid;place-content:center;padding:1.5rem;box-sizing:border-box;text-align:center;"
        + "font:1rem/1.5 system-ui,sans-serif;color:#1b1f24;background:#eef2f6}h1{font-size:1.5rem;margin:0 0 .5rem}p{margin:0;color:#4b5563}"
        + "@media (prefers-color-scheme:dark){body{color:#e8ecf1;background:#14181d}p{color:#a9b3bf}}";

    private static async Task AnswerAsync(HttpContext context, int status, string title, string text)
    {
        var page = Encoding.UTF8.GetBytes(
            $"<!DOCTYPE html>\n<html lang=\"de\">\n<head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\"><title>{title}</title><style>{Style}</style></head>\n" +
            $"<body><h1>{title}</h1><p>{text}</p></body>\n</html>\n");
        var response = context.Response;
        response.StatusCode = status;
        response.ContentType = "text/html; charset=utf-8";
        response.ContentLength = page.Length;
        response.Headers.CacheControl = "no-store";
        response.Headers["X-Robots-Tag"] = "noindex";
        if (!HttpMethods.IsHead(context.Request.Method))
        {
            await response.Body.WriteAsync(page, context.RequestAborted);
        }
    }
}

/// <summary>
/// The headers of a bridged request: who the visitor is and which address they opened comes from MatCloud with one value each, never from the visitor; the
/// app gets its public host. In the answer a cookie loses its <c>Domain</c>, so it stays with this one bridge.
/// </summary>
internal sealed class BridgeTransformer(string publicHost) : HttpTransformer
{
    public override async ValueTask TransformRequestAsync(HttpContext httpContext, HttpRequestMessage proxyRequest, string destinationPrefix, CancellationToken cancellationToken)
    {
        await base.TransformRequestAsync(httpContext, proxyRequest, destinationPrefix, cancellationToken);
        foreach (var name in httpContext.Request.Headers.Keys.Where(IsAboutTheVisitor))
        {
            proxyRequest.Headers.Remove(name);
        }

        proxyRequest.Headers.Host = publicHost;
        if (httpContext.Connection.RemoteIpAddress is { } address)
        {
            proxyRequest.Headers.TryAddWithoutValidation("X-Forwarded-For", (address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address).ToString());
        }

        proxyRequest.Headers.TryAddWithoutValidation("X-Forwarded-Proto", httpContext.Request.Scheme);
        proxyRequest.Headers.TryAddWithoutValidation("X-Forwarded-Host", publicHost);
    }

    public override async ValueTask<bool> TransformResponseAsync(HttpContext httpContext, HttpResponseMessage? proxyResponse, CancellationToken cancellationToken)
    {
        var forward = await base.TransformResponseAsync(httpContext, proxyResponse, cancellationToken);
        var headers = httpContext.Response.Headers;
        if (headers.SetCookie is { Count: > 0 } cookies)
        {
            headers.SetCookie = new StringValues([.. cookies.Select(WithoutDomain)]);
        }

        return forward;
    }

    /// <summary>What a proxy says about a visitor (X-Original-*: what UseForwardedHeaders leaves of it).</summary>
    internal static bool IsAboutTheVisitor(string header)
        => header.StartsWith("X-Forwarded-", StringComparison.OrdinalIgnoreCase) || header.StartsWith("X-Original-", StringComparison.OrdinalIgnoreCase)
           || header.Equals("Forwarded", StringComparison.OrdinalIgnoreCase) || header.Equals("X-Real-IP", StringComparison.OrdinalIgnoreCase);

    internal static string? WithoutDomain(string? cookie)
    {
        if (cookie is null || !cookie.Contains("domain", StringComparison.OrdinalIgnoreCase))
        {
            return cookie;
        }

        var parts = cookie.Split(';');
        return string.Join(';', parts.Where((part, i) => i == 0 || !part.Split('=', 2)[0].Trim().Equals("domain", StringComparison.OrdinalIgnoreCase)));
    }
}

/// <summary>
/// Stands before everything else of the pipeline, also before the filters of MatPlatform: notes the host the request came with (before UseForwardedHeaders
/// changes it) and has the last word on the headers of a bridged answer – MatPlatform's <c>MAT_FRAME_ANCESTORS</c> writes MatCloud's policy into every
/// answer, and that one is not MatCloud's. (Callbacks of OnStarting run last registered first.)
/// </summary>
internal sealed class BridgeStartupFilter(BridgeSettings settings) : IStartupFilter
{
    public const string HostItem = "MatCloud.Bridge.Host";
    private const string HeadersItem = "MatCloud.Bridge.Headers";

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
        => app =>
        {
            if (settings.Enabled)
            {
                app.Use((context, following) =>
                {
                    context.Items[HostItem] = context.Request.Host;
                    context.Response.OnStarting(() =>
                    {
                        if (context.Items[HeadersItem] is ValueTuple<StringValues, StringValues> own)
                        {
                            context.Response.Headers.ContentSecurityPolicy = own.Item1;
                            context.Response.Headers.XFrameOptions = own.Item2;
                        }

                        return Task.CompletedTask;
                    });
                    return following(context);
                });
            }

            next(app);
        };

    /// <summary>Remembers, when the answer starts, the framing headers as the app sent them.</summary>
    public static void KeepHeadersOfTheApp(HttpContext context)
        => context.Response.OnStarting(() =>
        {
            context.Items[HeadersItem] = (context.Response.Headers.ContentSecurityPolicy, context.Response.Headers.XFrameOptions);
            return Task.CompletedTask;
        });
}
