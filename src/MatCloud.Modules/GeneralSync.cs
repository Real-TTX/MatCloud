namespace MatCloud.Modules;

/// <summary>
/// An item of the general sync as a module sees it: the data of one app of one account, keyed by collection and key (the JSON of the app in
/// <see cref="Data"/>). The same fields as the item of MatCloud's device contract.
/// </summary>
/// <param name="Collection">The collection (the app chooses its names; <c>cloud-</c> ones are written by the server only).</param>
/// <param name="Key">The key in the collection.</param>
/// <param name="Data">The content as the app defines it; null for a deleted item.</param>
/// <param name="ContentHash">Optional: a hash the app computes over its data.</param>
/// <param name="UpdatedAt">When the item was changed last: the last writer wins.</param>
/// <param name="IsDeleted">A deleted item (tombstone, without data).</param>
/// <param name="Source">The name of the writer (device, or "Web"); set by the host when it stores.</param>
/// <param name="Revision">The revision the host gave it (0 for an item not stored yet).</param>
public sealed record SyncEntry(string Collection, string Key, string? Data, string? ContentHash, DateTimeOffset UpdatedAt, bool IsDeleted = false,
    string? Source = null, long Revision = 0);

/// <summary>What happened to one item a module wrote: stored (with its revision), or kept as it is (<see cref="Current"/>: a newer change was there, or the module's review kept it).</summary>
public sealed record SyncWrite(string Collection, string Key, long Revision, bool Applied, SyncEntry? Current = null);

/// <summary>
/// The general sync for a module's pages (a web client of it, <see cref="ICloudModule.UsesGeneralSync"/>, or a module that keeps
/// <see cref="ICloudModule.SyncCollections"/>): the items of an app of the actor's account, read and written with the same rules as a device's push
/// (last writer wins by <see cref="SyncEntry.UpdatedAt"/>, the module's review, revisions under the lock of the stream, the long polls woken). Every
/// call checks the actor (<see cref="Actor.MayUse"/>, <see cref="Actor.MayRead"/>) and throws <see cref="NotAllowedException"/>.
/// </summary>
public interface IGeneralSync
{
    /// <summary>The live items of one collection (no tombstones).</summary>
    Task<IReadOnlyList<SyncEntry>> ItemsAsync(Actor actor, string appId, string collection, CancellationToken ct = default);

    /// <summary>The highest revision of the app's data of the account (0 when there is none).</summary>
    Task<long> LatestAsync(long userId, string appId, CancellationToken ct = default);

    /// <summary>The long poll: the latest revision as soon as it is not <paramref name="since"/> any more, at the latest after <paramref name="timeout"/>.</summary>
    Task<long> WaitAsync(Actor actor, string appId, long since, TimeSpan timeout, CancellationToken ct = default);

    /// <summary>Stores items like a push of the actor (each within the limits of an item of the contract).</summary>
    Task<IReadOnlyList<SyncWrite>> PushAsync(Actor actor, string appId, IReadOnlyList<SyncEntry> items, CancellationToken ct = default);

    /// <summary>
    /// A change made from the items as they are: <paramref name="change"/> runs under the lock of the stream – it reads the current items
    /// (<see cref="ItemsAsync"/>) and returns the items to store –, so no device's push slips in between what it read and what it writes (a merge per
    /// field). Nothing returned: nothing stored.
    /// </summary>
    Task<IReadOnlyList<SyncWrite>> ChangeAsync(Actor actor, string appId, Func<Task<IReadOnlyList<SyncEntry>>> change, CancellationToken ct = default);

    /// <summary>What an account keeps in an app of the general sync (tombstones not counted).</summary>
    Task<AppUsage> UsageAsync(long userId, string appId, CancellationToken ct = default);

    /// <summary>What all accounts keep in an app of the general sync.</summary>
    Task<AppUsage> TotalUsageAsync(string appId, CancellationToken ct = default);

    /// <summary>Removes every item of the app of the account, for good (no tombstones), and wakes its stream.</summary>
    Task DeleteAsync(long userId, string appId, CancellationToken ct = default);
}
