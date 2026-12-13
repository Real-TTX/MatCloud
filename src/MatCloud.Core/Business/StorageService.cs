using System.Globalization;
using MatCloud.Contract;
using MatCloud.Core.Data;
using Microsoft.EntityFrameworkCore;

namespace MatCloud.Core.Business;

/// <summary>The space of an account: what it keeps (every app and its backups), its plan and the plan's space (null: no limit).</summary>
public sealed record AccountStorage(long UsedBytes, long? QuotaBytes, long PlanId, string PlanName)
{
    /// <summary>What is still free (null: no limit).</summary>
    public long? FreeBytes => QuotaBytes is { } quota ? Math.Max(0, quota - UsedBytes) : null;

    /// <summary>True when nothing is free any more.</summary>
    public bool IsFull => QuotaBytes is { } quota && UsedBytes >= quota;

    /// <summary>The used share of the space, 0..1 (0 without a limit).</summary>
    public double Share => QuotaBytes is { } quota and > 0 ? Math.Min(1, (double)UsedBytes / quota) : 0;
}

/// <summary>A plan in the administration, with the number of accounts that have it (the default plan: those without a plan of their own too).</summary>
public sealed record PlanView(long Id, string Name, long? QuotaBytes, bool IsDefault, int Accounts);

/// <summary>What the edit page of a plan posts: the space in GB (null: no limit).</summary>
public sealed record PlanInput(long? Id, string Name, decimal? QuotaGb, bool IsDefault);

/// <summary>
/// Plans and the space of an account. A plan gives an account its space for EVERYTHING it keeps in the cloud – the data of every app (the general sync
/// and every module, also of an app that is switched off) and its backups – like the space of a phone's cloud. Every account has the default plan unless
/// an administrator gave it another one; for now only an administrator does (no shop). An upload that would not fit is refused with 507
/// (<see cref="ProblemAsync"/>): the backups and the general sync here, the device routes of the modules in <c>DeviceEndpoints.ForApp</c>, the uploads in
/// the browser in the host's <c>StorageGuard</c>, and a module that asks itself through <c>ICloudStorage</c>. Deleting always works.
/// </summary>
public static class StorageService
{
    public const long Gigabyte = 1024L * 1024 * 1024;

    /// <summary>The name of the plan of the seed that is the default: 1 GB.</summary>
    public const string FreePlan = "Free";

    /// <summary>The name of the plan of the seed without a limit.</summary>
    public const string UnlimitedPlan = "Unbegrenzt";

    /// <summary>Requests up to this size pass without a look at the space (renaming, moving, a small change): only real uploads are weighed.</summary>
    public const long SmallRequestBytes = 256 * 1024;

    /// <summary>The space of an account (its plan, what it keeps now).</summary>
    public static async Task<AccountStorage> OfAsync(AppDbContext db, BackupStore backups, long userId, CancellationToken ct = default)
    {
        var plan = await PlanOfAsync(db, userId, ct);
        return new AccountStorage(await UsedBytesAsync(db, backups, userId, ct), plan.QuotaBytes, plan.Id, plan.Name);
    }

    /// <summary>The bytes the account keeps: the data of every app of the contract (switched off or not) and its backups.</summary>
    public static async Task<long> UsedBytesAsync(AppDbContext db, BackupStore backups, long userId, CancellationToken ct = default)
    {
        long used = BackupService.UsedBytes(backups, userId);
        foreach (var app in CloudApps.All)
        {
            used += (await AppService.UsageAsync(db, userId, app.Id, ct)).Bytes;
        }

        return used;
    }

    /// <summary>Why <paramref name="bytes"/> more do not fit into the account's space (German, for the person), or null when they do.</summary>
    public static async Task<string?> ProblemAsync(AppDbContext db, BackupStore backups, long userId, long bytes, CancellationToken ct = default)
    {
        var plan = await PlanOfAsync(db, userId, ct);
        if (plan.QuotaBytes is null || bytes <= 0)
        {
            return null;
        }

        var storage = new AccountStorage(await UsedBytesAsync(db, backups, userId, ct), plan.QuotaBytes, plan.Id, plan.Name);
        return storage.UsedBytes + bytes > storage.QuotaBytes ? FullText(storage) : null;
    }

    /// <summary>
    /// The space before a request takes an upload: a POST, PUT or PATCH with a body larger than <see cref="SmallRequestBytes"/> (its Content-Length) that
    /// would not fit into the account's space gets the German message; everything else null.
    /// </summary>
    public static async Task<string?> UploadProblemAsync(HttpContext http, long userId)
    {
        var method = http.Request.Method;
        if (!(HttpMethods.IsPost(method) || HttpMethods.IsPut(method) || HttpMethods.IsPatch(method)) || http.Request.ContentLength is not > SmallRequestBytes)
        {
            return null;
        }

        var services = http.RequestServices;
        return await ProblemAsync(services.GetRequiredService<AppDbContext>(), services.GetRequiredService<BackupStore>(), userId,
            http.Request.ContentLength.Value, http.RequestAborted);
    }

    /// <summary>What a person reads when the space is full.</summary>
    public static string FullText(AccountStorage storage)
        => $"Dein Speicher in der MatCloud reicht dafür nicht: {Bytes(storage.UsedBytes)} von {Bytes(storage.QuotaBytes ?? 0)} belegt (Tarif {storage.PlanName}). "
           + "Lösche etwas oder bitte die Administration um mehr Speicher.";

    /// <summary>The plan of an account: its own, else the default (an installation without plans: no limit).</summary>
    public static async Task<StoragePlan> PlanOfAsync(AppDbContext db, long userId, CancellationToken ct = default)
    {
        var own = await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.StoragePlan).FirstOrDefaultAsync(ct);
        return own ?? await DefaultPlanAsync(db, ct);
    }

    /// <summary>The default plan (an installation without plans: one without a limit, not stored).</summary>
    public static async Task<StoragePlan> DefaultPlanAsync(AppDbContext db, CancellationToken ct = default)
        => await db.StoragePlans.AsNoTracking().FirstOrDefaultAsync(p => p.IsDefault, ct) ?? new StoragePlan { Name = UnlimitedPlan, IsDefault = true };

    /// <summary>The plans, the smallest first (no limit last), each with its accounts. Administrators only.</summary>
    public static async Task<IReadOnlyList<PlanView>> PlansAsync(AppDbContext db, Actor actor, CancellationToken ct = default)
    {
        UserService.RequireAdmin(actor);
        var plans = await db.StoragePlans.AsNoTracking().ToListAsync(ct);
        var counts = await db.Users.AsNoTracking().GroupBy(u => u.StoragePlanId).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);
        int Count(long? id) => counts.FirstOrDefault(c => c.Key == id)?.Count ?? 0;
        return plans
            .OrderBy(p => p.QuotaBytes is null).ThenBy(p => p.QuotaBytes).ThenBy(p => p.Name, StringComparer.CurrentCulture)
            .Select(p => new PlanView(p.Id, p.Name, p.QuotaBytes, p.IsDefault, Count(p.Id) + (p.IsDefault ? Count(null) : 0)))
            .ToList();
    }

    /// <summary>One plan for its edit page. Administrators only.</summary>
    public static async Task<Outcome<PlanView>> PlanAsync(AppDbContext db, Actor actor, long id, CancellationToken ct = default)
    {
        var found = (await PlansAsync(db, actor, ct)).FirstOrDefault(p => p.Id == id);
        return found is null ? Outcome<PlanView>.Missing() : Outcome<PlanView>.Success(found);
    }

    /// <summary>Creates or changes a plan; the default moves to it when asked (a default stays one: another plan becomes it). Administrators only.</summary>
    public static async Task<Outcome<long>> SavePlanAsync(AppDbContext db, Actor actor, PlanInput input, CancellationToken ct = default)
    {
        UserService.RequireAdmin(actor);
        var name = (input.Name ?? string.Empty).Trim();
        if (name.Length == 0)
        {
            return Outcome<long>.Fail("Bitte einen Namen eingeben.", "Name");
        }

        if (name.Length > 60)
        {
            return Outcome<long>.Fail("Der Name ist länger als 60 Zeichen.", "Name");
        }

        if (input.QuotaGb is { } gb && (gb <= 0 || gb > 1_000_000))
        {
            return Outcome<long>.Fail("Der Speicher ist größer als 0 und höchstens 1.000.000 GB – oder leer für unbegrenzt.", "QuotaGb");
        }

        var plan = input.Id is { } id ? await db.StoragePlans.FirstOrDefaultAsync(p => p.Id == id, ct) : new StoragePlan();
        if (plan is null)
        {
            return Outcome<long>.Missing();
        }

        var lower = name.ToLower(CultureInfo.CurrentCulture);
        if (await db.StoragePlans.AnyAsync(p => p.Id != plan.Id && p.Name.ToLower() == lower, ct))
        {
            return Outcome<long>.Fail("Einen Tarif mit diesem Namen gibt es schon.", "Name");
        }

        plan.Name = name;
        plan.QuotaBytes = input.QuotaGb is { } size ? (long)Math.Round(size * Gigabyte) : null;
        if (plan.Id == 0)
        {
            db.StoragePlans.Add(plan);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        if (input.IsDefault && !plan.IsDefault)
        {
            // the old default first: one default at a time (a unique index)
            await db.StoragePlans.Where(p => p.IsDefault && p.Id != plan.Id).ExecuteUpdateAsync(s => s.SetProperty(p => p.IsDefault, false), ct);
            plan.IsDefault = true;
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Outcome<long>.Success(plan.Id);
    }

    /// <summary>Deletes a plan (never the default): its accounts get the default plan. Administrators only.</summary>
    public static async Task<Outcome> DeletePlanAsync(AppDbContext db, Actor actor, long id, CancellationToken ct = default)
    {
        UserService.RequireAdmin(actor);
        var plan = await db.StoragePlans.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (plan is null)
        {
            return Outcome.Missing();
        }

        if (plan.IsDefault)
        {
            return Outcome.Fail("Der Standardtarif bleibt. Mach zuerst einen anderen Tarif zum Standard.");
        }

        await db.Users.IgnoreQueryFilters().Where(u => u.StoragePlanId == id).ExecuteUpdateAsync(s => s.SetProperty(u => u.StoragePlanId, (long?)null), ct);
        db.StoragePlans.Remove(plan);
        await db.SaveChangesAsync(ct);
        return Outcome.Success();
    }

    /// <summary>Gives an account a plan (null or the default plan: the default, so it follows a later change of the default). Administrators only.</summary>
    public static async Task<Outcome> AssignAsync(AppDbContext db, Actor actor, long userId, long? planId, CancellationToken ct = default)
    {
        UserService.RequireAdmin(actor);
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null)
        {
            return Outcome.Missing();
        }

        if (planId is { } id)
        {
            var plan = await db.StoragePlans.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id, ct);
            if (plan is null)
            {
                return Outcome.Fail("Diesen Tarif gibt es nicht (mehr).", "PlanId");
            }

            planId = plan.IsDefault ? null : plan.Id;
        }

        if (user.StoragePlanId != planId)
        {
            user.StoragePlanId = planId;
            await db.SaveChangesAsync(ct);
        }

        return Outcome.Success();
    }

    /// <summary>The plan an account has of its own (null: the default). Administrators only.</summary>
    public static async Task<long?> AssignedPlanAsync(AppDbContext db, Actor actor, long userId, CancellationToken ct = default)
    {
        UserService.RequireAdmin(actor);
        return await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.StoragePlanId).FirstOrDefaultAsync(ct);
    }

    /// <summary>The name of the plan of each of these accounts (the list of the administration). Administrators only.</summary>
    public static async Task<IReadOnlyDictionary<long, string>> PlanNamesAsync(AppDbContext db, Actor actor, IEnumerable<long> userIds, CancellationToken ct = default)
    {
        UserService.RequireAdmin(actor);
        var ids = userIds.Distinct().ToList();
        var fallback = (await DefaultPlanAsync(db, ct)).Name;
        var rows = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id))
            .Select(u => new { u.Id, Name = u.StoragePlan == null ? null : u.StoragePlan.Name }).ToListAsync(ct);
        return rows.ToDictionary(r => r.Id, r => r.Name ?? fallback);
    }

    /// <summary>The space of an account for the administration (the bytes only, never what they are). Administrators only.</summary>
    public static Task<AccountStorage> OfAccountAsync(AppDbContext db, BackupStore backups, Actor actor, long userId, CancellationToken ct = default)
    {
        UserService.RequireAdmin(actor);
        return OfAsync(db, backups, userId, ct);
    }

    /// <summary>A space as people read it ("1 GB", "500 MB", "Unbegrenzt").</summary>
    public static string QuotaText(long? bytes) => bytes is { } b ? Bytes(b) : "Unbegrenzt";

    /// <summary>Bytes as people read them, in German (1024 steps like MatUi's <c>UiHtml.Bytes</c>).</summary>
    public static string Bytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        var culture = CultureInfo.GetCultureInfo("de-DE");
        return unit == 0 ? $"{bytes} B" : $"{value.ToString(value >= 10 || value % 1 == 0 ? "0.#" : "0.##", culture)} {units[unit]}";
    }
}
