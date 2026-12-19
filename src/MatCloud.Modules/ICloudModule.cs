using Microsoft.AspNetCore.Mvc.ApplicationModels;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace MatCloud.Modules;

/// <summary>
/// An app module of MatCloud: an app of MatCloud's contract with pages in the browser, and with tables, an API for its devices and rules of its own
/// where it needs them. MatCloud compiles every module in by version and installs it once at start-up; an app without a module keeps its data in the
/// general sync and needs no code.
///
/// The rules hold for every module: its business layer checks what the <see cref="Actor"/> may do (an administrator never reads the data of others; a
/// device only the data of its app: <see cref="Actor.MayUse"/>); its device routes start with <c>/api/v1/&lt;app id&gt;</c> and are guarded by
/// <see cref="IDeviceRoutes.ForApp"/>; what its pages fetch starts with <c>/live/&lt;app id&gt;</c>; its pages start with <see cref="Home"/> and use the
/// host's layout (<see cref="IModuleShell.Layout"/>).
///
/// A module from a product's repository (an adapter) compiles against this package only, never against <c>MatCloud.Core</c>: it brings its own storage
/// (<see cref="DbContexts"/>) and asks the host only through the services of this package. A member taking the request's services
/// (<see cref="MaintainAsync"/> …) gets a scope of the host: the module resolves its own services and the host services from it.
/// </summary>
public interface ICloudModule
{
    /// <summary>The app: an id of MatCloud's contract (<c>CloudApps</c>).</summary>
    string AppId { get; }

    /// <summary>The address of its pages in the browser (<c>/&lt;Name&gt;</c>); every page of the module starts with it.</summary>
    string Home { get; }

    /// <summary>An icon of the host's sprite for its menu and its tile.</summary>
    string Icon { get; }

    /// <summary>The title of its menu in the switcher (German).</summary>
    string MenuTitle { get; }

    /// <summary>The partial (in the module's <c>Pages/Shared</c>) that draws the entries of its menu; its model is a bool: whether the menu is the open one.</summary>
    string MenuPartial { get; }

    /// <summary>
    /// The stylesheets of its pages: the host links them in the head of every page under <see cref="Home"/>, after its own styles (MatUi, the
    /// host's), each with a version of its content (<c>?v=</c>). Only the module's own static files: paths under <c>/_content/&lt;assembly&gt;/</c>
    /// (a Razor class library's <c>wwwroot</c>); the start refuses anything else. Empty by default. Since 1.2.
    /// </summary>
    IReadOnlyList<string> Stylesheets => [];

    /// <summary>
    /// The scripts of its pages: the host puts them in the head of every page under <see cref="Home"/> with <c>defer</c> (they run after the page is
    /// parsed, in this order), each with a version of its content. The same paths as <see cref="Stylesheets"/>. A script only one page needs stays in
    /// that page's <c>Scripts</c> section. Empty by default. Since 1.2.
    /// </summary>
    IReadOnlyList<string> Scripts => [];

    /// <summary>
    /// The pages of the module that are an editor whose document carries its look as inline styles (fonts, colours, the place of a shape or a cell): paths
    /// under <see cref="Home"/> (a page and everything under it). Only there the host allows inline styles (<c>style-src 'unsafe-inline'</c>) and fonts as
    /// <c>data:</c>; never inline scripts. Every other page keeps the strict policy. Empty by default. Since 1.4.
    /// </summary>
    IReadOnlyList<string> EditorPages => [];

    /// <summary>
    /// The largest body of a request the module takes (pictures), or null for the default. It raises the limit of the whole server, so keep it small; a
    /// route that takes more raises its own.
    /// </summary>
    long? MaxRequestBodyBytes => null;

    /// <summary>
    /// True for a module that is a web client of the general sync: its devices keep using <c>/api/v1/sync</c>, and its pages read and write the same
    /// items (<see cref="IGeneralSync"/>). False (the default) for a module with an API of its own: its app has no general sync, except the
    /// <see cref="SyncCollections"/>.
    /// </summary>
    bool UsesGeneralSync => false;

    /// <summary>
    /// For a module with an API of its own (<see cref="UsesGeneralSync"/> false): the collections of the general sync its app still keeps there (a list
    /// a device shares with the other devices of the account that is not the module's data). Its devices may read the general sync of the app, and
    /// push only into these collections (a push into another collection is refused with 403 and a German message: the app needs an update). Items of
    /// other collections stay readable until the module removes them. Empty (the default): no general sync. The module counts and deletes these items
    /// itself (<see cref="UsageAsync"/>, <see cref="DeleteDataAsync"/> through <see cref="IGeneralSync"/>).
    /// </summary>
    IReadOnlyList<string> SyncCollections => [];

    /// <summary>
    /// The grant of the module to other apps: the apps (ids of the contract) whose devices reach its data of THEIR account too – through the general
    /// sync with <c>?app=</c>, and through the route groups the module maps with guests (<see cref="IDeviceRoutes.ForApp"/> with <c>guests: true</c>).
    /// Any other route of the module stays its app's own (403 for a guest). Empty (the default): only a device of <see cref="AppId"/>. The grant follows
    /// the switch of the module: while its app is off, the guests get 403 as well. The business layer checks it with <see cref="Actor.MayUse"/> (and
    /// <see cref="Actor.IsOwnApp"/> for what only the app itself does).
    /// </summary>
    IReadOnlyList<string> GuestApps => [];

    /// <summary>
    /// The read-only grant: apps whose devices may READ the module's data of their account (the general sync's changes and wait, and the GET and HEAD
    /// routes of a group mapped with guests), never change it. Empty by default. Checked with <see cref="Actor.MayRead"/> and by
    /// <see cref="IDeviceRoutes.ForApp"/>; it follows the switch of the module like <see cref="GuestApps"/>.
    /// </summary>
    IReadOnlyList<string> ReadingGuestApps => [];

    /// <summary>
    /// The module's say in the general sync of its app (only for a web client of it, <see cref="UsesGeneralSync"/>): asked for every pushed item that
    /// would replace an item there already (a tombstone too) – the push is not older and not into a server collection (<c>cloud-</c>). Null: the item is
    /// not applied, the writer gets the item as it is, exactly as when a newer change was there already. Otherwise the item to store: the cloud takes its
    /// <see cref="SyncEntry.Data"/> and <see cref="SyncEntry.ContentHash"/>; the collection, the key, the time, the delete and the source stay those of the
    /// push. <paramref name="incoming"/> (the default): the last writer wins as it pushed. It decides from the two items alone (no database, no actor) and
    /// holds for every writer: devices, guests and the module's own pages.
    /// </summary>
    SyncEntry? ReviewSyncChange(SyncEntry current, SyncEntry incoming) => incoming;

    /// <summary>
    /// The kinds of files the module opens (an editor, a viewer): the host lists them where a file is shown in another module ("Öffnen in …") and
    /// hands the file over through <see cref="ICloudFiles"/>. Each <see cref="FileHandler.OpenPath"/> is under <see cref="Home"/>; the start refuses one
    /// that is not well-formed. Empty by default. Since 1.3.
    /// </summary>
    IReadOnlyList<FileHandler> FileHandlers => [];

    /// <summary>
    /// The files the module offers to the handlers of other modules (the Drive), made on the request's <paramref name="services"/>; null (the default):
    /// it offers none. The host calls it, never another module. Since 1.3.
    /// </summary>
    ICloudFileSource? FileSource(IServiceProvider services) => null;

    /// <summary>
    /// The grant of a module that keeps the files of the accounts (the Drive) to the MODULES of other apps: the apps whose module may work in the own drive of an
    /// account without the person in the browser (<see cref="ICloudDrives"/>; the notes as files). It says nothing about devices: those of the app get in only
    /// through <see cref="GuestApps"/>. Empty by default. Since 1.7.
    /// </summary>
    IReadOnlyList<string> DriveApps => [];

    /// <summary>
    /// The own drive of <paramref name="account"/> for the module of <paramref name="app"/> (one of <see cref="DriveApps"/>), made on a scope's
    /// <paramref name="services"/>; null (the default): the module keeps no drives. The host calls it, never another module, after it asked the switches of both apps
    /// and the account. Since 1.7.
    /// </summary>
    ICloudDrive? DriveOf(IServiceProvider services, CloudAccount account, string app) => null;

    /// <summary>
    /// The <c>DbContext</c> types the module brings (registered by it in <see cref="AddServices"/>, on the connection of
    /// <see cref="IModuleDatabase"/>). Each keeps its tables in a schema of its own with its own migration history in that schema
    /// (<c>MigrationsHistoryTable("__EFMigrationsHistory", "&lt;schema&gt;")</c>, never <c>public</c>); its migrations are made in the module's
    /// repository and run by the host at start-up, after the host's own. One database, one backup. Empty (the default): no tables of its own.
    /// </summary>
    IReadOnlyList<Type> DbContexts => [];

    /// <summary>Its services (a business layer, a worker, its <see cref="DbContexts"/>); the host services are registered before.</summary>
    void AddServices(IServiceCollection services);

    /// <summary>
    /// The conventions of its pages, if it needs any (a route prefix for the pages of a library that a second host serves at another base path, an
    /// anonymous page). Every page the module adds stays under <see cref="Home"/>. Nothing by default.
    /// </summary>
    void ConfigurePages(PageConventionCollection conventions)
    {
    }

    /// <summary>
    /// Its routes: the device API under <c>/api/v1/&lt;app id&gt;/…</c> (<see cref="IDeviceRoutes.ForApp"/>) and what its pages fetch under
    /// <c>/live/&lt;app id&gt;/…</c> (<c>RequireAuthorization</c>). The host services are in <c>routes.ServiceProvider</c>.
    /// </summary>
    void MapEndpoints(IEndpointRouteBuilder routes);

    /// <summary>The hourly housekeeping (retention …): how many things it removed. <paramref name="services"/> is a scope of the host.</summary>
    Task<int> MaintainAsync(IServiceProvider services, CancellationToken ct);

    /// <summary>
    /// Removes everything the account keeps in this app, for good (the account is deleted, or the person deletes the app's data in the cloud). What
    /// belongs to others with the account (a shared list) follows the module's own rules. <paramref name="services"/> is a scope of the host.
    /// </summary>
    Task DeleteDataAsync(IServiceProvider services, long userId, CancellationToken ct);

    /// <summary>What the account keeps in this app (an administrator sees these numbers, never the data). <paramref name="services"/> is a scope of the host.</summary>
    Task<AppUsage> UsageAsync(IServiceProvider services, long userId, CancellationToken ct);

    /// <summary>What all accounts keep in this app (the overview of the administration). <paramref name="services"/> is a scope of the host.</summary>
    Task<AppUsage> TotalUsageAsync(IServiceProvider services, CancellationToken ct);
}

/// <summary>What an app keeps in MatCloud for one account (or all): how many items, how much, when it changed last.</summary>
public sealed record AppUsage(long Items, long Bytes, DateTime? LastChange)
{
    /// <summary>Nothing kept.</summary>
    public static readonly AppUsage None = new(0, 0, null);
}

/// <summary>The version of the SDK the code was compiled against. A module's assembly references <c>MatCloud.Modules</c> at <c>&lt;Major&gt;.0.0.0</c>; the host refuses another major.</summary>
public static class ModuleSdk
{
    /// <summary>The major of this SDK (a change of a member is a new major).</summary>
    public const int Major = 1;

    /// <summary>The name of the SDK's assembly (and package).</summary>
    public const string AssemblyName = "MatCloud.Modules";
}
