using System.Reflection;
using MatCloud.Contract;
using Microsoft.EntityFrameworkCore;

namespace MatCloud.Core.Modules;

/// <summary>
/// A module of MatCloud's own repository (<c>src/Apps</c>) that keeps its tables in MatCloud's one model (<see cref="Data.AppDbContext"/>, one
/// migration history in the host). Only MatCloud's own modules may: a module from a product's repository compiles against <c>MatCloud.Modules</c>
/// alone and brings its own <see cref="ICloudModule.DbContexts"/> (MatDesign docs/PRODUCT-MODULES.md, section 2). Feature stop: no new module is
/// written here (docs/MODULES.md).
/// </summary>
public interface IBuiltInCloudModule : ICloudModule
{
    /// <summary>Its tables and sequences in the one database (the host's migrations contain them).</summary>
    void ConfigureModel(ModelBuilder model);
}

/// <summary>The modules of this installation. The host installs them once, before the database is used (also in the design-time factory and in tests).</summary>
public static class CloudModules
{
    /// <summary>The <c>AssemblyMetadata</c> every assembly built in MatCloud's repository carries (Directory.Build.props).</summary>
    public const string RepositoryKey = "MatCloudRepository";

    public const string Repository = "Real-TTX/MatCloud";

    private static IReadOnlyList<ICloudModule> _all = [];

    public static IReadOnlyList<ICloudModule> All => _all;

    /// <summary>
    /// Installs the modules (the same set again changes nothing; the model of the database is built from them). Refuses a module that does not keep
    /// the rules of the SDK (<see cref="Problems(ICloudModule)"/>): MatCloud does not start with it, so a mismatch fails in CI, never in production.
    /// </summary>
    public static void Install(params ICloudModule[] modules)
    {
        if (_all.Count > 0)
        {
            if (_all.Select(m => m.AppId).SequenceEqual(modules.Select(m => m.AppId)))
            {
                return;
            }

            throw new InvalidOperationException("The modules of MatCloud are installed already, with another set.");
        }

        var problems = modules.SelectMany(Problems)
            .Concat(modules.GroupBy(m => m.AppId).Where(g => g.Count() > 1).Select(g => $"Two modules for the app '{g.Key}'."))
            .Concat(modules.SelectMany(m => m.FileHandlers).GroupBy(h => h.Id, StringComparer.Ordinal).Where(g => g.Count() > 1)
                .Select(g => $"Two file handlers '{g.Key}'."))
            .ToList();
        if (problems.Count > 0)
        {
            throw new InvalidOperationException("MatCloud refuses its modules:" + Environment.NewLine + string.Join(Environment.NewLine, problems));
        }

        _all = modules;
    }

    private static IReadOnlyList<IBuiltInCloudModule> _retired = [];

    /// <summary>
    /// MatCloud's own modules that a module from their product replaced and that are not deleted yet (<see cref="Retire"/>): their tables stay in the
    /// model, read only, so that the new module moves their data and nothing is dropped by a migration; nothing else of them runs.
    /// </summary>
    public static IReadOnlyList<IBuiltInCloudModule> Retired => _retired;

    /// <summary>
    /// Retires MatCloud's own modules: only their tables stay (<see cref="IBuiltInCloudModule.ConfigureModel"/>, read only); no services, routes,
    /// housekeeping, menu or pages (the host leaves their assembly out of its application parts), and their app belongs to the installed module of its
    /// product. Called after <see cref="Install"/>, with modules whose app has an installed module.
    /// </summary>
    public static void Retire(params IBuiltInCloudModule[] modules)
    {
        var orphans = modules.Where(m => Find(m.AppId) is null || ReferenceEquals(Find(m.AppId), m)).Select(m => m.AppId).ToList();
        if (orphans.Count > 0)
        {
            throw new InvalidOperationException("A retired module needs the installed module of its product for its app: " + string.Join(", ", orphans));
        }

        _retired = modules;
    }

    /// <summary>The names of the assemblies of the retired modules (their pages, partials and scripts are not served).</summary>
    public static IReadOnlySet<string> RetiredAssemblies => _retired.Select(m => m.GetType().Assembly.GetName().Name!).ToHashSet(StringComparer.Ordinal);

    private static IReadOnlyList<(string App, string Guest)> _grants = [];

    /// <summary>The grants of the host (<see cref="Grant"/>): the app whose module is reached, and the app whose devices reach it.</summary>
    public static IReadOnlyList<(string App, string Guest)> Grants => _grants;

    /// <summary>
    /// Grants the host makes beside those of the modules (<see cref="ICloudModule.GuestApps"/>), for an app the installed version of a module from its
    /// product does not name yet. Such a guest is one like the module's own: only the data of its own account, only the route groups mapped with guests,
    /// 403 while the module's app is off. Called after <see cref="Install"/>, with every grant at once (the host's list of modules names them); a line
    /// goes when the module names the guest itself.
    /// </summary>
    public static void Grant(params (string App, string Guest)[] grants)
    {
        var wrong = grants.Where(g => Find(g.App) is null || !CloudApps.IsKnown(g.Guest) || g.App == g.Guest).Select(g => $"{g.Guest} -> {g.App}").ToList();
        if (wrong.Count > 0)
        {
            throw new InvalidOperationException("A grant needs an installed module and another app of the contract: " + string.Join(", ", wrong));
        }

        _grants = [.. grants];
    }

    /// <summary>What is wrong with a module (empty: nothing), read from its assembly.</summary>
    public static IReadOnlyList<string> Problems(ICloudModule module)
    {
        var assembly = module.GetType().Assembly;
        var repository = assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == RepositoryKey)?.Value;
        var name = module.GetType().FullName ?? module.GetType().Name;
        return
        [
            .. Problems(name, assembly.GetReferencedAssemblies(), repository, module is IBuiltInCloudModule, module.DbContexts),
            .. module.Stylesheets.Concat(module.Scripts).Where(path => !IsOwnFile(path))
                .Select(path => $"{name}: '{path}' is no file of a module (a path under /_content/<assembly>/)."),
            .. CloudFiles.Problems(module),
            .. module.EditorPages.Where(page => !IsPageOf(module, page))
                .Select(page => $"{name}: the editor page '{page}' is no page of the module (a path under {module.Home}, no query)."),
        ];
    }

    /// <summary>A path of a page under the module's <see cref="ICloudModule.Home"/>: no query, no way out of it.</summary>
    public static bool IsPageOf(ICloudModule module, string page)
        => Web.Menu.Under(page, module.Home) && !page.Contains('?') && !page.Contains("..", StringComparison.Ordinal) && !page.Contains("//", StringComparison.Ordinal);

    /// <summary>
    /// True for a page an installed module names as an editor (<see cref="ICloudModule.EditorPages"/>): the only pages whose answer allows inline styles
    /// (SecurityHeaders).
    /// </summary>
    public static bool IsEditorPage(string? path) => IsEditorPage(_all, path);

    /// <summary>The same for other modules than the installed ones (the tests).</summary>
    public static bool IsEditorPage(IEnumerable<ICloudModule> modules, string? path)
        => path is not null && modules.Any(m => m.EditorPages.Any(page => IsPageOf(m, page) && Web.Menu.Under(path, page)));

    /// <summary>
    /// The rules of the SDK for a module (MatDesign docs/PRODUCT-MODULES.md, section 1a, rule 3): it was compiled against <c>MatCloud.Modules</c> of
    /// this major; a module from outside MatCloud's repository references nothing of MatCloud but <c>MatCloud.Modules</c> (never <c>MatCloud.Core</c>),
    /// keeps no tables in MatCloud's model and names only <c>DbContext</c> types as its own storage.
    /// </summary>
    public static IReadOnlyList<string> Problems(string module, IEnumerable<AssemblyName> references, string? repository, bool builtIn,
        IEnumerable<Type> dbContexts)
    {
        var problems = new List<string>();
        var list = references.ToList();
        var sdk = list.FirstOrDefault(r => r.Name == ModuleSdk.AssemblyName);
        if (sdk is null)
        {
            problems.Add($"{module}: does not reference {ModuleSdk.AssemblyName}.");
        }
        else if (sdk.Version?.Major != ModuleSdk.Major)
        {
            problems.Add($"{module}: built against {ModuleSdk.AssemblyName} {sdk.Version?.Major}.x, this MatCloud speaks {ModuleSdk.Major}.x (take the module's version for this major).");
        }

        if (repository != Repository)
        {
            foreach (var reference in list.Where(r => r.Name is { } name && name != ModuleSdk.AssemblyName
                         && (name == "MatCloud" || name.StartsWith("MatCloud.", StringComparison.Ordinal))))
            {
                problems.Add($"{module}: a module from outside MatCloud's repository references {reference.Name}; it may reference only {ModuleSdk.AssemblyName}.");
            }

            if (builtIn)
            {
                problems.Add($"{module}: only MatCloud's own modules keep tables in MatCloud's model; a product module brings its own DbContext (DbContexts).");
            }
        }

        foreach (var type in dbContexts)
        {
            if (!typeof(DbContext).IsAssignableFrom(type))
            {
                problems.Add($"{module}: {type.FullName} in DbContexts is no DbContext.");
            }
        }

        return problems;
    }

    /// <summary>A static file of a module: <c>/_content/&lt;assembly&gt;/…</c>, no way out of it, no address of another site.</summary>
    public static bool IsOwnFile(string path)
        => path.StartsWith("/_content/", StringComparison.Ordinal) && path.Length > "/_content/".Length && !path.Contains("..", StringComparison.Ordinal)
           && !path.Contains("//", StringComparison.Ordinal) && !path.Contains('\\') && !path.Contains(':');

    public static ICloudModule? Find(string? appId) => _all.FirstOrDefault(m => m.AppId == appId);

    /// <summary>The module whose pages a path belongs to (under its <see cref="ICloudModule.Home"/>), or null for a page of the host.</summary>
    public static ICloudModule? ForPath(string? path) => ForPath(_all, path);

    public static ICloudModule? ForPath(IEnumerable<ICloudModule> modules, string? path) => modules.FirstOrDefault(m => Web.Menu.Under(path ?? "/", m.Home));

    /// <summary>True when the app has a module (pages in the browser); false: it keeps its data in the general sync and has no pages.</summary>
    public static bool HasModule(string? appId) => Find(appId) is not null;

    /// <summary>
    /// True when the app's devices use the general sync: no module, a module that is a web client of it (ThixNote), or a module with an API of its own
    /// that keeps some collections there (<see cref="ICloudModule.SyncCollections"/>).
    /// </summary>
    public static bool UsesGeneralSync(string? appId) => Find(appId) is not { } module || module.UsesGeneralSync || module.SyncCollections.Count > 0;

    /// <summary>True when the general sync of the app takes a push into <paramref name="collection"/>: every collection, unless a module with an API of its own keeps only some.</summary>
    public static bool KeepsInGeneralSync(string appId, string collection)
        => Find(appId) is not { } module || module.UsesGeneralSync || module.SyncCollections.Contains(collection, StringComparer.Ordinal);

    /// <summary>True when the module of <paramref name="appId"/> lets the devices of <paramref name="guestApp"/> in (<see cref="ICloudModule.GuestApps"/>), or the host does (<see cref="Grant"/>).</summary>
    public static bool IsGuest(string appId, string? guestApp)
        => guestApp is not null && Find(appId) is { } module && (module.GuestApps.Contains(guestApp, StringComparer.Ordinal) || _grants.Contains((appId, guestApp)));

    /// <summary>True when the module of <paramref name="appId"/> lets the devices of <paramref name="guestApp"/> read its data (a full guest may too).</summary>
    public static bool IsReadingGuest(string appId, string? guestApp)
        => IsGuest(appId, guestApp)
           || (guestApp is not null && Find(appId) is { } module && module.ReadingGuestApps.Contains(guestApp, StringComparer.Ordinal));

    /// <summary>The actor of a device of <paramref name="app"/>, with the grants of the installed modules and of the host to its app (<see cref="Actor.GuestOf"/>, <see cref="Actor.ReadingGuestOf"/>).</summary>
    public static Actor DeviceActor(long userId, bool isAdmin, long deviceId, string deviceName, string app) => new(userId, isAdmin, deviceId, deviceName, app)
    {
        GuestOf = [.. _all.Where(m => IsGuest(m.AppId, app)).Select(m => m.AppId)],
        ReadingGuestOf = [.. _all.Where(m => m.ReadingGuestApps.Contains(app, StringComparer.Ordinal)).Select(m => m.AppId)],
    };
}
