using System.Net;
using System.Text.RegularExpressions;
using MatCloud.Contract.Bridge;

namespace MatCloud.Core.Bridging;

/// <summary>What a host of a request is for the bridge.</summary>
public enum BridgeHost
{
    /// <summary>None of the bridge's business: MatCloud's own.</summary>
    None,

    /// <summary>The bridge domain itself.</summary>
    Domain,

    /// <summary>A host below the bridge domain.</summary>
    Below,
}

/// <summary>
/// The settings of the bridges (MatDesign docs/BRIDGE.md): the domain of <c>MATCLOUD_BRIDGE_DOMAIN</c> (empty: the whole service is off), the times and
/// limits (the tests shorten them) and the matching of host names. The own address of MatCloud always wins over the domain, so a bridge domain above or at
/// it (a home installation) never shuts MatCloud out; while no own address is known nobody can tell the two apart, and no host is a bridge (<see cref="Ready"/>).
/// </summary>
public sealed partial class BridgeSettings
{
    public const string DomainVariable = "MATCLOUD_BRIDGE_DOMAIN";

    private volatile string[] _ownHosts = [];

    /// <param name="domain">The value of <see cref="DomainVariable"/>; one that is no host name switches the service off (<see cref="InvalidDomain"/>).</param>
    /// <param name="publicUrl">MatCloud's own public address of the environment (<c>MAT_PUBLIC_URL</c>).</param>
    public BridgeSettings(string? domain, string? publicUrl = null)
    {
        var clean = NormalizeHost(domain);
        clean = clean.StartsWith("*.", StringComparison.Ordinal) ? clean[2..] : clean;
        if (clean.Length > 0)
        {
            if (clean.Length <= 200 && HostRegex().IsMatch(clean) && !IPAddress.TryParse(clean, out _))
            {
                Domain = clean;
            }
            else
            {
                InvalidDomain = domain;
            }
        }

        FixedHost = HostOf(publicUrl);
        SetOwnAddress(null);
    }

    /// <summary>The bridge domain (lower case), or null: no bridges here.</summary>
    public string? Domain { get; }

    /// <summary>A value of the variable that is no host name.</summary>
    public string? InvalidDomain { get; }

    public bool Enabled => Domain is not null;

    /// <summary>Whether there are bridges now: a domain, and an own address of MatCloud to tell its host from theirs.</summary>
    public bool Ready => Enabled && _ownHosts.Length > 0;

    private string? FixedHost { get; }

    public TimeSpan PingInterval { get; init; } = TimeSpan.FromSeconds(BridgeContract.PingSeconds);

    public TimeSpan PongTimeout { get; init; } = TimeSpan.FromSeconds(BridgeContract.PongTimeoutSeconds);

    public TimeSpan PickUpTimeout { get; init; } = TimeSpan.FromSeconds(BridgeContract.PickUpSeconds);

    /// <summary>A bridged connection on which nothing moves for so long ends.</summary>
    public TimeSpan IdleTimeout { get; init; } = TimeSpan.FromMinutes(10);

    /// <summary>A stream nobody uses goes back after this time (it counts against the limits).</summary>
    public TimeSpan PooledStreamTimeout { get; init; } = TimeSpan.FromSeconds(30);

    public int MaxStreamsPerBridge { get; init; } = 128;

    /// <summary>The streams of all bridges of one account together, so that a few accounts do not use up <see cref="MaxStreams"/>.</summary>
    public int MaxStreamsPerAccount { get; init; } = 256;

    public int MaxStreams { get; init; } = 2048;

    /// <summary>The requests of one visitor (<see cref="BridgeVisitors"/>) that run at once on one bridge: the rest of its streams is for the others.</summary>
    public int MaxRequestsPerVisitor { get; init; } = 32;

    /// <summary>The same over all bridges together.</summary>
    public int MaxRequestsPerVisitorInAll { get; init; } = 256;

    /// <summary>The requests of a visitor above these limits that may wait (as long as for a stream, <see cref="PickUpTimeout"/>): a page with many pictures asks for more at once.</summary>
    public int MaxWaitingPerVisitor { get; init; } = 128;

    [GeneratedRegex("^(?=.*[a-z])[a-z0-9]([a-z0-9-]*[a-z0-9])?(\\.[a-z0-9]([a-z0-9-]*[a-z0-9])?)*$")]
    private static partial Regex HostRegex();

    public string AddressOf(string name) => $"https://{name}.{Domain}";

    /// <summary>The own address of MatCloud an administrator set (<c>SystemService.PublicUrlAsync</c>); it counts beside <c>MAT_PUBLIC_URL</c>.</summary>
    public void SetOwnAddress(string? publicUrl)
        => _ownHosts = new[] { FixedHost, HostOf(publicUrl) }.OfType<string>().Distinct(StringComparer.Ordinal).ToArray();

    /// <summary>Whether a host (normalized) is MatCloud's own.</summary>
    public bool IsOwnHost(string host) => _ownHosts.Contains(host, StringComparer.Ordinal);

    /// <summary>
    /// What a host name is (any case, with or without the dot at the end, without the port), and the name before the bridge domain. A name with a dot in it
    /// (<c>a.b</c>) is below the domain too: no bridge has it, but it is not MatCloud either.
    /// </summary>
    public BridgeHost Match(string? host, out string name)
    {
        name = string.Empty;
        if (!Ready || Domain is null)
        {
            return BridgeHost.None;
        }

        var clean = NormalizeHost(host);
        if (clean.Length < Domain.Length || IsOwnHost(clean))
        {
            return BridgeHost.None;
        }

        if (clean == Domain)
        {
            return BridgeHost.Domain;
        }

        if (!clean.EndsWith(Domain, StringComparison.Ordinal) || clean[^(Domain.Length + 1)] != '.')
        {
            return BridgeHost.None;
        }

        name = clean[..^(Domain.Length + 1)];
        return BridgeHost.Below;
    }

    /// <summary>
    /// Whether the bridge domain and MatCloud's own host lie under the same registrable domain: then a bridged page can set cookies for MatCloud. A guess
    /// without the list of public suffixes: the last two labels, three below a country's "co", "com" ….
    /// </summary>
    public bool SharesDomainWith(string? ownHost)
        => Domain is not null && RegistrableDomain(Domain) is { } mine && mine == RegistrableDomain(NormalizeHost(ownHost));

    internal static string? RegistrableDomain(string host)
    {
        if (host.Length == 0 || IPAddress.TryParse(host, out _))
        {
            return null;
        }

        var labels = host.Split('.');
        if (labels.Length < 2)
        {
            return host == "localhost" ? null : host;
        }

        var second = labels[^1].Length == 2 && labels[^2] is "ac" or "co" or "com" or "edu" or "gob" or "gov" or "gv" or "ne" or "net" or "or" or "org";
        return string.Join('.', labels[^Math.Min(second && labels[^1].Length == 2 ? 3 : 2, labels.Length)..]);
    }

    public static string? HostOf(string? url)
        => Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Host.Length > 0 ? NormalizeHost(uri.IdnHost) : null;

    private static string NormalizeHost(string? host)
    {
        var clean = (host ?? string.Empty).Trim().ToLowerInvariant();
        return clean.EndsWith('.') ? clean[..^1] : clean;
    }
}
