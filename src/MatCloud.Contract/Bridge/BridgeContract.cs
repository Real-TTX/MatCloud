namespace MatCloud.Contract.Bridge;

/// <summary>
/// The bridge (contract 1.46.0, MatDesign docs/BRIDGE.md): an app on a server at home becomes reachable at <c>https://&lt;name&gt;.&lt;bridge domain&gt;</c>
/// through MatCloud. The app opens every connection itself: one control WebSocket (<see cref="Tunnel"/>) that stays, and one stream WebSocket
/// (<see cref="Stream"/>) per HTTP/1.1 connection MatCloud asks for. Only the apps of <see cref="Apps"/> may have one (others 403), and only an
/// administrator or an account an administrator allowed it (<see cref="BridgeStatus.Available"/>).
/// </summary>
public static class BridgeContract
{
    /// <summary>
    /// GET: the bridge of this device (<see cref="BridgeStatus"/>). PUT <see cref="BridgeRequest"/>: takes the name for this device, or renames its bridge
    /// (the tunnel ends then: the app opens it again) → <see cref="BridgeStatus"/>; 400 <c>field name</c> (the rules), 409 <c>field name</c> (taken), 403
    /// (not available, limit). DELETE: the bridge of this device ends, the tunnel closes (204, also without a bridge).
    /// </summary>
    public const string Bridge = "/api/v1/bridge";

    /// <summary>GET as a WebSocket: the control connection. 401, 403, 409 when the device has no bridge.</summary>
    public const string Tunnel = "/api/v1/bridge/tunnel";

    /// <summary>GET as a WebSocket: the stream the server asked for with <see cref="BridgeMessage.Open"/>. 404 when nobody waits for the id or it is another device's.</summary>
    public static string Stream(string id) => Tunnel + "/" + Uri.EscapeDataString(id);

    /// <summary>The apps that may have a bridge.</summary>
    public static readonly IReadOnlyList<string> Apps = [CloudApps.MatDriveServer, CloudApps.MatFileServer];

    public const int MinNameLength = 3;

    public const int MaxNameLength = 40;

    /// <summary>Bridges per account.</summary>
    public const int MaxPerAccount = 5;

    /// <summary>A name given back stays with its account for so long; another account gets it only afterwards.</summary>
    public const int HoldDays = 365;

    /// <summary>The server sends <see cref="BridgeMessage.Ping"/> this often.</summary>
    public const int PingSeconds = 30;

    /// <summary>Without a <see cref="BridgeMessage.Pong"/> for so long the server ends the control connection.</summary>
    public const int PongTimeoutSeconds = 90;

    /// <summary>Without any message for so long the app ends the control connection and opens a new one.</summary>
    public const int SilenceSeconds = 100;

    /// <summary>A stream that is not picked up within this time fails.</summary>
    public const int PickUpSeconds = 10;

    /// <summary>Names nobody gets: they look like an address of the operator.</summary>
    public static readonly IReadOnlySet<string> ReservedNames = new HashSet<string>(StringComparer.Ordinal)
    {
        "abuse", "account", "accounts", "admin", "administrator", "api", "app", "apps", "auth", "autoconfig", "autodiscover", "billing", "bridge", "cdn", "cloud",
        "dns", "ftp", "help", "home", "hostmaster", "identity", "imap", "info", "konto", "localhost", "login", "mail", "matcloud", "matdrive", "matfile",
        "matidentity", "matos", "mattiverse", "matthix", "mta-sts", "news", "noreply", "ns1", "ns2", "payment", "pop", "pop3", "postmaster", "register",
        "registrieren", "root", "secure", "security", "shop", "smtp", "sso", "static", "status", "store", "support", "system", "test", "webmail", "webmaster",
        "wpad", "www",
    };

    /// <summary>The name as it is stored: without spaces around it, lower case.</summary>
    public static string NormalizeName(string? name) => (name ?? string.Empty).Trim().ToLowerInvariant();

    /// <summary>
    /// Whether a normalized name follows the rules: 3 to 40 characters a–z, 0–9 and "-", no dash at either end and no "--" at the third and fourth place
    /// (that is where "xn--" is). Whether it is reserved or taken is another question.
    /// </summary>
    public static bool IsValidName(string? name)
        => name is { Length: >= MinNameLength and <= MaxNameLength }
           && name.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-')
           && name[0] != '-' && name[^1] != '-'
           && !(name.Length >= 4 && name[2] == '-' && name[3] == '-');
}

/// <summary>
/// The bridge of the asking device. <see cref="Available"/> false: there is none to be had (no domain, or the account may not), <see cref="Reason"/> says
/// why (German). <see cref="Name"/> and <see cref="Address"/> (<c>https://name.domain</c>) are null while the device has no bridge.
/// </summary>
public sealed record BridgeStatus(bool Available, string? Domain = null, string? Name = null, string? Address = null, bool Connected = false, string? Reason = null);

/// <summary>The name a device wants for its bridge.</summary>
public sealed record BridgeRequest(string? Name);

/// <summary>
/// A text message of the control connection (JSON). The server sends <see cref="Ping"/> and <see cref="Open"/> (with <see cref="Id"/>: 32 hex digits), the
/// app <see cref="Pong"/>. Both ignore a type they do not know.
/// </summary>
public sealed record BridgeMessage(string Type, string? Id = null)
{
    public const string Ping = "ping";

    public const string Pong = "pong";

    public const string Open = "open";

    /// <summary>The longest message (bytes).</summary>
    public const int MaxBytes = 4096;
}
