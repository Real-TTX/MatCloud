using MatCloud.Core.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace MatCloud.Core.Business;

/// <summary>
/// "Meine Apps": which apps the switcher and the overview show a person. An app is theirs as soon as it keeps something of theirs; they can hide it, and
/// add one that is still empty (table <see cref="AppChoice"/>). Only what is shown: data, devices and the address of the app stay as they are.
/// </summary>
public static class AppChoices
{
    // the switcher is on every page: whether an app keeps something is asked again after this time (at once by the overview and the pages of the apps)
    private static readonly TimeSpan Fresh = TimeSpan.FromMinutes(1);
    private static readonly MemoryCache KnownData = new(new MemoryCacheOptions());

    /// <summary>The apps of the switcher: the person's own that have pages, and the app that is open (<paramref name="open"/>), in the order of the contract.</summary>
    public static async Task<IReadOnlyList<AppView>> MenuAsync(AppDbContext db, Actor actor, string? open = null, CancellationToken ct = default)
    {
        var choices = await OfAsync(db, actor.UserId, ct);
        var result = new List<AppView>();
        foreach (var app in (await AppService.EnabledAppsAsync(db, ct)).Where(a => a.Home is not null))
        {
            if (app.Id == open || (choices.TryGetValue(app.Id, out var shown) ? shown : await HasDataAsync(db, actor.UserId, app.Id, ct)))
            {
                result.Add(app);
            }
        }

        return result;
    }

    /// <summary>Adds an app to the person's own (true) or hides it (false). Missing for a device, an unknown app and one that is switched off.</summary>
    public static async Task<Outcome> SetAsync(AppDbContext db, Actor actor, string app, bool shown, CancellationToken ct = default)
    {
        if (actor.DeviceId is not null || !await AppService.IsEnabledAsync(db, app, ct))
        {
            return Outcome.Missing();
        }

        if (await UpdateAsync(db, actor.UserId, app, shown, ct))
        {
            return Outcome.Success();
        }

        if (!await AddAsync(db, actor.UserId, app, shown, ct))
        {
            await UpdateAsync(db, actor.UserId, app, shown, ct);
        }

        return Outcome.Success();
    }

    /// <summary>The person opened a file in an app that keeps nothing itself: it is one of theirs from now on, unless they chose already.</summary>
    public static async Task OpenedAsync(AppDbContext db, Actor actor, string app, CancellationToken ct = default)
    {
        if (!await db.AppChoices.AnyAsync(c => c.UserId == actor.UserId && c.App == app, ct))
        {
            await AddAsync(db, actor.UserId, app, true, ct);
        }
    }

    /// <summary>The choices of an account: the app, shown or hidden.</summary>
    internal static Task<Dictionary<string, bool>> OfAsync(AppDbContext db, long userId, CancellationToken ct)
        => db.AppChoices.AsNoTracking().Where(c => c.UserId == userId).ToDictionaryAsync(c => c.App, c => c.IsShown, ct);

    /// <summary>What a page has just read: whether the app keeps something of the account.</summary>
    internal static void Remember(AppDbContext db, long userId, string app, bool hasData) => KnownData.Set(Key(db, userId, app), hasData, Fresh);

    private static async Task<bool> HasDataAsync(AppDbContext db, long userId, string app, CancellationToken ct)
    {
        if (KnownData.TryGetValue(Key(db, userId, app), out bool known))
        {
            return known;
        }

        var usage = await AppService.UsageAsync(db, userId, app, ct);
        var hasData = usage.Items > 0 || usage.Bytes > 0;
        Remember(db, userId, app, hasData);
        return hasData;
    }

    // per database, like the switches of the apps (the tests run side by side)
    private static (string Database, long UserId, string App) Key(AppDbContext db, long userId, string app)
        => (db.Database.GetConnectionString() ?? string.Empty, userId, app);

    private static async Task<bool> UpdateAsync(AppDbContext db, long userId, string app, bool shown, CancellationToken ct)
    {
        var row = await db.AppChoices.FirstOrDefaultAsync(c => c.UserId == userId && c.App == app, ct);
        if (row is null)
        {
            return false;
        }

        row.IsShown = shown;
        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>False when another request added the row meanwhile (a double click, two tabs).</summary>
    private static async Task<bool> AddAsync(AppDbContext db, long userId, string app, bool shown, CancellationToken ct)
    {
        var row = new AppChoice { UserId = userId, App = app, IsShown = shown };
        db.AppChoices.Add(row);
        try
        {
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
        {
            db.Entry(row).State = EntityState.Detached;
            return false;
        }
    }
}
