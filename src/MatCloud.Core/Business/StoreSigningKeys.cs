using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using MatCloud.Core.Data;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace MatCloud.Core.Business;

/// <summary>Where a signing key of the store tickets stands: <see cref="Next"/> is published but does not sign yet, <see cref="Active"/> signs,
/// <see cref="Retired"/> is still published (tickets it signed live for minutes) and has no private key any more.</summary>
public enum StoreKeyState
{
    Next,
    Active,
    Retired,
}

/// <summary>
/// One signing key of the store tickets as it is stored: one <see cref="SystemSetting"/> per key under <c>Store.SigningKey.&lt;kid&gt;</c>, the value
/// <c>{ "state", "createdAt", "retiredAt"?, "x", "y", "privateKey"? }</c> (MatLauncher docs/PERSONAL-APPS.md §4.2). <see cref="PrivateKey"/> is the
/// PKCS#8 of the key, protected with Data Protection, Base64; a retired key has none.
/// </summary>
public sealed record StoreSigningKey(string Kid, StoreKeyState State, DateTimeOffset CreatedAt, DateTimeOffset? RetiredAt, string X, string Y, string? PrivateKey)
{
    public const string SettingPrefix = "Store.SigningKey.";

    public string SettingKey => SettingPrefix + Kid;

    /// <summary>The key retired now: still published, without its private key.</summary>
    public StoreSigningKey Retire(DateTimeOffset now) => this with { State = StoreKeyState.Retired, RetiredAt = now, PrivateKey = null };

    /// <summary>The value of its <see cref="SystemSetting"/> (JSON, well below 2000 characters).</summary>
    public string ToValue()
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("state", StateText(State));
            writer.WriteString("createdAt", CreatedAt.ToUniversalTime());
            if (RetiredAt is { } retired)
            {
                writer.WriteString("retiredAt", retired.ToUniversalTime());
            }

            writer.WriteString("x", X);
            writer.WriteString("y", Y);
            if (PrivateKey is { Length: > 0 } privateKey)
            {
                writer.WriteString("privateKey", privateKey);
            }

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    /// <summary>The key of a stored setting, or null when the row is not one or cannot be read (then it is left alone and not published).</summary>
    public static StoreSigningKey? Parse(string settingKey, string value)
    {
        if (!settingKey.StartsWith(SettingPrefix, StringComparison.Ordinal))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(value);
            var root = document.RootElement;
            var kid = settingKey[SettingPrefix.Length..];
            var x = root.GetProperty("x").GetString() ?? string.Empty;
            var y = root.GetProperty("y").GetString() ?? string.Empty;
            StoreKeyState? state = root.GetProperty("state").GetString() switch
            {
                "next" => StoreKeyState.Next,
                "active" => StoreKeyState.Active,
                "retired" => StoreKeyState.Retired,
                _ => null,
            };
            if (state is null || !StoreJwk.IsCoordinate(x) || !StoreJwk.IsCoordinate(y) || StoreJwk.Thumbprint(x, y) != kid)
            {
                return null;
            }

            DateTimeOffset? retiredAt = root.TryGetProperty("retiredAt", out var retired) && retired.ValueKind == JsonValueKind.String ? retired.GetDateTimeOffset() : null;
            var privateKey = root.TryGetProperty("privateKey", out var key) && key.ValueKind == JsonValueKind.String ? key.GetString() : null;
            return new StoreSigningKey(kid, state.Value, root.GetProperty("createdAt").GetDateTimeOffset(), retiredAt, x, y, privateKey);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    public static string StateText(StoreKeyState state) => state switch
    {
        StoreKeyState.Next => "next",
        StoreKeyState.Active => "active",
        _ => "retired",
    };
}

/// <summary>The JSON Web Keys of the store tickets (RFC 7517/7518/7638): thumbprints, the key set and the entry for the store.</summary>
public static class StoreJwk
{
    private static readonly JsonWriterOptions Compact = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>The <c>kid</c>: the JWK thumbprint of RFC 7638, SHA-256 over exactly <c>{"crv":"P-256","kty":"EC","x":"…","y":"…"}</c>, base64url.</summary>
    public static string Thumbprint(string x, string y)
        => Base64Url.EncodeToString(SHA256.HashData(Encoding.UTF8.GetBytes($"{{\"crv\":\"P-256\",\"kty\":\"EC\",\"x\":\"{x}\",\"y\":\"{y}\"}}")));

    /// <summary>A coordinate of P-256 in base64url without padding: exactly 32 bytes.</summary>
    public static bool IsCoordinate(string value)
    {
        if (value.Length != 43 || value.Contains('='))
        {
            return false;
        }

        Span<byte> bytes = stackalloc byte[33];
        return Base64Url.TryDecodeFromChars(value, bytes, out var written) && written == 32;
    }

    /// <summary>The public keys as a JSON Web Key Set: <c>{"keys":[…]}</c>, never a private part.</summary>
    public static string KeySet(IEnumerable<StoreSigningKey> keys) => Write(writer =>
    {
        writer.WriteStartObject();
        WriteKeys(writer, keys);
        writer.WriteEndObject();
    });

    /// <summary>The entry for the store (the setting "Vertrauenswürdige MatClouds" of thix-store): <c>{"issuer":"…","keys":[…]}</c>.</summary>
    public static string StoreEntry(string issuer, IEnumerable<StoreSigningKey> keys) => Write(writer =>
    {
        writer.WriteStartObject();
        writer.WriteString("issuer", issuer);
        WriteKeys(writer, keys);
        writer.WriteEndObject();
    });

    /// <summary>The published keys in the order people read them: the active one, the prepared one, then the retired ones, newest first.</summary>
    public static IEnumerable<StoreSigningKey> Published(IEnumerable<StoreSigningKey> keys)
        => keys.OrderBy(k => k.State switch { StoreKeyState.Active => 0, StoreKeyState.Next => 1, _ => 2 }).ThenByDescending(k => k.CreatedAt);

    /// <summary>
    /// At most this many keys are published: the store refuses an entry with more – and with it its whole setting "Vertrauenswürdige MatClouds"
    /// (thix-store, MatLauncher docs/PERSONAL-APPS.md §5.1). <see cref="StoreSigningKeys.Prepared"/> refuses a key beyond it; should there still be
    /// more (keys made anew), the oldest retired ones are left out.
    /// </summary>
    public const int MaxKeys = 5;

    private static void WriteKeys(Utf8JsonWriter writer, IEnumerable<StoreSigningKey> keys)
    {
        writer.WriteStartArray("keys");
        foreach (var key in Published(keys).Take(MaxKeys))
        {
            writer.WriteStartObject();
            writer.WriteString("kty", "EC");
            writer.WriteString("crv", "P-256");
            writer.WriteString("x", key.X);
            writer.WriteString("y", key.Y);
            writer.WriteString("kid", key.Kid);
            writer.WriteString("use", "sig");
            writer.WriteString("alg", "ES256");
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    internal static string Write(Action<Utf8JsonWriter> write)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, Compact))
        {
            write(writer);
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }
}

/// <summary>
/// The signing keys of the store tickets (a singleton, like <c>CalendarKeys</c>): ECDSA P-256 keys in <see cref="SystemSetting"/> rows (one per key,
/// <see cref="StoreSigningKey"/>), the private key protected with Data Protection (purpose <see cref="Purpose"/>, the keys of the data folder like the
/// cookie), and the installation id of this MatCloud (<see cref="InstallationKey"/>). Exactly one key signs (<see cref="StoreKeyState.Active"/>); a
/// missing one is made at the first need under a lock, then read again. An active key whose private key cannot be read is never retired on its own
/// (a key ring that failed to load once would cost the key for good): the tickets are refused (503) until the Data Protection keys are back or an
/// administrator makes a new key (<see cref="Regenerated"/>). The rules of a change are pure functions (<see cref="Tidy"/>, <see cref="Prepared"/>,
/// <see cref="Activated"/>, <see cref="WithoutRetired"/>, <see cref="Regenerated"/>) so they are tested without a database. Never logs a private key.
/// </summary>
public sealed class StoreSigningKeys(IDataProtectionProvider protection, ILogger<StoreSigningKeys> logger)
{
    public const string Purpose = "MatCloud.Store.SigningKey";
    public const string InstallationKey = "Store.Installation";

    /// <summary>Why no further key can be prepared: the store takes at most <see cref="StoreJwk.MaxKeys"/>.</summary>
    public const string TooManyKeysText = "Der Store nimmt höchstens 5 Schlüssel je MatCloud an. Erst die ausgemusterten Schlüssel entfernen.";

    /// <summary>A retired key can be removed this long after it was retired (tickets live 5 minutes).</summary>
    public static readonly TimeSpan RetiredGrace = TimeSpan.FromMinutes(10);

    private readonly IDataProtector _protector = protection.CreateProtector(Purpose);
    private readonly SemaphoreSlim _lock = new(1, 1);

    // the kid whose unreadable private key was logged last (logged once, not with every ticket)
    private volatile string? _reportedUnreadable;

    // ---- the pure rules ----

    /// <summary>
    /// Brings the keys into order: of several active keys one stays active – the first one made whose private key can be read
    /// (<paramref name="readable"/>), else the first one made – and the others are retired; the same for several prepared keys; a retired key keeps
    /// no private key. A single active or prepared key stays as it is even when it cannot be read: a failure to read may pass (see the class).
    /// Makes no key.
    /// </summary>
    public static IReadOnlyList<StoreSigningKey> Tidy(IReadOnlyList<StoreSigningKey> keys, Func<StoreSigningKey, bool> readable, DateTimeOffset now)
    {
        var ordered = keys.OrderBy(k => k.CreatedAt).ThenBy(k => k.Kid, StringComparer.Ordinal).ToList();
        var keep = new HashSet<string>(StringComparer.Ordinal);
        foreach (var state in new[] { StoreKeyState.Active, StoreKeyState.Next })
        {
            var candidates = ordered.Where(k => k.State == state).ToList();
            var kept = candidates.Count > 1 ? candidates.FirstOrDefault(readable) ?? candidates[0] : candidates.FirstOrDefault();
            if (kept is not null)
            {
                keep.Add(kept.Kid);
            }
        }

        return ordered.Select(key => key.State switch
        {
            StoreKeyState.Active or StoreKeyState.Next when keep.Contains(key.Kid) => key,
            StoreKeyState.Active or StoreKeyState.Next => key.Retire(now),
            _ => key.PrivateKey is null ? key : key with { PrivateKey = null },
        }).ToList();
    }

    /// <summary>"Neuen Schlüssel vorbereiten": <paramref name="fresh"/> joins as the prepared key – at most one, and never beyond
    /// <see cref="StoreJwk.MaxKeys"/> keys (the store would refuse the entry).</summary>
    public static Outcome<IReadOnlyList<StoreSigningKey>> Prepared(IReadOnlyList<StoreSigningKey> keys, StoreSigningKey fresh)
    {
        if (keys.Any(k => k.State == StoreKeyState.Next))
        {
            return Outcome<IReadOnlyList<StoreSigningKey>>.Fail("Es gibt schon einen vorbereiteten Schlüssel. Erst ihn aktivieren.");
        }

        if (keys.Count >= StoreJwk.MaxKeys)
        {
            return Outcome<IReadOnlyList<StoreSigningKey>>.Fail(TooManyKeysText);
        }

        return Outcome<IReadOnlyList<StoreSigningKey>>.Success([.. keys, fresh with { State = StoreKeyState.Next, RetiredAt = null }]);
    }

    /// <summary>
    /// "Neuen Schlüssel erzeugen" – only while the active key cannot be read (<paramref name="readable"/>): every active or prepared key that cannot
    /// be read is retired, <paramref name="fresh"/> signs from now on. Removable retired keys (<see cref="IsRemovable"/>) go, oldest first, as far as
    /// needed to stay within <see cref="StoreJwk.MaxKeys"/>.
    /// </summary>
    public static Outcome<IReadOnlyList<StoreSigningKey>> Regenerated(
        IReadOnlyList<StoreSigningKey> keys, Func<StoreSigningKey, bool> readable, StoreSigningKey fresh, DateTimeOffset now)
    {
        if (keys.Any(k => k.State == StoreKeyState.Active && readable(k)))
        {
            return Outcome<IReadOnlyList<StoreSigningKey>>.Fail("Der aktive Schlüssel lässt sich lesen – es ist nichts neu zu erzeugen.");
        }

        var after = keys.Select(k => (k.State is StoreKeyState.Active or StoreKeyState.Next) && !readable(k) ? k.Retire(now) : k).ToList();
        after.Add(fresh with { State = StoreKeyState.Active, RetiredAt = null });
        foreach (var old in after.Where(k => IsRemovable(k, now)).OrderBy(k => k.RetiredAt ?? DateTimeOffset.MinValue).ToList())
        {
            if (after.Count <= StoreJwk.MaxKeys)
            {
                break;
            }

            after.Remove(old);
        }

        return Outcome<IReadOnlyList<StoreSigningKey>>.Success(after);
    }

    /// <summary>"Vorbereiteten Schlüssel aktivieren": the prepared key signs from now on, the active one is retired (its private key goes).</summary>
    public static Outcome<IReadOnlyList<StoreSigningKey>> Activated(IReadOnlyList<StoreSigningKey> keys, DateTimeOffset now)
    {
        if (!keys.Any(k => k.State == StoreKeyState.Next))
        {
            return Outcome<IReadOnlyList<StoreSigningKey>>.Fail("Es gibt keinen vorbereiteten Schlüssel. Erst einen neuen Schlüssel vorbereiten.");
        }

        return Outcome<IReadOnlyList<StoreSigningKey>>.Success(keys.Select(k => k.State switch
        {
            StoreKeyState.Next => k with { State = StoreKeyState.Active },
            StoreKeyState.Active => k.Retire(now),
            _ => k,
        }).ToList());
    }

    /// <summary>"Ausgemusterte Schlüssel entfernen": the retired keys go – each only <see cref="RetiredGrace"/> after it was retired.</summary>
    public static Outcome<IReadOnlyList<StoreSigningKey>> WithoutRetired(IReadOnlyList<StoreSigningKey> keys, DateTimeOffset now)
    {
        if (!keys.Any(k => k.State == StoreKeyState.Retired))
        {
            return Outcome<IReadOnlyList<StoreSigningKey>>.Fail("Es gibt keine ausgemusterten Schlüssel.");
        }

        if (!keys.Any(k => IsRemovable(k, now)))
        {
            return Outcome<IReadOnlyList<StoreSigningKey>>.Fail("Ausgemusterte Schlüssel lassen sich erst 10 Minuten nach dem Ausmustern entfernen.");
        }

        return Outcome<IReadOnlyList<StoreSigningKey>>.Success(keys.Where(k => !IsRemovable(k, now)).ToList());
    }

    /// <summary>A retired key whose grace has passed (a retired key without a date counts as retired long ago).</summary>
    public static bool IsRemovable(StoreSigningKey key, DateTimeOffset now)
        => key.State == StoreKeyState.Retired && (key.RetiredAt is not { } retired || now - retired >= RetiredGrace);

    // ---- the keys themselves ----

    /// <summary>A new key (ECDSA P-256) in the given state, its private key protected.</summary>
    public StoreSigningKey Create(StoreKeyState state, DateTimeOffset now)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var parameters = key.ExportParameters(false);
        var x = Base64Url.EncodeToString(parameters.Q.X!);
        var y = Base64Url.EncodeToString(parameters.Q.Y!);
        var pkcs8 = key.ExportPkcs8PrivateKey();
        try
        {
            return new StoreSigningKey(StoreJwk.Thumbprint(x, y), state, now, null, x, y, Convert.ToBase64String(_protector.Protect(pkcs8)));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(pkcs8);
        }
    }

    /// <summary>The signer of a key, or null when it has no private key or it cannot be read (other Data Protection keys) or does not fit x/y.</summary>
    public ECDsa? Signer(StoreSigningKey key)
    {
        if (key.PrivateKey is not { Length: > 0 } stored)
        {
            return null;
        }

        byte[]? pkcs8 = null;
        ECDsa? signer = null;
        try
        {
            pkcs8 = _protector.Unprotect(Convert.FromBase64String(stored));
            signer = ECDsa.Create();
            signer.ImportPkcs8PrivateKey(pkcs8, out _);
            var parameters = signer.ExportParameters(false);
            if (parameters.Curve.Oid.Value != ECCurve.NamedCurves.nistP256.Oid.Value
                || Base64Url.EncodeToString(parameters.Q.X!) != key.X || Base64Url.EncodeToString(parameters.Q.Y!) != key.Y)
            {
                signer.Dispose();
                return null;
            }

            return signer;
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            signer?.Dispose();
            return null;
        }
        finally
        {
            if (pkcs8 is not null)
            {
                CryptographicOperations.ZeroMemory(pkcs8);
            }
        }
    }

    /// <summary>Whether the private key of <paramref name="key"/> can be read and fits it (<see cref="Signer"/>).</summary>
    public bool IsReadable(StoreSigningKey key)
    {
        using var signer = Signer(key);
        return signer is not null;
    }

    // ---- the database ----

    /// <summary>Every stored key (rows that cannot be read are left out).</summary>
    public static async Task<IReadOnlyList<StoreSigningKey>> ReadAsync(AppDbContext db, CancellationToken ct = default)
    {
        var rows = await db.SystemSettings.AsNoTracking()
            .Where(s => s.Key.StartsWith(StoreSigningKey.SettingPrefix))
            .Select(s => new { s.Key, s.Value })
            .ToListAsync(ct);
        return rows.Select(r => StoreSigningKey.Parse(r.Key, r.Value)).OfType<StoreSigningKey>().ToList();
    }

    /// <summary>Writes what changed from <paramref name="before"/> to <paramref name="after"/>: new rows, changed values, removed rows.</summary>
    public static async Task SaveAsync(AppDbContext db, IReadOnlyList<StoreSigningKey> before, IReadOnlyList<StoreSigningKey> after, CancellationToken ct = default)
    {
        var old = before.ToDictionary(k => k.Kid, StringComparer.Ordinal);
        var fresh = after.ToDictionary(k => k.Kid, StringComparer.Ordinal);
        var touched = old.Keys.Union(fresh.Keys).Where(kid => !old.TryGetValue(kid, out var a) || !fresh.TryGetValue(kid, out var b) || a != b)
            .Select(kid => StoreSigningKey.SettingPrefix + kid).ToList();
        if (touched.Count == 0)
        {
            return;
        }

        var rows = await db.SystemSettings.Where(s => touched.Contains(s.Key)).ToDictionaryAsync(s => s.Key, ct);
        foreach (var settingKey in touched)
        {
            var kid = settingKey[StoreSigningKey.SettingPrefix.Length..];
            rows.TryGetValue(settingKey, out var row);
            if (!fresh.TryGetValue(kid, out var key))
            {
                if (row is not null)
                {
                    db.SystemSettings.Remove(row);
                }

                continue;
            }

            if (row is null)
            {
                db.SystemSettings.Add(new SystemSetting { Key = key.SettingKey, Value = key.ToValue() });
            }
            else
            {
                row.Value = key.ToValue();
            }
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// The keys in order, with an active one: tidies them (<see cref="Tidy"/>) and makes an active key when there is none – under the lock of the
    /// keys in this process and in the database (<see cref="LockedAsync{T}"/>), then read again. Never retires an active key because it cannot be read (see the class).
    /// </summary>
    public async Task<IReadOnlyList<StoreSigningKey>> EnsureAsync(AppDbContext db, CancellationToken ct = default)
    {
        var keys = await ReadAsync(db, ct);
        if (IsInOrder(keys))
        {
            return keys;
        }

        return await LockedAsync(db, async () =>
        {
            var current = await ReadAsync(db, ct);
            if (IsInOrder(current))
            {
                return current;
            }

            var now = DateTimeOffset.UtcNow;
            var after = Tidy(current, IsReadable, now).ToList();
            if (!after.Any(k => k.State == StoreKeyState.Active))
            {
                after.Add(Create(StoreKeyState.Active, now));
            }

            await SaveAsync(db, current, after, ct);
            return await ReadAsync(db, ct);
        }, ct);
    }

    /// <summary>
    /// The active key and its signer (made when there is none), or null while its private key cannot be read – then the tickets are refused until
    /// the Data Protection keys are back or an administrator makes a new key; logged once per key as an error.
    /// </summary>
    public async Task<(StoreSigningKey Key, ECDsa Signer)?> ActiveAsync(AppDbContext db, CancellationToken ct = default)
    {
        var keys = await EnsureAsync(db, ct);
        var active = keys.FirstOrDefault(k => k.State == StoreKeyState.Active);
        if (active is not null && Signer(active) is { } signer)
        {
            return (active, signer);
        }

        if (active is not null && _reportedUnreadable != active.Kid)
        {
            _reportedUnreadable = active.Kid;
            logger.LogError(
                "The signing key {Kid} of the store tickets cannot be read (Data Protection keys in /data/keys missing or not shared?). Tickets are refused until the keys are back or an administrator makes a new key on /Admin/Store.",
                active.Kid);
        }

        return null;
    }

    /// <summary>Applies one change of the administration to the keys (under the lock): prepare, activate, remove retired ones.</summary>
    public async Task<Outcome> ChangeAsync(AppDbContext db, Func<IReadOnlyList<StoreSigningKey>, Outcome<IReadOnlyList<StoreSigningKey>>> change, CancellationToken ct = default)
    {
        await EnsureAsync(db, ct);
        return await LockedAsync(db, async () =>
        {
            var keys = await ReadAsync(db, ct);
            var outcome = change(keys);
            if (!outcome.Ok)
            {
                return Outcome.Fail(outcome.Error!, outcome.Field);
            }

            await SaveAsync(db, keys, outcome.Value!, ct);
            return Outcome.Success();
        }, ct);
    }

    /// <summary>
    /// The key of the advisory lock of the signing keys ("MSTK" + 1), outside the range of the streams' locks (<see cref="Revisions"/>, 0x4D43…).
    /// Advisory locks are per database, so this one key serves every MatCloud.
    /// </summary>
    public const long LockKey = 0x4D53_544B_0000_0001L;

    /// <summary>
    /// Runs <paramref name="work"/> under the lock of the keys: the lock of this process (no second connection waits in PostgreSQL for nothing) and,
    /// inside a transaction, <c>pg_advisory_xact_lock</c> – so several instances of MatCloud on one database (scaled out, a rolling update) never
    /// make a second active key or apply two changes of the administration over each other. Each statement in the transaction reads what the other
    /// instance committed before it released the lock (read committed). The lock ends with the transaction, also when <paramref name="work"/> fails.
    /// </summary>
    private async Task<T> LockedAsync<T>(AppDbContext db, Func<Task<T>> work, CancellationToken ct)
    {
        await _lock.WaitAsync(ct);
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock({0})", [LockKey], ct);
            var result = await work();
            await transaction.CommitAsync(ct);
            return result;
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>
    /// The installation id of this MatCloud (32 hex digits, lower case, random): the first part of a ticket's <c>sub</c>. Made at the first need. The
    /// row is read once and every write is decided by what was read: a second caller making it at the same time fails at the unique index of the key,
    /// a row that cannot be an id is replaced only while it still holds what was read – either way the loser reads the stored id. Never a value
    /// overwritten that another caller has already returned (a second read of the row, then an overwrite, did exactly that: two ids at once).
    /// </summary>
    public static async Task<string> InstallationAsync(AppDbContext db, CancellationToken ct = default)
    {
        // null = no row; a row that is not an id is replaced below
        var stored = await db.SystemSettings.AsNoTracking().Where(s => s.Key == InstallationKey).Select(s => s.Value).FirstOrDefaultAsync(ct);
        if (IsInstallation(stored))
        {
            return stored!;
        }

        var fresh = RandomNumberGenerator.GetHexString(32, lowercase: true);
        if (stored is null)
        {
            var row = new SystemSetting { Key = InstallationKey, Value = fresh };
            db.SystemSettings.Add(row);
            try
            {
                await db.SaveChangesAsync(ct);
                return fresh;
            }
            catch (DbUpdateException)
            {
                // made meanwhile by another caller: its id counts
                db.Entry(row).State = EntityState.Detached;
            }
        }
        else
        {
            // a row that cannot be an id (nobody writes one): replaced by one caller only – the others find another value there and change nothing
            await db.SystemSettings.Where(s => s.Key == InstallationKey && s.Value == stored)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Value, fresh).SetProperty(x => x.UpdateDate, DateTime.UtcNow), ct);
        }

        return await ReadInstallationAsync(db, ct) ?? throw new InvalidOperationException("The installation id of the store tickets cannot be stored.");
    }

    public static bool IsInstallation(string? value) => value is { Length: 32 } && value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    private bool IsInOrder(IReadOnlyList<StoreSigningKey> keys)
    {
        var tidy = Tidy(keys, IsReadable, DateTimeOffset.UtcNow);
        return tidy.Count(k => k.State == StoreKeyState.Active) == 1 && tidy.All(k => keys.Contains(k));
    }

    private static async Task<string?> ReadInstallationAsync(AppDbContext db, CancellationToken ct)
    {
        var value = await db.SystemSettings.AsNoTracking().Where(s => s.Key == InstallationKey).Select(s => s.Value).FirstOrDefaultAsync(ct);
        return IsInstallation(value) ? value : null;
    }
}
