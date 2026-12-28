using MatCloud.Contract;
using MatCloud.Core.Data;
using MatCloud.Core.Modules;
using Microsoft.EntityFrameworkCore;

namespace MatCloud.Core.Business;

/// <summary>
/// The general sync (<see cref="SyncContract"/>): the data of every app without a module of its own, as items an app names by collection and key.
/// A device reads and writes only the items of its own app and account. The last writer wins by the time of the change on the device (a delete too,
/// and a later write brings a deleted item back); every change takes the next number of the sequence <c>SyncRevision</c> while the stream of the app
/// and account is locked (<see cref="Revisions"/>), so a device that asks for everything above its last revision never misses one. The module of an
/// app that is a web client of the general sync reviews a change of an item it has (<see cref="ICloudModule.ReviewSyncChange"/>): it may keep the item
/// from being replaced (ThixNote's protected notes; the device then takes the item as it is) or amend the data that is stored (ThixNote's marker of
/// "Schutz aufheben" stays on the note).
/// </summary>
public static class SyncService
{
    public const int DefaultLimit = 100;

    /// <summary>A change set stops before it carries more than this (characters of data), and says HasMore.</summary>
    public const long MaxChangeSetChars = 8_000_000;

    /// <summary>What is wrong with a push (the field names the item: <c>items[3].key</c>), or null.</summary>
    public static (string Message, string Field)? Validate(SyncPushRequest? request)
    {
        if (request?.Items is null)
        {
            return ("Die Anfrage enthält keine Einträge.", "items");
        }

        if (request.Items.Count > SyncContract.MaxBatchSize)
        {
            return ($"Höchstens {SyncContract.MaxBatchSize} Einträge auf einmal.", "items");
        }

        for (var i = 0; i < request.Items.Count; i++)
        {
            var item = request.Items[i];
            if (item is null)
            {
                return ("Ein Eintrag fehlt.", $"items[{i}]");
            }

            if (!SyncContract.IsValidCollection(item.Collection))
            {
                return ("Die Sammlung hat 1 bis 64 Zeichen: a-z, 0-9, Punkt, Unterstrich und Bindestrich.", $"items[{i}].collection");
            }

            if (!SyncContract.IsValidKey(item.Key))
            {
                return ($"Der Schlüssel hat 1 bis {SyncContract.MaxKeyLength} Zeichen ohne Steuerzeichen.", $"items[{i}].key");
            }

            if (!item.IsDeleted && item.Data is null)
            {
                return ("Ein Eintrag ohne Inhalt muss gelöscht sein.", $"items[{i}].data");
            }

            if (item.Data?.Length > SyncContract.MaxDataLength)
            {
                return ($"Ein Eintrag hat höchstens {SyncContract.MaxDataLength / 1_000_000} Millionen Zeichen.", $"items[{i}].data");
            }

            if (item.ContentHash?.Length > 128)
            {
                return ("Der Hash hat höchstens 128 Zeichen.", $"items[{i}].contentHash");
            }
        }

        return request.Items.GroupBy(i => (i.Collection, i.Key)).Any(g => g.Count() > 1)
            ? ("Ein Eintrag kommt zweimal vor.", "items")
            : null;
    }

    /// <summary>The changes of the app above <paramref name="since"/>, oldest first (tombstones included).</summary>
    public static async Task<SyncChangeSet> ChangesAsync(AppDbContext db, Actor actor, string app, long since, int limit, CancellationToken ct = default)
    {
        RequireRead(actor, app);
        limit = Math.Clamp(limit, 1, SyncContract.MaxBatchSize);
        var rows = await db.SyncItems.AsNoTracking()
            .Where(i => i.UserId == actor.UserId && i.App == app && i.Revision > since)
            .OrderBy(i => i.Revision)
            .Take(limit + 1)
            .ToListAsync(ct);

        var items = new List<SyncItemDto>();
        long chars = 0;
        var hasMore = rows.Count > limit;
        foreach (var row in rows.Take(limit))
        {
            if (items.Count > 0 && chars + row.Size > MaxChangeSetChars)
            {
                hasMore = true;
                break;
            }

            chars += row.Size;
            items.Add(ToDto(row));
        }

        var latest = items.Count > 0 ? items[^1].Revision : since;
        return new SyncChangeSet(items, latest, hasMore);
    }

    /// <summary>The highest revision of the app's data of the account (0 when there is none).</summary>
    public static async Task<long> LatestAsync(AppDbContext db, long userId, string app, CancellationToken ct = default)
        => await db.SyncItems.Where(i => i.UserId == userId && i.App == app).MaxAsync(i => (long?)i.Revision, ct) ?? 0;

    /// <summary>The long poll: the latest revision as soon as it is not <paramref name="since"/> any more (a change, or the data deleted), at the latest after <paramref name="timeout"/>.</summary>
    public static Task<long> WaitAsync(AppDbContext db, Actor actor, string app, long since, TimeSpan timeout, CancellationToken ct)
    {
        RequireRead(actor, app);
        return Revisions.WaitAsync(Revisions.Stream(app, actor.UserId), since, () => LatestAsync(db, actor.UserId, app, ct), timeout, ct);
    }

    /// <summary>Applies the changes of a device (validated with <see cref="Validate"/> before).</summary>
    public static async Task<SyncPushResponse> PushAsync(AppDbContext db, Actor actor, string app, SyncPushRequest request, CancellationToken ct = default)
    {
        Require(actor, app);
        RequireCollections(app, request.Items);
        return await Revisions.ChangeAsync(db, app, actor.UserId, () => ApplyAsync(db, actor, app, request.Items, ct), ct);
    }

    /// <summary>
    /// A change of a module's pages made from the items as they are: <paramref name="change"/> runs under the lock of the stream – it reads the current
    /// items (<see cref="ItemsAsync"/>) and returns the items to store –, so no device's push slips in between what it read and what it writes: a web client
    /// merges against what is really there (MatDo: per field). The items are stored like a push of the actor (a newer item is kept, the module reviews);
    /// the change stamps them later than the items it read. Nothing returned: nothing stored. Any number of items (no batch limit: one change of a page,
    /// a project with all its tasks deleted at once), each within the limits of an item.
    /// </summary>
    public static async Task<SyncPushResponse> ChangeAsync(AppDbContext db, Actor actor, string app, Func<Task<IReadOnlyList<SyncItemDto>>> change,
        CancellationToken ct = default)
    {
        Require(actor, app);
        return await Revisions.ChangeAsync(db, app, actor.UserId, async () =>
        {
            var items = await change();
            foreach (var item in items)
            {
                if (Validate(new SyncPushRequest([item])) is { } problem)
                {
                    throw new InvalidOperationException($"{item.Collection}/{item.Key}: {problem.Message}");
                }
            }

            RequireCollections(app, items);

            return items.Count == 0
                ? new SyncPushResponse([], await LatestAsync(db, actor.UserId, app, ct))
                : await ApplyAsync(db, actor, app, items, ct);
        }, ct);
    }

    /// <summary>The live items of one collection of the app of the actor's account (no tombstones): for a module's pages, and inside <see cref="ChangeAsync"/>.</summary>
    public static async Task<IReadOnlyList<SyncItemDto>> ItemsAsync(AppDbContext db, Actor actor, string app, string collection, CancellationToken ct = default)
    {
        RequireRead(actor, app);
        var rows = await db.SyncItems.AsNoTracking()
            .Where(i => i.UserId == actor.UserId && i.App == app && i.Collection == collection && i.UpdateState != SoftEntity.Deleted)
            .ToListAsync(ct);
        return [.. rows.Select(ToDto)];
    }

    /// <summary>Stores items of the actor (inside the lock of the stream): the last writer wins by UpdatedAt, the module reviews a change of an item it has.</summary>
    private static async Task<SyncPushResponse> ApplyAsync(AppDbContext db, Actor actor, string app, IReadOnlyList<SyncItemDto> items, CancellationToken ct)
    {
        var keys = items.Select(i => i.Collection + "\n" + i.Key).ToList();
        var existing = await db.SyncItems
            .Where(i => i.UserId == actor.UserId && i.App == app && keys.Contains(i.Collection + "\n" + i.Key))
            .ToDictionaryAsync(i => (i.Collection, i.Key), ct);

        var module = CloudModules.Find(app);
        var results = new List<SyncPushResult>();
        foreach (var item in items)
        {
            var when = item.UpdatedAt.UtcDateTime;
            existing.TryGetValue((item.Collection, item.Key), out var row);
            if (actor.DeviceId is not null && SyncContract.IsServerCollection(item.Collection))
            {
                // Only MatCloud writes these: the device keeps the item as it is.
                results.Add(new SyncPushResult(item.Collection, item.Key, row?.Revision ?? 0, false, row is null ? null : ToDto(row)));
                continue;
            }

            if (row is not null && row.ClientUpdateDate > when)
            {
                // A newer change is there already: the device takes it.
                results.Add(new SyncPushResult(item.Collection, item.Key, row.Revision, false, ToDto(row)));
                continue;
            }

            var stored = item;
            if (row is not null && module is not null)
            {
                if (module.ReviewSyncChange(SyncEntries.ToEntry(ToDto(row)), SyncEntries.ToEntry(item)) is not { } reviewed)
                {
                    // The module keeps the item as it is (ThixNote: a protected note does not become plain text by accident): the device takes it.
                    results.Add(new SyncPushResult(item.Collection, item.Key, row.Revision, false, ToDto(row)));
                    continue;
                }

                // what the module stores (ThixNote: the marker of "Schutz aufheben" carried forward); everything else as pushed
                stored = item with { Data = reviewed.Data, ContentHash = reviewed.ContentHash };
            }

            if (row is null)
            {
                row = new SyncItem { UserId = actor.UserId, App = app, Collection = item.Collection, Key = item.Key };
                db.SyncItems.Add(row);
                existing[(item.Collection, item.Key)] = row;
            }

            row.Data = item.IsDeleted ? null : stored.Data;
            row.ContentHash = item.IsDeleted ? null : stored.ContentHash;
            row.Size = row.Data?.Length ?? 0;
            row.ClientUpdateDate = when;
            row.Source = Clip(actor.Source, 100);
            row.UpdateState = item.IsDeleted ? SoftEntity.Deleted : row.Id == 0 ? SoftEntity.Created : SoftEntity.Updated;
            row.Revision = await Revisions.NextAsync(db, AppDbContext.SyncRevisionSequence, ct);
            results.Add(new SyncPushResult(item.Collection, item.Key, row.Revision, true));
        }

        // (the audit stamp keeps a tombstone a tombstone: it only marks live rows as updated)
        await db.SaveChangesAsync(ct);
        return new SyncPushResponse(results, await LatestAsync(db, actor.UserId, app, ct));
    }

    /// <summary>What an account keeps in an app of the general sync (tombstones not counted).</summary>
    public static async Task<AppUsage> UsageAsync(AppDbContext db, long userId, string app, CancellationToken ct = default)
    {
        var items = db.SyncItems.AsNoTracking().Where(i => i.UserId == userId && i.App == app);
        var live = items.Where(i => i.UpdateState != SoftEntity.Deleted);
        var count = await live.LongCountAsync(ct);
        var bytes = await live.SumAsync(i => (long)i.Size, ct);
        var last = await items.MaxAsync(i => (DateTime?)i.UpdateDate, ct);
        return new AppUsage(count, bytes, last);
    }

    /// <summary>What all accounts keep in an app of the general sync.</summary>
    public static async Task<AppUsage> TotalUsageAsync(AppDbContext db, string app, CancellationToken ct = default)
    {
        var items = db.SyncItems.AsNoTracking().Where(i => i.App == app);
        var live = items.Where(i => i.UpdateState != SoftEntity.Deleted);
        return new AppUsage(await live.LongCountAsync(ct), await live.SumAsync(i => (long)i.Size, ct), await items.MaxAsync(i => (DateTime?)i.UpdateDate, ct));
    }

    /// <summary>The collections of an app of the account with their counts (the page of the app shows them).</summary>
    public static async Task<IReadOnlyList<(string Collection, long Items, long Bytes, DateTime? LastChange)>> CollectionsAsync(
        AppDbContext db, Actor actor, string app, CancellationToken ct = default)
    {
        Require(actor, app);
        var rows = await db.SyncItems.AsNoTracking()
            .Where(i => i.UserId == actor.UserId && i.App == app && i.UpdateState != SoftEntity.Deleted)
            .GroupBy(i => i.Collection)
            .Select(g => new { g.Key, Count = g.LongCount(), Bytes = g.Sum(i => (long)i.Size), Last = g.Max(i => (DateTime?)i.UpdateDate) })
            .OrderBy(g => g.Key)
            .ToListAsync(ct);
        return rows.Select(r => (r.Key, r.Count, r.Bytes, r.Last)).ToList();
    }

    /// <summary>Removes tombstones older than a year (every device has long seen them). The housekeeping.</summary>
    public static async Task<int> CleanUpAsync(AppDbContext db, CancellationToken ct = default)
    {
        var limit = DateTime.UtcNow.AddYears(-1);
        return await db.SyncItems.Where(i => i.UpdateState == SoftEntity.Deleted && i.UpdateDate < limit).ExecuteDeleteAsync(ct);
    }

    public static SyncItemDto ToDto(SyncItem row) => new()
    {
        Collection = row.Collection,
        Key = row.Key,
        Data = row.UpdateState == SoftEntity.Deleted ? null : row.Data,
        ContentHash = row.UpdateState == SoftEntity.Deleted ? null : row.ContentHash,
        UpdatedAt = new DateTimeOffset(DateTime.SpecifyKind(row.ClientUpdateDate, DateTimeKind.Utc)),
        IsDeleted = row.UpdateState == SoftEntity.Deleted,
        Source = row.Source,
        Revision = row.Revision,
    };

    /// <summary>A device of another app (unless the module grants it), and an app with a module of its own, may not change the general sync of <paramref name="app"/>.</summary>
    /// <summary>
    /// Writing: a device of the app (or a guest the module lets in) while the app has a general sync. The account itself (its pages, a module acting for it, no
    /// device) reaches the items of an app whose module keeps no general sync too – what the module moves out of it (MatNote: the old notes); a write into a
    /// collection the module does not keep is refused all the same (<see cref="RequireCollections"/>).
    /// </summary>
    private static void Require(Actor actor, string app)
    {
        if (!actor.MayUse(app) || (!CloudModules.UsesGeneralSync(app) && actor.DeviceId is not null) || !CloudApps.IsKnown(app))
        {
            throw new NotAllowedException(actor.MayRead(app) ? "Dieses Gerät darf diese Daten nur lesen." : "Dieses Gerät darf diese Daten nicht lesen.");
        }
    }

    /// <summary>
    /// A module with an API of its own keeps only its <see cref="ICloudModule.SyncCollections"/> in the general sync: a push into another collection
    /// (an old version of the app writing what now goes through the module's API) is not applied at all.
    /// </summary>
    private static void RequireCollections(string app, IReadOnlyList<SyncItemDto> items)
    {
        if (items.FirstOrDefault(i => !CloudModules.KeepsInGeneralSync(app, i.Collection)) is { } item)
        {
            throw new NotAllowedException($"{CloudApps.NameOf(app)} speichert „{item.Collection}“ in der MatCloud über eine eigene Schnittstelle. Bitte die App aktualisieren.");
        }
    }

    /// <summary>Reading: also a device of an app the module lets read (<see cref="ICloudModule.ReadingGuestApps"/>); the account itself as in <see cref="Require"/>.</summary>
    private static void RequireRead(Actor actor, string app)
    {
        if (!actor.MayRead(app) || (!CloudModules.UsesGeneralSync(app) && actor.DeviceId is not null) || !CloudApps.IsKnown(app))
        {
            throw new NotAllowedException("Dieses Gerät darf diese Daten nicht lesen.");
        }
    }

    private static string Clip(string text, int max) => text.Length <= max ? text : text[..max];
}
