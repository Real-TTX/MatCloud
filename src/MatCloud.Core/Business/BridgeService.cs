using MatCloud.Contract;
using MatCloud.Contract.Bridge;
using MatCloud.Core.Bridging;
using MatCloud.Core.Data;
using Microsoft.EntityFrameworkCore;

namespace MatCloud.Core.Business;

/// <summary>The answer to a device that wants a name: done, or the status, the message and the field.</summary>
public sealed record BridgeResult(int Status, string? Error = null, string? Field = null)
{
    public bool Ok => Error is null;
}

/// <summary>A bridge in the pages: its address, its device (null: removed) and whether it is connected. <see cref="Account"/> only for the administration.</summary>
public sealed record BridgeView(long Id, string Name, string Address, string App, string? DeviceName, long? DeviceId, bool Connected, DateTime? LastConnected, DateTime Created,
    long UserId, string Account)
{
    public string AppName => CloudApps.NameOf(App);
}

/// <summary>
/// The bridges of the accounts (MatDesign docs/BRIDGE.md): the name an app on a server is reachable under. A device has at most one, an account
/// <see cref="BridgeContract.MaxPerAccount"/>; an administrator may have bridges, any other account needs <see cref="User.MayBridge"/>. A name that was
/// given back – also by a rename or with its account – stays with its account for <see cref="BridgeContract.HoldDays"/> days: old links, cookies and the
/// passwords sync clients keep sending would else reach a stranger.
/// </summary>
public static class BridgeService
{
    public const string SwitchedOffText = "Diese MatCloud bietet keine Brücken an.";
    public const string NoAddressText = "Bitte zuerst die öffentliche Adresse der MatCloud unter Administration › System eintragen.";
    public const string NotAllowedText = "Dieses Konto darf keine Brücken anlegen. Bitte die Administration darum bitten.";

    /// <summary>Names of an account that are held for it after it gave them back; more would let one account collect the good ones.</summary>
    public const int MaxHeldNames = 20;

    // "MSBR" + 1: names are taken and given back one after the other, outside the range of the streams' locks (Revisions, 0x4D43…)
    private const long LockKey = 0x4D53_4252_0000_0001;

    /// <summary>Why this account can have no bridge, or null.</summary>
    public static async Task<string?> UnavailableAsync(AppDbContext db, long userId, BridgeSettings settings, CancellationToken ct = default)
    {
        if (!settings.Enabled)
        {
            return SwitchedOffText;
        }

        if (!settings.Ready)
        {
            return NoAddressText;
        }

        return await db.Users.AnyAsync(u => u.Id == userId && u.IsActive && (u.IsAdmin || u.MayBridge), ct) ? null : NotAllowedText;
    }

    /// <summary>The bridge of the asking device.</summary>
    public static async Task<BridgeStatus> StatusAsync(AppDbContext db, Actor actor, BridgeSettings settings, BridgeRegistry registry, CancellationToken ct = default)
    {
        var reason = await UnavailableAsync(db, actor.UserId, settings, ct);
        var name = (await IdentityAsync(db, actor, ct))?.Name;
        return new BridgeStatus(reason is null, settings.Domain, name, name is null || !settings.Enabled ? null : settings.AddressOf(name),
            name is not null && registry.IsConnected(name), reason);
    }

    /// <summary>The live bridge of the asking device, or null.</summary>
    public static async Task<BridgeIdentity?> IdentityAsync(AppDbContext db, Actor actor, CancellationToken ct = default)
        => actor.DeviceId is not { } device
            ? null
            : await db.Bridges.AsNoTracking().Where(b => b.DeviceId == device && b.UserId == actor.UserId)
                .Select(b => new BridgeIdentity(b.Id, b.Name, device, b.UserId, b.App)).FirstOrDefaultAsync(ct);

    /// <summary>Takes a name for the asking device, or renames its bridge (the old name is given back).</summary>
    public static async Task<BridgeResult> TakeNameAsync(AppDbContext db, Actor actor, BridgeSettings settings, string? wanted, CancellationToken ct = default)
    {
        if (actor.DeviceId is not { } device || !BridgeContract.Apps.Contains(actor.App, StringComparer.Ordinal))
        {
            return new BridgeResult(StatusCodes.Status403Forbidden, "Nur eine App auf einem Server kann eine Brücke haben.");
        }

        if (await UnavailableAsync(db, actor.UserId, settings, ct) is { } reason)
        {
            return new BridgeResult(StatusCodes.Status403Forbidden, reason);
        }

        var name = BridgeContract.NormalizeName(wanted);
        if (NameProblem(name, settings) is { } problem)
        {
            return new BridgeResult(StatusCodes.Status400BadRequest, problem, "name");
        }

        await using (var transaction = await db.Database.BeginTransactionAsync(ct))
        {
            await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock({0})", [LockKey], ct);
            var own = await db.Bridges.FirstOrDefaultAsync(b => b.DeviceId == device, ct);
            if (own?.Name == name)
            {
                return new BridgeResult(StatusCodes.Status200OK);
            }

            var holder = await db.Bridges.FirstOrDefaultAsync(b => b.Name == name, ct);
            if (holder is not null && holder.UserId != actor.UserId)
            {
                return Taken();
            }

            if (holder?.DeviceId is { } other && await db.Devices.AnyAsync(d => d.Id == other, ct))
            {
                return new BridgeResult(StatusCodes.Status409Conflict, "Diesen Namen nutzt schon ein anderes Gerät dieses Kontos.", "name");
            }

            var heldSince = DateTime.UtcNow.AddDays(-BridgeContract.HoldDays);
            if (holder is null && await db.Bridges.IgnoreQueryFilters()
                    .AnyAsync(b => b.Name == name && b.UserId != actor.UserId && b.UpdateState == SoftEntity.Deleted && b.ReleasedDate > heldSince, ct))
            {
                return Taken();
            }

            if (own is null && holder is null && await db.Bridges.CountAsync(b => b.UserId == actor.UserId, ct) >= BridgeContract.MaxPerAccount)
            {
                return new BridgeResult(StatusCodes.Status403Forbidden,
                    $"Dieses Konto hat schon {BridgeContract.MaxPerAccount} Brücken. Bitte eine unter Konto › Brücken entfernen.");
            }

            if (holder is null)
            {
                var held = await db.Bridges.IgnoreQueryFilters()
                    .Where(b => b.UserId == actor.UserId && b.UpdateState == SoftEntity.Deleted && b.ReleasedDate > heldSince).Select(b => b.Name).Distinct().ToListAsync(ct);
                if (held.Count >= MaxHeldNames && !held.Contains(name))
                {
                    return new BridgeResult(StatusCodes.Status403Forbidden, "Dieses Konto hatte schon zu viele Namen. Bitte einen davon wieder nehmen.");
                }
            }

            if (own is not null)
            {
                // the old name first: a device has one live bridge
                Release(db, own);
                await db.SaveChangesAsync(ct);
            }

            if (holder is not null)
            {
                holder.DeviceId = device;
                holder.App = actor.App!;
                holder.LastConnectedDate = null;
            }
            else
            {
                db.Bridges.Add(new Bridge { UserId = actor.UserId, App = actor.App!, DeviceId = device, Name = name });
            }

            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }

        BridgeSignals.Raise();
        return new BridgeResult(StatusCodes.Status200OK);

        static BridgeResult Taken() => new(StatusCodes.Status409Conflict, "Diesen Namen gibt es schon.", "name");
    }

    /// <summary>What is wrong with a normalized name, or null (whether it is taken is another question).</summary>
    public static string? NameProblem(string name, BridgeSettings settings)
    {
        if (!BridgeContract.IsValidName(name))
        {
            return $"Der Name hat {BridgeContract.MinNameLength} bis {BridgeContract.MaxNameLength} Zeichen: a–z, Ziffern und Bindestriche (nicht am Anfang oder Ende).";
        }

        return BridgeContract.ReservedNames.Contains(name) || settings.IsOwnHost($"{name}.{settings.Domain}") ? "Dieser Name ist reserviert." : null;
    }

    /// <summary>The asking device gives its bridge back (nothing happens without one).</summary>
    public static async Task GiveBackAsync(AppDbContext db, Actor actor, CancellationToken ct = default)
    {
        if (actor.DeviceId is { } device && await db.Bridges.FirstOrDefaultAsync(b => b.DeviceId == device && b.UserId == actor.UserId, ct) is { } bridge)
        {
            Release(db, bridge);
            await db.SaveChangesAsync(ct);
            BridgeSignals.Raise();
        }
    }

    /// <summary>The bridges of the actor's account, by name.</summary>
    public static Task<IReadOnlyList<BridgeView>> ListAsync(AppDbContext db, Actor actor, BridgeSettings settings, BridgeRegistry registry, CancellationToken ct = default)
        => ViewsAsync(db, db.Bridges.Where(b => b.UserId == actor.UserId), settings, registry, ct);

    /// <summary>Every bridge with its account (administrators only), by name; a search looks in the name, the account and the device.</summary>
    public static async Task<(IReadOnlyList<BridgeView> Items, int Total)> ListAllAsync(AppDbContext db, Actor actor, BridgeSettings settings, BridgeRegistry registry,
        string? search, CancellationToken ct = default)
    {
        UserService.RequireAdmin(actor);
        var all = await ViewsAsync(db, db.Bridges, settings, registry, ct);
        var text = (search ?? string.Empty).Trim();
        return (text.Length == 0
            ? all
            : [.. all.Where(b => new[] { b.Name, b.Account, b.DeviceName, b.AppName }.Any(v => v?.Contains(text, StringComparison.OrdinalIgnoreCase) == true))], all.Count);
    }

    /// <summary>Removes a bridge in the browser: the person their own, an administrator any with <paramref name="any"/>. Its name stays held for its account.</summary>
    public static async Task<Outcome> RemoveAsync(AppDbContext db, Actor actor, long id, bool any = false, CancellationToken ct = default)
    {
        if (any)
        {
            UserService.RequireAdmin(actor);
        }

        var bridge = actor.DeviceId is null ? await db.Bridges.FirstOrDefaultAsync(b => b.Id == id && (any || b.UserId == actor.UserId), ct) : null;
        if (bridge is null)
        {
            return Outcome.Missing();
        }

        Release(db, bridge);
        await db.SaveChangesAsync(ct);
        BridgeSignals.Raise();
        return Outcome.Success();
    }

    /// <summary>Whether an administrator allowed an account bridges (administrators may have them anyway).</summary>
    public static async Task<bool> IsAllowedAsync(AppDbContext db, Actor actor, long userId, CancellationToken ct = default)
    {
        UserService.RequireAdmin(actor);
        return await db.Users.Where(u => u.Id == userId).Select(u => u.MayBridge).FirstOrDefaultAsync(ct);
    }

    /// <summary>The switch „Brücken erlauben“ of an account; off ends its tunnels at once (the names stay its own).</summary>
    public static async Task<Outcome> SetAllowedAsync(AppDbContext db, Actor actor, long userId, bool allowed, CancellationToken ct = default)
    {
        UserService.RequireAdmin(actor);
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null)
        {
            return Outcome.Missing();
        }

        if (user.MayBridge != allowed)
        {
            user.MayBridge = allowed;
            await db.SaveChangesAsync(ct);
            BridgeSignals.Raise();
        }

        return Outcome.Success();
    }

    /// <summary>The account is deleted: its bridges end, their names stay held.</summary>
    internal static async Task ReleaseAllAsync(AppDbContext db, long userId, CancellationToken ct)
    {
        foreach (var bridge in await db.Bridges.Where(b => b.UserId == userId).ToListAsync(ct))
        {
            Release(db, bridge);
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Which of these tunnels may go on: the bridge has this name and this device, the device is signed in, the account active and allowed, the app on. Those
    /// that may are noted as seen (the device too: its one connection stays for weeks).
    /// </summary>
    internal static async Task<IReadOnlySet<BridgeIdentity>> StillValidAsync(AppDbContext db, IReadOnlyList<BridgeIdentity> tunnels, CancellationToken ct)
    {
        var ids = tunnels.Select(t => t.BridgeId).ToList();
        var rows = await (from b in db.Bridges.AsNoTracking()
                          join d in db.Devices on b.DeviceId equals (long?)d.Id
                          join u in db.Users on b.UserId equals u.Id
                          where ids.Contains(b.Id) && d.UserId == b.UserId && d.App == b.App && u.IsActive && (u.IsAdmin || u.MayBridge)
                          select new BridgeIdentity(b.Id, b.Name, d.Id, b.UserId, b.App)).ToListAsync(ct);
        var valid = new HashSet<BridgeIdentity>();
        foreach (var row in rows.Where(tunnels.Contains))
        {
            if (await AppService.IsEnabledAsync(db, row.App, ct))
            {
                valid.Add(row);
            }
        }

        var now = DateTime.UtcNow;
        var before = now.AddMinutes(-2);
        var bridges = valid.Select(v => v.BridgeId).ToList();
        var devices = valid.Select(v => v.DeviceId).ToList();
        await db.Bridges.Where(b => bridges.Contains(b.Id) && (b.LastConnectedDate == null || b.LastConnectedDate < before))
            .ExecuteUpdateAsync(s => s.SetProperty(b => b.LastConnectedDate, now), ct);
        await db.Devices.Where(d => devices.Contains(d.Id) && d.LastSeenDate < before).ExecuteUpdateAsync(s => s.SetProperty(d => d.LastSeenDate, now), ct);
        return valid;
    }

    /// <summary>The housekeeping: names nobody holds any more.</summary>
    internal static Task<int> CleanUpAsync(AppDbContext db, CancellationToken ct = default)
    {
        var before = DateTime.UtcNow.AddDays(-BridgeContract.HoldDays);
        return db.Bridges.IgnoreQueryFilters().Where(b => b.UpdateState == SoftEntity.Deleted && b.ReleasedDate < before).ExecuteDeleteAsync(ct);
    }

    private static void Release(AppDbContext db, Bridge bridge)
    {
        bridge.ReleasedDate = DateTime.UtcNow;
        db.Bridges.Remove(bridge);
    }

    private static async Task<IReadOnlyList<BridgeView>> ViewsAsync(AppDbContext db, IQueryable<Bridge> bridges, BridgeSettings settings, BridgeRegistry registry, CancellationToken ct)
    {
        var rows = await bridges.AsNoTracking().OrderBy(b => b.Name).Select(b => new
        {
            b.Id,
            b.Name,
            b.App,
            b.DeviceId,
            DeviceName = db.Devices.Where(d => d.Id == b.DeviceId).Select(d => d.Name).FirstOrDefault(),
            b.LastConnectedDate,
            b.CreateDate,
            b.UserId,
            Account = db.Users.Where(u => u.Id == b.UserId).Select(u => u.UserName).FirstOrDefault(),
        }).ToListAsync(ct);
        return [.. rows.Select(b => new BridgeView(b.Id, b.Name, settings.AddressOf(b.Name), b.App, b.DeviceName, b.DeviceName is null ? null : b.DeviceId,
            registry.IsConnected(b.Name), b.LastConnectedDate, b.CreateDate, b.UserId, b.Account ?? string.Empty))];
    }
}
