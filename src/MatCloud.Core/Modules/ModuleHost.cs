using MatCloud.Contract;
using MatCloud.Core.Api;
using MatCloud.Core.Business;
using MatCloud.Core.Data;
using MatCloud.Core.Web;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace MatCloud.Core.Modules;

/// <summary>
/// MatCloud's side of the module SDK (<c>MatCloud.Modules</c>): the host services a module may ask for, registered before the modules' own services,
/// the scope a module's housekeeping, erasure and usage get, and the migrations of the modules' own <see cref="ICloudModule.DbContexts"/>.
/// </summary>
public static class ModuleHost
{
    /// <summary>Registers the host services of the SDK (call before <see cref="ICloudModule.AddServices"/>).</summary>
    public static IServiceCollection AddModuleHost(this IServiceCollection services, string connectionString, string dataDirectory)
    {
        services.AddSingleton<IModuleDatabase>(new ModuleDatabase(connectionString));
        services.AddSingleton<IModuleFiles>(new ModuleFiles(dataDirectory));
        services.AddSingleton<IRevisionSignals, HostRevisionSignals>();
        services.AddSingleton<IDeviceRoutes, HostDeviceRoutes>();
        services.AddSingleton<IModuleShell, HostModuleShell>();
        services.AddScoped<ICloudAccounts, HostCloudAccounts>();
        services.AddScoped<ICloudAppSwitch, HostCloudAppSwitch>();
        services.AddScoped<IGeneralSync, HostGeneralSync>();
        services.AddScoped<ICloudStorage, HostCloudStorage>();
        services.AddScoped<ICloudFiles>(sp => new CloudFiles.Host(sp, sp.GetRequiredService<ICloudAppSwitch>(),
            sp.GetRequiredService<Microsoft.AspNetCore.DataProtection.IDataProtectionProvider>()));
        services.AddScoped<ICloudDrives>(sp => new CloudDrives(CloudModules.All, sp, sp.GetRequiredService<ICloudAppSwitch>(), sp.GetRequiredService<ICloudAccounts>(),
            sp.GetRequiredService<ICloudStorage>()));
        return services;
    }

    /// <summary>MatCloud's one database context from the services a member of a module got (MatCloud's own modules only).</summary>
    public static AppDbContext Db(this IServiceProvider services) => services.GetRequiredService<AppDbContext>();

    /// <summary>
    /// The request's services for a member of a module, with <paramref name="db"/> as the <see cref="AppDbContext"/> (MatCloud's own modules take it
    /// from there, in the caller's unit of work); every other service from the scope the context was made in. A context made by hand (tests, tools) has no
    /// scope: then the host services that need nothing but the database (<see cref="IGeneralSync"/>, <see cref="ICloudAppSwitch"/>,
    /// <see cref="IRevisionSignals"/>) are made on it, so a module from a product – which knows only the SDK – still gets its erasure and usage answered.
    /// </summary>
    public static IServiceProvider ServicesFor(AppDbContext db) => new ModuleServices(db.Services, db);

    /// <summary>
    /// Runs the migrations of every module's own <c>DbContext</c> after MatCloud's (at start-up). Each must keep its tables and its migration history in
    /// a schema of its own, never <c>public</c>: one that does not is refused.
    /// </summary>
    public static async Task MigrateModulesAsync(IServiceProvider services, CancellationToken ct = default)
    {
        foreach (var module in CloudModules.All)
        {
            foreach (var type in module.DbContexts)
            {
                var db = (DbContext)services.GetRequiredService(type);
                if (SchemaProblem(db) is { } problem)
                {
                    throw new InvalidOperationException($"{module.GetType().FullName}: {problem}");
                }

                await db.Database.MigrateAsync(ct);
            }
        }
    }

    /// <summary>What is wrong with where a module's context keeps its tables and its history (null: a schema of its own for both).</summary>
    public static string? SchemaProblem(DbContext db)
    {
        var schema = db.Model.GetDefaultSchema();
        if (string.IsNullOrEmpty(schema) || schema == "public")
        {
            return $"{db.GetType().FullName} keeps its tables in the schema public; a module's tables go into a schema of its own (HasDefaultSchema).";
        }

        var relational = db.GetService<IDbContextOptions>().Extensions.OfType<RelationalOptionsExtension>().FirstOrDefault();
        if (relational?.MigrationsHistoryTableSchema != schema)
        {
            return $"{db.GetType().FullName} keeps its migration history outside its schema {schema} (MigrationsHistoryTable(\"{HistoryRepository.DefaultTableName}\", \"{schema}\")).";
        }

        return null;
    }

    /// <summary>
    /// The services a module gets with a context: the scope the context was made in, and – for a context made by hand (the tests, a tool) – the host
    /// services that need nothing but the context (the general sync, the switch of the apps), so a product module's usage and erasure work there too.
    /// </summary>
    private sealed class ModuleServices(IServiceProvider? inner, AppDbContext db) : IServiceProvider
    {
        public object? GetService(Type serviceType)
        {
            if (serviceType == typeof(AppDbContext))
            {
                return db;
            }

            if (serviceType == typeof(IServiceProvider))
            {
                return this;
            }

            if (inner is not null)
            {
                return inner.GetService(serviceType);
            }

            return serviceType == typeof(IGeneralSync) ? new HostGeneralSync(db)
                : serviceType == typeof(ICloudAppSwitch) ? new HostCloudAppSwitch(db)
                : serviceType == typeof(IRevisionSignals) ? new HostRevisionSignals()
                : null;
        }
    }

    private sealed record ModuleDatabase(string ConnectionString) : IModuleDatabase;

    private sealed class ModuleFiles(string dataDirectory) : IModuleFiles
    {
        public string DirectoryOf(string appId)
        {
            if (!CloudApps.IsKnown(appId))
            {
                throw new ArgumentException($"'{appId}' is no app of MatCloud's contract.", nameof(appId));
            }

            var directory = Path.Combine(dataDirectory, appId);
            Directory.CreateDirectory(directory);
            return directory;
        }
    }

    private sealed class HostRevisionSignals : IRevisionSignals
    {
        public string Stream(string appId, long userId) => Revisions.Stream(appId, userId);

        public Task Next(string stream) => RevisionSignals.Next(stream);

        public void Notify(string stream) => RevisionSignals.Notify(stream);

        public Task<long> WaitAsync(string stream, long since, Func<Task<long>> latest, TimeSpan timeout, CancellationToken ct)
            => Revisions.WaitAsync(stream, since, latest, timeout, ct);
    }

    private sealed class HostDeviceRoutes : IDeviceRoutes
    {
        public RouteGroupBuilder ForApp(IEndpointRouteBuilder routes, string appId, bool guests = false) => DeviceEndpoints.ForApp(routes, appId, guests);

        public Actor ActorOf(HttpContext http) => DeviceEndpoints.ActorOf(http);
    }

    private sealed class HostModuleShell(IServiceScopeFactory scopes) : IModuleShell
    {
        public string Layout => "_Layout";

        public string Language => "de";

        public TimeZoneInfo TimeZone => UiDates.Zone;

        public async Task<string?> PublicUrlAsync(HttpContext? http, CancellationToken ct = default)
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            if (http is not null)
            {
                return await DeviceEndpoints.BaseUrlAsync(http, db);
            }

            var platform = scope.ServiceProvider.GetService<MatPlatform.MatPlatformSettings>();
            return (platform?.AppPublicUrl ?? await SystemService.PublicUrlAsync(db, ct))?.TrimEnd('/');
        }
    }

    private sealed class HostCloudAccounts(AppDbContext db, IHttpContextAccessor accessor) : ICloudAccounts
    {
        public Actor? Current
        {
            get
            {
                var http = accessor.HttpContext;
                if (http?.Items[DeviceEndpoints.DeviceItem] is DeviceIdentity device)
                {
                    return device.Actor;
                }

                return http?.Items[CurrentUser.ItemKey] is UserSnapshot user ? new Actor(user.Id, user.IsAdmin) : null;
            }
        }

        public async Task<CloudAccount?> FindAsync(long id, CancellationToken ct = default)
            => Account(await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id, ct));

        public async Task<IReadOnlyDictionary<long, CloudAccount>> FindManyAsync(IEnumerable<long> ids, CancellationToken ct = default)
        {
            var wanted = ids.Distinct().ToList();
            var users = await db.Users.AsNoTracking().Where(u => wanted.Contains(u.Id)).ToListAsync(ct);
            return users.ToDictionary(u => u.Id, u => Account(u)!);
        }

        public async Task<CloudAccount?> FindBySignInNameAsync(string signInName, CancellationToken ct = default)
        {
            var name = (signInName ?? string.Empty).Trim().ToLowerInvariant();
            return name.Length == 0 ? null : Account(await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.UserName == name, ct));
        }

        public async Task<CloudAccount?> FindToShareWithAsync(string typed, CancellationToken ct = default)
            => await FindBySignInNameAsync(typed, ct) is { IsActive: true } account ? account : null;

        private static CloudAccount? Account(User? user)
            => user is null ? null : new CloudAccount(user.Id, user.UserName, user.DisplayName, user.IsAdmin, user.IsActive);
    }

    private sealed class HostCloudStorage(AppDbContext db, BackupStore backups) : ICloudStorage
    {
        public async Task<CloudStorage> OfAsync(long userId, CancellationToken ct = default)
        {
            var storage = await StorageService.OfAsync(db, backups, userId, ct);
            return new CloudStorage(storage.UsedBytes, storage.QuotaBytes, storage.PlanName);
        }

        public Task<string?> ProblemAsync(long userId, long bytes, CancellationToken ct = default) => StorageService.ProblemAsync(db, backups, userId, bytes, ct);
    }

    private sealed class HostCloudAppSwitch(AppDbContext db) : ICloudAppSwitch
    {
        public Task<bool> IsEnabledAsync(string appId, CancellationToken ct = default) => AppService.IsEnabledAsync(db, appId, ct);

        public string SwitchedOffText(string appId) => AppService.SwitchedOffText(appId);
    }

    private sealed class HostGeneralSync(AppDbContext db) : IGeneralSync
    {
        public async Task<IReadOnlyList<SyncEntry>> ItemsAsync(Actor actor, string appId, string collection, CancellationToken ct = default)
            => [.. (await SyncService.ItemsAsync(db, actor, appId, collection, ct)).Select(SyncEntries.ToEntry)];

        public Task<long> LatestAsync(long userId, string appId, CancellationToken ct = default) => SyncService.LatestAsync(db, userId, appId, ct);

        public Task<long> WaitAsync(Actor actor, string appId, long since, TimeSpan timeout, CancellationToken ct = default)
            => SyncService.WaitAsync(db, actor, appId, since, timeout, ct);

        public async Task<IReadOnlyList<SyncWrite>> PushAsync(Actor actor, string appId, IReadOnlyList<SyncEntry> items, CancellationToken ct = default)
        {
            var dtos = items.Select(SyncEntries.ToDto).ToList();
            foreach (var item in dtos)
            {
                if (SyncService.Validate(new SyncPushRequest([item])) is { } problem)
                {
                    throw new InvalidOperationException($"{item.Collection}/{item.Key}: {problem.Message}");
                }
            }

            return Writes(await SyncService.PushAsync(db, actor, appId, new SyncPushRequest(dtos), ct));
        }

        public async Task<IReadOnlyList<SyncWrite>> ChangeAsync(Actor actor, string appId, Func<Task<IReadOnlyList<SyncEntry>>> change,
            CancellationToken ct = default)
            => Writes(await SyncService.ChangeAsync(db, actor, appId, async () => [.. (await change()).Select(SyncEntries.ToDto)], ct));

        public Task<AppUsage> UsageAsync(long userId, string appId, CancellationToken ct = default) => SyncService.UsageAsync(db, userId, appId, ct);

        public Task<AppUsage> TotalUsageAsync(string appId, CancellationToken ct = default) => SyncService.TotalUsageAsync(db, appId, ct);

        public async Task DeleteAsync(long userId, string appId, CancellationToken ct = default)
        {
            await db.SyncItems.Where(i => i.UserId == userId && i.App == appId).ExecuteDeleteAsync(ct);
            RevisionSignals.Notify(Revisions.Stream(appId, userId));
        }

        private static List<SyncWrite> Writes(SyncPushResponse response)
            => [.. response.Results.Select(r => new SyncWrite(r.Collection, r.Key, r.Revision, r.Applied, r.Current is null ? null : SyncEntries.ToEntry(r.Current)))];
    }
}

/// <summary>The item of the general sync between the device contract (<see cref="SyncItemDto"/>) and the module SDK (<see cref="SyncEntry"/>).</summary>
public static class SyncEntries
{
    public static SyncEntry ToEntry(SyncItemDto dto)
        => new(dto.Collection, dto.Key, dto.Data, dto.ContentHash, dto.UpdatedAt, dto.IsDeleted, dto.Source, dto.Revision);

    public static SyncItemDto ToDto(SyncEntry entry) => new()
    {
        Collection = entry.Collection,
        Key = entry.Key,
        Data = entry.Data,
        ContentHash = entry.ContentHash,
        UpdatedAt = entry.UpdatedAt,
        IsDeleted = entry.IsDeleted,
        Source = entry.Source,
        Revision = entry.Revision,
    };
}
