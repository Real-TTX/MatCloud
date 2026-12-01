using System.Buffers.Text;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using MatCloud.Contract;
using MatCloud.Contract.Store;
using MatCloud.Core.Data;
using MatPlatform;
using Microsoft.EntityFrameworkCore;

namespace MatCloud.Core.Business;

/// <summary>The claims of a store ticket (<see cref="StoreTicketService.Create"/>); <see cref="Expires"/> = <see cref="IssuedAt"/> + 300 s.</summary>
public sealed record StoreTicketClaims(string Issuer, string Subject, string Name, string UserName, long IssuedAt, string Id)
{
    public long Expires => IssuedAt + StoreContract.TicketLifetimeSeconds;
}

/// <summary>A signing key as the administration shows it; <see cref="Unreadable"/>: an active or prepared key whose private key cannot be read.</summary>
public sealed record StoreKeyInfo(string Kid, StoreKeyState State, DateTimeOffset CreatedAt, DateTimeOffset? RetiredAt, bool Removable, bool Unreadable);

/// <summary>The keys of the store tickets for the administration: the keys, what can be done, and whether the active key cannot be read (no ticket
/// is signed until the Data Protection keys are back or a new key is made: <see cref="StoreTicketService.RegenerateKeyAsync"/>).</summary>
public sealed record StoreKeyOverview(IReadOnlyList<StoreKeyInfo> Keys, bool CanPrepare, bool CanActivate, bool CanRemoveRetired, bool ActiveUnreadable);

/// <summary>
/// The sign-in of ThixLauncher at the store of the Thix apps (thixapps.de, <see cref="StoreContract"/>): MatCloud vouches for the account of a launcher
/// device with a ticket – a compact JWS with ES256, five minutes valid – that the store checks with the public key of this MatCloud (the entry for
/// the store, <see cref="StoreEntryAsync"/>). The store never sees a device token. Tickets and private keys are never logged.
/// See ThixLauncher docs/PERSONAL-APPS.md §4 and §8.
/// </summary>
public static class StoreTicketService
{
    /// <summary>The rate limit of <see cref="StoreContract.Ticket"/>: 30 a minute per address.</summary>
    public const string RateLimitPolicy = "store-ticket";

    public const int RateLimitPerMinute = 30;

    /// <summary>The field of an outcome that is not the device's fault: the public address is missing or not https (the route answers 503).</summary>
    public const string IssuerField = "issuer";

    public const string TooManyText = "Zu viele Anfragen an die MatCloud. Bitte in einer Minute noch einmal versuchen.";
    public const string NoPublicUrlText = "Für persönliche Apps braucht die MatCloud eine öffentliche Adresse (Administration › System).";
    public const string HttpPublicUrlText = "Für persönliche Apps braucht die MatCloud eine öffentliche Adresse mit https:// (Administration › System).";
    public const string UnknownStoreText = "Diesen Store kennt die MatCloud nicht.";
    public const string OnlyLauncherText = "Nur ThixLauncher holt Anmeldungen für den Store.";
    public const string UnreadableKeyText = "Der Signaturschlüssel der MatCloud lässt sich gerade nicht lesen. Bitte später noch einmal versuchen oder die Administration fragen.";

    /// <summary>The field of an outcome while the active signing key cannot be read (the route answers 503, like <see cref="IssuerField"/>).</summary>
    public const string KeyField = "key";

    /// <summary>A ticket is at most this long (the store refuses longer ones).</summary>
    public const int MaxTicketLength = 4096;

    /// <summary>The name in a ticket is cut to this many characters.</summary>
    public const int MaxNameLength = 100;

    // ---- the issuer ----

    /// <summary>The issuer from the platform's address (<c>MAT_PUBLIC_URL</c>) before the stored one, without a trailing slash; null without both.</summary>
    public static string? Issuer(string? platformUrl, string? storedUrl)
    {
        var url = !string.IsNullOrWhiteSpace(platformUrl) ? platformUrl : storedUrl;
        return string.IsNullOrWhiteSpace(url) ? null : url.Trim().TrimEnd('/');
    }

    /// <summary>
    /// The issuer of the tickets (claim <c>iss</c>): <see cref="MatPlatformSettings.AppPublicUrl"/>, else the public address of the administration
    /// (<see cref="SystemService.PublicUrlAsync"/>) – never the address of a request – without a trailing slash. Null without both.
    /// </summary>
    public static async Task<string?> IssuerAsync(AppDbContext db, MatPlatformSettings? platform, CancellationToken ct = default)
        => Issuer(platform?.AppPublicUrl, platform?.AppPublicUrl is { Length: > 0 } ? null : await SystemService.PublicUrlAsync(db, ct));

    /// <summary>Why <paramref name="issuer"/> cannot sign tickets (German, for the device and the administration), or null when it is an https address.</summary>
    public static string? IssuerProblem(string? issuer)
    {
        if (issuer is null || !Uri.TryCreate(issuer, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            return NoPublicUrlText;
        }

        return uri.Scheme == Uri.UriSchemeHttps && issuer.StartsWith("https://", StringComparison.Ordinal) ? null : HttpPublicUrlText;
    }

    // ---- the ticket ----

    /// <summary>
    /// A ticket for the account of a launcher device: only a device of <see cref="CloudApps.Launcher"/> (else <see cref="NotAllowedException"/>, 403),
    /// the audience must be <see cref="StoreContract.Audience"/> (else a failure at <c>audience</c>, 400), the issuer an https address (else a
    /// failure at <see cref="IssuerField"/>, 503), the active key readable (else a failure at <see cref="KeyField"/>, 503).
    /// </summary>
    public static async Task<Outcome<StoreTicket>> IssueAsync(
        AppDbContext db, Actor actor, StoreSigningKeys keys, MatPlatformSettings? platform, StoreTicketRequest? request, CancellationToken ct = default)
    {
        if (actor.DeviceId is null || actor.App != CloudApps.Launcher)
        {
            throw new NotAllowedException(OnlyLauncherText);
        }

        if (request?.Audience != StoreContract.Audience)
        {
            return Outcome<StoreTicket>.Fail(UnknownStoreText, "audience");
        }

        var issuer = await IssuerAsync(db, platform, ct);
        if (IssuerProblem(issuer) is { } problem)
        {
            return Outcome<StoreTicket>.Fail(problem, IssuerField);
        }

        var user = await db.Users.AsNoTracking().Where(u => u.Id == actor.UserId && u.IsActive)
            .Select(u => new { u.Id, u.UserName, u.DisplayName })
            .FirstOrDefaultAsync(ct);
        if (user is null)
        {
            return Outcome<StoreTicket>.Missing();
        }

        var installation = await StoreSigningKeys.InstallationAsync(db, ct);
        if (await keys.ActiveAsync(db, ct) is not { } active)
        {
            return Outcome<StoreTicket>.Fail(UnreadableKeyText, KeyField);
        }

        var (key, signer) = active;
        using (signer)
        {
            var claims = new StoreTicketClaims(issuer!, Subject(installation, user.Id), NameOf(user.DisplayName, user.UserName), user.UserName,
                DateTimeOffset.UtcNow.ToUnixTimeSeconds(), Guid.NewGuid().ToString("N"));
            var ticket = Create(key.Kid, signer, claims);
            return Outcome<StoreTicket>.Success(new StoreTicket(ticket, DateTimeOffset.FromUnixTimeSeconds(claims.Expires), claims.Issuer));
        }
    }

    /// <summary>The account for the store (claim <c>sub</c>): <c>&lt;installation&gt;:&lt;user id&gt;</c>.</summary>
    public static string Subject(string installation, long userId) => installation + ":" + userId.ToString(CultureInfo.InvariantCulture);

    /// <summary>The name in a ticket: the display name, else the user name, at most <see cref="MaxNameLength"/> characters.</summary>
    public static string NameOf(string? displayName, string userName)
    {
        var name = string.IsNullOrWhiteSpace(displayName) ? userName : displayName.Trim();
        if (name.Length <= MaxNameLength)
        {
            return name;
        }

        var cut = char.IsHighSurrogate(name[MaxNameLength - 1]) ? MaxNameLength - 1 : MaxNameLength;
        return name[..cut];
    }

    /// <summary>
    /// The compact JWS of a ticket: header <c>{"alg":"ES256","kid":…,"typ":"JWT"}</c>, the claims in the order of the contract
    /// (<c>iss, aud, sub, name, preferred_username, iat, exp, jti</c>), signed with ES256 over <c>header.payload</c> (IEEE P1363, 64 bytes),
    /// every part base64url without padding.
    /// </summary>
    public static string Create(string kid, ECDsa signer, StoreTicketClaims claims)
    {
        var header = StoreJwk.Write(writer =>
        {
            writer.WriteStartObject();
            writer.WriteString("alg", StoreContract.Algorithm);
            writer.WriteString("kid", kid);
            writer.WriteString("typ", "JWT");
            writer.WriteEndObject();
        });
        var payload = StoreJwk.Write(writer =>
        {
            writer.WriteStartObject();
            writer.WriteString("iss", claims.Issuer);
            writer.WriteString("aud", StoreContract.Audience);
            writer.WriteString("sub", claims.Subject);
            writer.WriteString("name", claims.Name);
            writer.WriteString("preferred_username", claims.UserName);
            writer.WriteNumber("iat", claims.IssuedAt);
            writer.WriteNumber("exp", claims.Expires);
            writer.WriteString("jti", claims.Id);
            writer.WriteEndObject();
        });

        var signingInput = Base64Url.EncodeToString(Encoding.UTF8.GetBytes(header)) + "." + Base64Url.EncodeToString(Encoding.UTF8.GetBytes(payload));
        var signature = signer.SignData(Encoding.ASCII.GetBytes(signingInput), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return signingInput + "." + Base64Url.EncodeToString(signature);
    }

    // ---- the published keys ----

    /// <summary>The JSON Web Key Set of <see cref="StoreContract.Keys"/>: every key that is prepared, active or retired; never a private part. Makes no key.</summary>
    public static async Task<string> KeySetAsync(AppDbContext db, CancellationToken ct = default)
        => StoreJwk.KeySet(await StoreSigningKeys.ReadAsync(db, ct));

    // ---- the administration ----

    /// <summary>The keys for the administration (an active one is made at this first need).</summary>
    public static async Task<StoreKeyOverview> KeysAsync(AppDbContext db, Actor actor, StoreSigningKeys keys, CancellationToken ct = default)
    {
        UserService.RequireAdmin(actor);
        var all = await keys.EnsureAsync(db, ct);
        var now = DateTimeOffset.UtcNow;
        var infos = StoreJwk.Published(all)
            .Select(k => new StoreKeyInfo(k.Kid, k.State, k.CreatedAt, k.RetiredAt, StoreSigningKeys.IsRemovable(k, now),
                k.State != StoreKeyState.Retired && !keys.IsReadable(k)))
            .ToList();
        return new StoreKeyOverview(
            infos,
            !infos.Any(k => k.State == StoreKeyState.Next) && infos.Count < StoreJwk.MaxKeys,
            infos.Any(k => k.State == StoreKeyState.Next),
            infos.Any(k => k.Removable),
            infos.Any(k => k.State == StoreKeyState.Active && k.Unreadable));
    }

    /// <summary>
    /// The entry for the store – <c>{"issuer":"…","keys":[…]}</c>, to copy into the setting "Vertrauenswürdige MatClouds" of thix-store – or a
    /// failure at <see cref="IssuerField"/> while the issuer is not an https address.
    /// </summary>
    public static async Task<Outcome<string>> StoreEntryAsync(AppDbContext db, Actor actor, StoreSigningKeys keys, MatPlatformSettings? platform, CancellationToken ct = default)
    {
        UserService.RequireAdmin(actor);
        var issuer = await IssuerAsync(db, platform, ct);
        if (IssuerProblem(issuer) is { } problem)
        {
            return Outcome<string>.Fail(problem, IssuerField);
        }

        return Outcome<string>.Success(StoreJwk.StoreEntry(issuer!, await keys.EnsureAsync(db, ct)));
    }

    /// <summary>"Neuen Schlüssel vorbereiten": a key that is published but does not sign yet (at most one).</summary>
    public static async Task<Outcome> PrepareKeyAsync(AppDbContext db, Actor actor, StoreSigningKeys keys, CancellationToken ct = default)
    {
        UserService.RequireAdmin(actor);
        var fresh = keys.Create(StoreKeyState.Next, DateTimeOffset.UtcNow);
        return await keys.ChangeAsync(db, all => StoreSigningKeys.Prepared(all, fresh), ct);
    }

    /// <summary>"Vorbereiteten Schlüssel aktivieren": the prepared key signs from now on, the active one is retired without its private key.</summary>
    public static async Task<Outcome> ActivateKeyAsync(AppDbContext db, Actor actor, StoreSigningKeys keys, CancellationToken ct = default)
    {
        UserService.RequireAdmin(actor);
        return await keys.ChangeAsync(db, all => StoreSigningKeys.Activated(all, DateTimeOffset.UtcNow), ct);
    }

    /// <summary>"Ausgemusterte Schlüssel entfernen": the retired keys go, each 10 minutes after it was retired at the earliest.</summary>
    public static async Task<Outcome> RemoveRetiredKeysAsync(AppDbContext db, Actor actor, StoreSigningKeys keys, CancellationToken ct = default)
    {
        UserService.RequireAdmin(actor);
        return await keys.ChangeAsync(db, all => StoreSigningKeys.WithoutRetired(all, DateTimeOffset.UtcNow), ct);
    }

    /// <summary>
    /// "Neuen Schlüssel erzeugen" – only while the active key cannot be read (the Data Protection keys are lost for good): the unreadable keys are
    /// retired, a new one signs at once; then the entry in the store must be replaced.
    /// </summary>
    public static async Task<Outcome> RegenerateKeyAsync(AppDbContext db, Actor actor, StoreSigningKeys keys, CancellationToken ct = default)
    {
        UserService.RequireAdmin(actor);
        var now = DateTimeOffset.UtcNow;
        var fresh = keys.Create(StoreKeyState.Active, now);
        return await keys.ChangeAsync(db, all => StoreSigningKeys.Regenerated(all, keys.IsReadable, fresh, now), ct);
    }
}
