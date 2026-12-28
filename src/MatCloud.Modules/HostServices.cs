using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace MatCloud.Modules;

// The services the host offers a module. They are registered before ICloudModule.AddServices: a module takes them by injection, from
// routes.ServiceProvider in MapEndpoints, or from the scope MaintainAsync, DeleteDataAsync and the usage get. Every answer is the host's: a module never
// reaches the host's database, entities or pages any other way.

/// <summary>An account of this MatCloud as a module sees it.</summary>
/// <param name="Id">The account's id: the id a module keys its data by (a person of a product is this id, not a number of its own).</param>
/// <param name="SignInName">The name the account signs in with (lower case; mostly the e-mail).</param>
/// <param name="DisplayName">The name people read.</param>
/// <param name="IsAdmin">An administrator of this MatCloud (who still never reads the data of others).</param>
/// <param name="IsActive">False for a switched-off account.</param>
public sealed record CloudAccount(long Id, string SignInName, string DisplayName, bool IsAdmin, bool IsActive);

/// <summary>The accounts: who acts in this request, and the few answers about other accounts a module may need (names, one account to share with).</summary>
public interface ICloudAccounts
{
    /// <summary>
    /// Who acts in this request: the person signed in in the browser, or the device of a device route (after <see cref="IDeviceRoutes.ForApp"/>'s
    /// guard); null outside a request or for an anonymous one.
    /// </summary>
    Actor? Current { get; }

    /// <summary>An account by its id (null when there is none, or it was deleted).</summary>
    Task<CloudAccount?> FindAsync(long id, CancellationToken ct = default);

    /// <summary>The accounts of these ids that exist (the names of the people a module shows: members, authors, assignees).</summary>
    Task<IReadOnlyDictionary<long, CloudAccount>> FindManyAsync(IEnumerable<long> ids, CancellationToken ct = default);

    /// <summary>An account by its exact sign-in name (case ignored), or null.</summary>
    Task<CloudAccount?> FindBySignInNameAsync(string signInName, CancellationToken ct = default);

    /// <summary>
    /// The one active account a person means when they share something with another person and type what identifies them (a member of a team). The
    /// host decides how it matches (today the exact sign-in name; an e-mail of the account later), so a module never depends on it. Never a list of all
    /// accounts: one exact match or null.
    /// </summary>
    Task<CloudAccount?> FindToShareWithAsync(string typed, CancellationToken ct = default);
}

/// <summary>Whether an app is switched on in this MatCloud (an administrator switches apps off; a switched-off app answers 404 in the browser, 403 to devices).</summary>
public interface ICloudAppSwitch
{
    /// <summary>True when the app is known and switched on.</summary>
    Task<bool> IsEnabledAsync(string appId, CancellationToken ct = default);

    /// <summary>What a device of a switched-off app is told (German).</summary>
    string SwitchedOffText(string appId);
}

/// <summary>The device routes of a module: the guard of MatCloud's device tokens, and the device that called.</summary>
public interface IDeviceRoutes
{
    /// <summary>
    /// The group for the device routes of a module: the protocol header, a valid device token (bearer), a device of exactly <paramref name="appId"/> and
    /// the app switched on – else 401 / 403 with MatCloud's error JSON (<c>{ "message", "field" }</c>, German). The module's grant
    /// (<see cref="ICloudModule.GuestApps"/>, <see cref="ICloudModule.ReadingGuestApps"/>) reaches the group ONLY when <paramref name="guests"/> is true:
    /// a deliberate choice per group. A <see cref="NotAllowedException"/> of the business layer becomes 403 with its message.
    /// </summary>
    RouteGroupBuilder ForApp(IEndpointRouteBuilder routes, string appId, bool guests = false);

    /// <summary>The device of a request inside a group of <see cref="ForApp"/>.</summary>
    Actor ActorOf(HttpContext http);
}

/// <summary>
/// The signals of the streams (the data of one app of one account), in memory, shared by the host and every module: a long poll takes the signal of
/// its stream BEFORE it reads the latest revision, every committed change notifies it after the commit, so no change between the read and the wait is
/// lost. The host notifies a stream when it deletes the data of an app. One instance of the server.
/// </summary>
public interface IRevisionSignals
{
    /// <summary>The name of a stream: the app and the account.</summary>
    string Stream(string appId, long userId);

    /// <summary>The signal the next change of the stream completes.</summary>
    Task Next(string stream);

    /// <summary>Wakes the waiters of the stream (after the commit of a change).</summary>
    void Notify(string stream);

    /// <summary>
    /// Waits for a change of the stream: answers at once when <paramref name="latest"/> is not <paramref name="since"/>, else as soon as a change is
    /// notified and <paramref name="latest"/> moved, at the latest after <paramref name="timeout"/>.
    /// </summary>
    Task<long> WaitAsync(string stream, long since, Func<Task<long>> latest, TimeSpan timeout, CancellationToken ct);
}

/// <summary>The shell of the host around the pages of a module.</summary>
public interface IModuleShell
{
    /// <summary>The layout the pages of a module use (<c>Layout = shell.Layout</c> in the module's <c>_ViewStart</c>). Its <c>ViewData</c> keys: <see cref="AppPage"/>.</summary>
    string Layout { get; }

    /// <summary>The language of the pages ("de").</summary>
    string Language { get; }

    /// <summary>The time zone the pages show dates in.</summary>
    TimeZoneInfo TimeZone { get; }

    /// <summary>
    /// The address of this MatCloud for a browser, without a trailing slash (links in mails, sign-ins of devices, the subject of a push): the public
    /// address of the installation, else the address of <paramref name="http"/>; null outside a request when no public address is set.
    /// </summary>
    Task<string?> PublicUrlAsync(HttpContext? http, CancellationToken ct = default);
}

/// <summary>The <c>ViewData</c> keys the host's layout reads from a page of a module.</summary>
public static class AppPage
{
    /// <summary>The title of the page (string): its <c>h1</c> and the tab title ("Title · App").</summary>
    public const string Title = "Title";

    /// <summary>A line below the title (string).</summary>
    public const string Sub = "PageSub";

    /// <summary>The breadcrumbs (<c>IReadOnlyList&lt;(string Text, string? Url)&gt;</c>).</summary>
    public const string Crumbs = "Crumbs";

    /// <summary>The width of the page (string): "narrow", "wide" or none.</summary>
    public const string Width = "Width";

    /// <summary>More classes on the page's <c>main</c> (string).</summary>
    public const string Class = "PageClass";

    /// <summary>True: the page draws its own head (title, actions) instead of the layout.</summary>
    public const string OwnHead = "OwnHead";
}

/// <summary>
/// The files of a module in the host's data volume (pictures, blobs, a store of its own): one folder per app, in the backup of the volume with the
/// database. A module keeps its files only there, never in another app's folder. Since 1.1.
/// </summary>
public interface IModuleFiles
{
    /// <summary>The folder of the app (<c>&lt;data&gt;/&lt;app id&gt;</c>), made at the first ask; only for an app of MatCloud's contract (else an <see cref="ArgumentException"/>).</summary>
    string DirectoryOf(string appId);
}

/// <summary>The database a module's own <see cref="ICloudModule.DbContexts"/> run on: the host's PostgreSQL (one database, one backup), each in a schema of its own.</summary>
public interface IModuleDatabase
{
    /// <summary>The connection string of the host's PostgreSQL (Npgsql). Never log it.</summary>
    string ConnectionString { get; }
}

/// <summary>The space of an account: what it keeps in the whole cloud (every app, the backups), the space of its plan (null: no limit) and the plan's name.</summary>
public sealed record CloudStorage(long UsedBytes, long? QuotaBytes, string PlanName);

/// <summary>
/// The space of the accounts (their plans): one space per account for everything it keeps in the cloud. A module that stores files asks before it takes
/// more (<see cref="ProblemAsync"/>) and shows the space where it shows its own; the host also refuses a device upload of a module that would not fit
/// (507), but only a module knows the size of an upload in pieces. Since 1.5.
/// </summary>
public interface ICloudStorage
{
    /// <summary>The space of the account and what it keeps now.</summary>
    Task<CloudStorage> OfAsync(long userId, CancellationToken ct = default);

    /// <summary>Why <paramref name="bytes"/> more do not fit into the account's space (German, for the person: answer it with 507), or null when they do.</summary>
    Task<string?> ProblemAsync(long userId, long bytes, CancellationToken ct = default);
}
