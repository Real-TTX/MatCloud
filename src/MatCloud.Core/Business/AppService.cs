using MatCloud.Contract;
using MatCloud.Core.Data;
using MatCloud.Core.Modules;
using Microsoft.EntityFrameworkCore;

namespace MatCloud.Core.Business;

/// <summary>An app as the pages show it: on or off, with a module (pages and an API of its own) or in the general sync.</summary>
public sealed record AppView(string Id, string Name, string Description, bool IsEnabled, bool HasModule, string Icon, string? Home)
{
    /// <summary>"Web-App und Sync" or "Sync".</summary>
    public string KindText => HasModule ? "Web-App und Sync" : "Sync";
}

/// <summary>An app of the signed-in person: their devices of it, what it keeps and their own choice (null: none, <see cref="AppChoices"/>).</summary>
public sealed record MyAppView(AppView App, int Devices, AppUsage Usage, bool? Choice = null)
{
    /// <summary>Whether the app keeps something of the person's own here (a device alone is no data).</summary>
    public bool HasData => Usage.Items > 0 || Usage.Bytes > 0;

    /// <summary>
    /// One of "Meine Apps" (the switcher and the overview): as the person chose, else as soon as it keeps something of theirs. An app without pages
    /// has nothing to open here, so it is there only while it keeps something.
    /// </summary>
    public bool IsMine => (Choice ?? HasData) && (App.Home is not null || HasData);

    /// <summary>The person hid it, and it would be one of theirs otherwise.</summary>
    public bool IsHidden => Choice == false && (App.Home is not null || HasData);
}

/// <summary>
/// What the signed-in person keeps in the cloud: only the apps with data of their own (the largest first), the sums of them, their computers
/// (<see cref="DeviceService.ComputersAsync"/>: one PC with three apps is one) and the latest change.
/// </summary>
public sealed record MyData(IReadOnlyList<MyAppView> Apps, long Items, long Bytes, int Devices, DateTime? LastChange)
{
    /// <summary>The share of an app in the bytes of all, 0..1 (0 when nothing is kept).</summary>
    public double ShareOf(MyAppView app) => Bytes == 0 ? 0 : (double)app.Usage.Bytes / Bytes;
}

/// <summary>An app in the administration: on or off, and what all accounts keep in it.</summary>
public sealed record AdminAppView(AppView App, int Devices, int Accounts, AppUsage Usage);

/// <summary>
/// The apps of this installation (<see cref="CloudApps"/>): which are switched on (an administrator decides; on by default), what an account keeps in
/// each and the removal of an app's data. An app with a module asks the module; every other app is the general sync (<see cref="SyncService"/>).
/// </summary>
public static class AppService
{
    private static readonly Lock Gate = new();
    // per database (its connection string): one in the app, one per test in the tests that run side by side
    private static readonly Dictionary<string, Dictionary<string, bool>> Enabled = [];
    private static int _generation;

    public static string SwitchedOffText(string app) => $"{CloudApps.NameOf(app)} ist in dieser MatCloud ausgeschaltet. Bitte an die Administration wenden.";

    public static AppView View(CloudApp app, bool enabled)
    {
        var module = CloudModules.Find(app.Id);
        return new AppView(app.Id, app.Name, app.Description, enabled, module is not null, module?.Icon ?? "refresh", module?.Home);
    }

    /// <summary>Whether an app is switched on (unknown apps never are). Read once and kept until an administrator changes it.</summary>
    public static async Task<bool> IsEnabledAsync(AppDbContext db, string app, CancellationToken ct = default)
        => CloudApps.IsKnown(app) && (await EnabledAsync(db, ct)).GetValueOrDefault(app, true);

    /// <summary>The apps that are switched on, in the order of the contract.</summary>
    public static async Task<IReadOnlyList<AppView>> EnabledAppsAsync(AppDbContext db, CancellationToken ct = default)
    {
        var enabled = await EnabledAsync(db, ct);
        return CloudApps.All.Where(a => enabled.GetValueOrDefault(a.Id, true)).Select(a => View(a, true)).ToList();
    }

    /// <summary>The apps of the signed-in person: every app that is on, with their devices and what it keeps for them.</summary>
    public static async Task<IReadOnlyList<MyAppView>> MineAsync(AppDbContext db, Actor actor, CancellationToken ct = default)
    {
        var devices = await db.Devices.AsNoTracking().Where(d => d.UserId == actor.UserId)
            .GroupBy(d => d.App).Select(g => new { App = g.Key, Count = g.Count() }).ToListAsync(ct);
        var choices = await AppChoices.OfAsync(db, actor.UserId, ct);
        var result = new List<MyAppView>();
        foreach (var app in await EnabledAppsAsync(db, ct))
        {
            var mine = new MyAppView(app, devices.FirstOrDefault(d => d.App == app.Id)?.Count ?? 0, await UsageAsync(db, actor.UserId, app.Id, ct),
                choices.TryGetValue(app.Id, out var shown) ? shown : null);
            AppChoices.Remember(db, actor.UserId, app.Id, mine.HasData);
            result.Add(mine);
        }

        return result;
    }

    /// <summary>
    /// What the person keeps (<see cref="MyData"/>): the apps that are on and keep something of their own – never what other accounts keep, an
    /// administrator too sees only their own –, the largest first (then the most entries, then the name).
    /// </summary>
    public static async Task<MyData> MyDataAsync(AppDbContext db, Actor actor, CancellationToken ct = default)
        => MyDataOf(await MineAsync(db, actor, ct), (await DeviceService.ComputersAsync(db, actor, ct)).Count);

    /// <summary>
    /// <see cref="MyData"/> of the apps <see cref="MineAsync(AppDbContext, Actor, CancellationToken)"/> read and the number of computers (a page that has
    /// them already).
    /// </summary>
    public static MyData MyDataOf(IReadOnlyList<MyAppView> mine, int computers)
    {
        var apps = mine.Where(a => a.HasData)
            .OrderByDescending(a => a.Usage.Bytes).ThenByDescending(a => a.Usage.Items).ThenBy(a => a.App.Name, StringComparer.CurrentCulture)
            .ToList();
        return new MyData(apps, apps.Sum(a => a.Usage.Items), apps.Sum(a => a.Usage.Bytes), computers,
            apps.Max(a => a.Usage.LastChange));
    }

    /// <summary>One app of the signed-in person (missing for an unknown or switched-off app).</summary>
    public static async Task<Outcome<MyAppView>> MineAsync(AppDbContext db, Actor actor, string app, CancellationToken ct = default)
    {
        var found = (await MineAsync(db, actor, ct)).FirstOrDefault(a => a.App.Id == app);
        return found is null ? Outcome<MyAppView>.Missing() : Outcome<MyAppView>.Success(found);
    }

    /// <summary>What an account keeps in an app.</summary>
    public static async Task<AppUsage> UsageAsync(AppDbContext db, long userId, string app, CancellationToken ct = default)
    {
        if (CloudModules.Find(app) is { } module)
        {
            return await module.UsageAsync(ModuleHost.ServicesFor(db), userId, ct);
        }

        return await SyncService.UsageAsync(db, userId, app, ct);
    }

    /// <summary>
    /// The person deletes what an app keeps in the cloud for them: the data goes for good, and the devices of the app are signed out (they would
    /// otherwise send it again). The data on the devices stays.
    /// </summary>
    public static async Task<Outcome> DeleteMyDataAsync(AppDbContext db, Actor actor, string app, CancellationToken ct = default)
    {
        if (actor.DeviceId is not null || !CloudApps.IsKnown(app))
        {
            return Outcome.Missing();
        }

        await DeviceService.RemoveAllAsync(db, actor.UserId, app);
        await DeleteDataAsync(db, actor.UserId, app, ct);
        return Outcome.Success();
    }

    /// <summary>Removes what an account keeps in an app, for good (no tombstones: nobody is left to tell).</summary>
    internal static async Task DeleteDataAsync(AppDbContext db, long userId, string app, CancellationToken ct)
    {
        if (CloudModules.Find(app) is { } module)
        {
            await module.DeleteDataAsync(ModuleHost.ServicesFor(db), userId, ct);

            // the old tables of a retired module of the app (read only until it is deleted) hold the account's data too: they go with it
            foreach (var retired in CloudModules.Retired.Where(r => r.AppId == app))
            {
                await retired.DeleteDataAsync(ModuleHost.ServicesFor(db), userId, ct);
            }
        }
        else
        {
            await db.SyncItems.Where(i => i.UserId == userId && i.App == app).ExecuteDeleteAsync(ct);
        }

        AppChoices.Remember(db, userId, app, false);
        RevisionSignals.Notify(Revisions.Stream(app, userId));
    }

    // ---- the administration ----

    /// <summary>Every app with its state and what all accounts keep in it.</summary>
    public static async Task<IReadOnlyList<AdminAppView>> ListAsync(AppDbContext db, Actor actor, CancellationToken ct = default)
    {
        UserService.RequireAdmin(actor);
        var enabled = await EnabledAsync(db, ct);
        var devices = await db.Devices.AsNoTracking()
            .GroupBy(d => d.App).Select(g => new { App = g.Key, Count = g.Count(), Accounts = g.Select(d => d.UserId).Distinct().Count() }).ToListAsync(ct);
        var result = new List<AdminAppView>();
        foreach (var app in CloudApps.All)
        {
            var usage = CloudModules.Find(app.Id) is { } module ? await module.TotalUsageAsync(ModuleHost.ServicesFor(db), ct) : await SyncService.TotalUsageAsync(db, app.Id, ct);
            var d = devices.FirstOrDefault(x => x.App == app.Id);
            result.Add(new AdminAppView(View(app, enabled.GetValueOrDefault(app.Id, true)), d?.Count ?? 0, d?.Accounts ?? 0, usage));
        }

        return result;
    }

    /// <summary>
    /// Switches an app on or off. Off: its devices get 403 at their next request and cannot sign in, its pages and its menu are gone; its data stays and
    /// comes back when it is switched on again.
    /// </summary>
    public static async Task<Outcome> SetEnabledAsync(AppDbContext db, Actor actor, string app, bool enabled, CancellationToken ct = default)
    {
        UserService.RequireAdmin(actor);
        if (!CloudApps.IsKnown(app))
        {
            return Outcome.Missing();
        }

        var row = await db.AppSettings.FirstOrDefaultAsync(a => a.App == app, ct);
        if (row is null)
        {
            row = new AppSetting { App = app };
            db.AppSettings.Add(row);
        }

        row.IsEnabled = enabled;
        await db.SaveChangesAsync(ct);
        Forget();
        DeviceService.Invalidate();
        return Outcome.Success();
    }

    /// <summary>Forgets the cached states (after a change, and in tests with a fresh database).</summary>
    public static void Forget()
    {
        lock (Gate)
        {
            Enabled.Clear();
            _generation++;
        }
    }

    private static async Task<Dictionary<string, bool>> EnabledAsync(AppDbContext db, CancellationToken ct)
    {
        var database = db.Database.GetConnectionString() ?? string.Empty;
        int generation;
        lock (Gate)
        {
            if (Enabled.TryGetValue(database, out var known))
            {
                return known;
            }

            generation = _generation;
        }

        var rows = await db.AppSettings.AsNoTracking().ToDictionaryAsync(a => a.App, a => a.IsEnabled, ct);
        lock (Gate)
        {
            // a switch that changed while it was read is read again next time
            if (generation == _generation)
            {
                Enabled[database] = rows;
            }
        }

        return rows;
    }
}
