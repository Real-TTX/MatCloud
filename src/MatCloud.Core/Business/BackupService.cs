using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using MatCloud.Contract;
using MatCloud.Contract.Backups;

namespace MatCloud.Core.Business;

/// <summary>
/// Where the backups of the apps lie (a singleton): <c>&lt;data&gt;/backups/&lt;user id&gt;/&lt;app&gt;/&lt;id&gt;.bin</c> with <c>&lt;id&gt;.json</c> beside it
/// (name, device, size, SHA-256). No table: the bytes and what describes them stay together in the volume, in its backup, and an account or an app
/// that goes takes its folder with it. <c>MATCLOUD_BACKUP_QUOTA_GB</c> is the space of an account (default 10, 0 = none).
/// </summary>
public sealed class BackupStore
{
    private readonly ConcurrentDictionary<long, SemaphoreSlim> _locks = new();

    public BackupStore(string dataDirectory, long? quotaBytes = null)
    {
        Root = Path.Combine(dataDirectory, "backups");
        QuotaBytes = quotaBytes ?? QuotaFromEnvironment();
    }

    public string Root { get; }

    /// <summary>The space of an account for its backups in bytes; null = none.</summary>
    public long? QuotaBytes { get; }

    internal string FolderOf(long userId, string app) => Path.Combine(Root, userId.ToString(CultureInfo.InvariantCulture), app);

    internal string AccountFolder(long userId) => Path.Combine(Root, userId.ToString(CultureInfo.InvariantCulture));

    /// <summary>One upload or removal at a time per account: the space and the keeping are decided on what is really there.</summary>
    internal SemaphoreSlim LockOf(long userId) => _locks.GetOrAdd(userId, _ => new SemaphoreSlim(1, 1));

    private static long? QuotaFromEnvironment()
    {
        var gb = long.TryParse(Environment.GetEnvironmentVariable("MATCLOUD_BACKUP_QUOTA_GB"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : 10;
        return gb <= 0 ? null : gb * 1024 * 1024 * 1024;
    }
}

/// <summary>The answer of an upload: the backup, or the HTTP status and the German message (at a field for 400).</summary>
public sealed record BackupResult(BackupInfo? Backup, int Status, string? Error = null, string? Field = null)
{
    public bool Ok => Backup is not null;

    public static BackupResult Fail(int status, string error, string? field = null) => new(null, status, error, field);
}

/// <summary>What is kept beside the bytes of a backup.</summary>
internal sealed record BackupRecord(string Id, string Name, long Size, DateTimeOffset CreatedAt, long? DeviceId, string DeviceName, bool Encrypted, string Sha256);

/// <summary>
/// Backups to MatCloud (MatCloud.Contract.Backups, docs/CONTRACT.md "Backups"): a service of the platform for every app. A device keeps backups of its
/// app in its account; every device of that app in the account sees and restores them (a new computer gets the library back); the account sees them
/// in the browser. An administrator sees nothing of another account's backups. The last <c>keep</c> of an app and device stay, the oldest go first.
/// </summary>
public static class BackupService
{
    private const string Data = ".bin";
    private const string Meta = ".json";
    private const string Part = ".part";

    private static readonly JsonSerializerOptions MetaJson = new(JsonSerializerDefaults.Web);

    /// <summary>The backups of <paramref name="app"/> in the account of <paramref name="actor"/> (a device: only its own app), the newest first.</summary>
    public static BackupList List(BackupStore store, Actor actor, string app)
    {
        if (!actor.IsOwnApp(app) || !CloudApps.IsKnown(app))
        {
            throw new NotAllowedException("Diese Sicherungen gehören zu einer anderen App.");
        }

        var items = Records(store, actor.UserId, app)
            .OrderByDescending(r => r.CreatedAt)
            .Select(r => Info(r, actor))
            .ToList();
        return new BackupList(items, UsedBytes(store, actor.UserId), store.QuotaBytes, BackupContract.DefaultKeep);
    }

    /// <summary>The bytes of every backup of the account (every app).</summary>
    public static long UsedBytes(BackupStore store, long userId)
    {
        var folder = new DirectoryInfo(store.AccountFolder(userId));
        return folder.Exists ? folder.EnumerateFiles("*" + Data, SearchOption.AllDirectories).Sum(f => f.Length) : 0;
    }

    /// <summary>Why a name cannot be a backup's, or null.</summary>
    public static string? NameProblem(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "Die Sicherung braucht einen Namen.";
        }

        if (name.Length > BackupContract.MaxNameLength)
        {
            return $"Der Name ist länger als {BackupContract.MaxNameLength} Zeichen.";
        }

        return name.Any(c => char.IsControl(c) || c is '/' or '\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|') || name.Trim() is "." or ".."
            ? "Der Name darf keine Zeichen wie / \\ : * ? \" < > | enthalten."
            : null;
    }

    /// <summary>
    /// Stores a backup of the device's app from <paramref name="content"/> (<paramref name="length"/>: the announced size, if any), then removes the
    /// oldest of this app and device beyond <paramref name="keep"/>. Only a device: the browser restores nothing and backs nothing up.
    /// <paramref name="planFreeBytes"/>: what the plan of the account still has free (StorageService; null: no limit) – the backup fits into it and into
    /// <see cref="BackupStore.QuotaBytes"/>.
    /// </summary>
    public static async Task<BackupResult> UploadAsync(BackupStore store, Actor actor, string? name, int? keep, bool encrypted, long? length, Stream content, CancellationToken ct,
        long? planFreeBytes = null)
    {
        if (actor.DeviceId is null || actor.App is null)
        {
            throw new NotAllowedException("Sicherungen kommen nur von einem Gerät.");
        }

        if (NameProblem(name) is { } problem)
        {
            return BackupResult.Fail(400, problem, "name");
        }

        var kept = keep ?? BackupContract.DefaultKeep;
        if (kept is < 1 or > BackupContract.DefaultKeep)
        {
            return BackupResult.Fail(400, $"Es bleiben 1 bis {BackupContract.DefaultKeep} Sicherungen je App und Gerät.", "keep");
        }

        if (length > BackupContract.MaxBackupBytes)
        {
            return TooLarge();
        }

        var gate = store.LockOf(actor.UserId);
        await gate.WaitAsync(ct);
        try
        {
            // the space: what the account has now, the oldest of this device that this upload will push out counted as free already
            var free = long.MaxValue;
            if (store.QuotaBytes is not null || planFreeBytes is not null)
            {
                var leaving = Records(store, actor.UserId, actor.App).Where(r => r.DeviceId == actor.DeviceId)
                    .OrderByDescending(r => r.CreatedAt).Skip(kept - 1).Sum(r => r.Size);
                if (store.QuotaBytes is { } quota)
                {
                    free = quota - UsedBytes(store, actor.UserId) + leaving;
                }

                if (planFreeBytes is { } plan)
                {
                    free = Math.Min(free, plan + leaving);
                }

                if (length > free || free <= 0)
                {
                    return SpaceFull();
                }
            }

            var folder = store.FolderOf(actor.UserId, actor.App);
            Directory.CreateDirectory(folder);
            var id = Guid.NewGuid().ToString("N");
            var part = Path.Combine(folder, id + Part);
            long size = 0;
            string sha256;
            try
            {
                await using (var file = new FileStream(part, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous))
                using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
                {
                    var buffer = new byte[81920];
                    int read;
                    while ((read = await content.ReadAsync(buffer, ct)) > 0)
                    {
                        size += read;
                        if (size > BackupContract.MaxBackupBytes)
                        {
                            File.Delete(part);
                            return TooLarge();
                        }

                        if (size > free)
                        {
                            File.Delete(part);
                            return SpaceFull();
                        }

                        hash.AppendData(buffer, 0, read);
                        await file.WriteAsync(buffer.AsMemory(0, read), ct);
                    }

                    sha256 = Convert.ToHexStringLower(hash.GetHashAndReset());
                }
            }
            catch
            {
                File.Delete(part);
                throw;
            }

            if (length is { } announced && announced != size)
            {
                File.Delete(part);
                return BackupResult.Fail(400, "Die Sicherung kam nicht vollständig an. Bitte noch einmal senden.");
            }

            var record = new BackupRecord(id, name!.Trim(), size, DateTimeOffset.UtcNow, actor.DeviceId, actor.DeviceName ?? actor.Source, encrypted, sha256);
            await File.WriteAllTextAsync(Path.Combine(folder, id + Meta), JsonSerializer.Serialize(record, MetaJson), ct);
            File.Move(part, Path.Combine(folder, id + Data));

            foreach (var old in Records(store, actor.UserId, actor.App).Where(r => r.DeviceId == actor.DeviceId).OrderByDescending(r => r.CreatedAt).Skip(kept))
            {
                Remove(folder, old.Id);
            }

            return new BackupResult(Info(record, actor), 201);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>The file of a backup and what describes it, or null (unknown, or of another app or account).</summary>
    public static (string Path, BackupInfo Info)? Find(BackupStore store, Actor actor, string app, string? id)
    {
        if (!actor.IsOwnApp(app) || !CloudApps.IsKnown(app) || !IsId(id))
        {
            return null;
        }

        var folder = store.FolderOf(actor.UserId, app);
        var data = Path.Combine(folder, id + Data);
        var record = Read(Path.Combine(folder, id + Meta));
        return record is null || !File.Exists(data) ? null : (data, Info(record, actor));
    }

    /// <summary>Removes one backup; false when there is none (unknown, or of another app or account).</summary>
    public static async Task<bool> DeleteAsync(BackupStore store, Actor actor, string app, string? id, CancellationToken ct)
    {
        if (Find(store, actor, app, id) is null)
        {
            return false;
        }

        var gate = store.LockOf(actor.UserId);
        await gate.WaitAsync(ct);
        try
        {
            Remove(store.FolderOf(actor.UserId, app), id!);
            return true;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Removes every backup of an app of an account (its data in the cloud deleted), or of every app (<paramref name="app"/> null: the account goes).</summary>
    public static void DeleteAll(BackupStore store, long userId, string? app)
    {
        var folder = app is null ? store.AccountFolder(userId) : store.FolderOf(userId, app);
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private static BackupResult TooLarge() =>
        BackupResult.Fail(413, $"Die Sicherung ist größer als {BackupContract.MaxBackupBytes / (1024 * 1024 * 1024)} GB.");

    private static BackupResult SpaceFull() =>
        BackupResult.Fail(507, "Für diese Sicherung ist der Speicher des Kontos zu voll. Alte Sicherungen unter Apps und Daten löschen oder die Administration um mehr Speicher bitten.");

    private static bool IsId(string? id) => id is { Length: 32 } && id.All(char.IsAsciiHexDigitLower);

    private static BackupInfo Info(BackupRecord r, Actor actor) =>
        new(r.Id, r.Name, r.Size, r.CreatedAt, r.DeviceName, r.Encrypted, r.Sha256, actor.DeviceId is { } device && r.DeviceId == device);

    private static IEnumerable<BackupRecord> Records(BackupStore store, long userId, string app)
    {
        var folder = store.FolderOf(userId, app);
        if (!Directory.Exists(folder))
        {
            yield break;
        }

        foreach (var meta in Directory.EnumerateFiles(folder, "*" + Meta))
        {
            if (Read(meta) is { } record && File.Exists(Path.ChangeExtension(meta, Data)))
            {
                yield return record;
            }
        }
    }

    private static BackupRecord? Read(string path)
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<BackupRecord>(File.ReadAllText(path), MetaJson) : null;
        }
        catch (Exception e) when (e is JsonException or IOException)
        {
            return null;
        }
    }

    private static void Remove(string folder, string id)
    {
        File.Delete(Path.Combine(folder, id + Data));
        File.Delete(Path.Combine(folder, id + Meta));
    }
}
