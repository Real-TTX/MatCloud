using MatCloud.Core.Business;
using MatCloud.Core.Web;
using MatPlatform;

namespace MatCloud.Pages;

/// <summary>
/// The overview, in the manner of a cloud's start page: a greeting with what the person keeps, a large tile for each of their own apps with pages (its
/// icon and colour, how much it keeps, the latest change), the bar of what is kept, the computers, and the apps of the general sync in which the person
/// has data. Which apps are theirs, and which they hid: <see cref="AppChoices"/>. Nothing of other accounts: an administrator sees their own data here too. A visitor who is not signed in gets the welcome page instead
/// (<c>_Welcome</c>): what MatCloud is, the apps that are on, how to start, and the way to register or sign in.
/// </summary>
public sealed class IndexModel(MatPlatformSettings platform, MailSetup mail, BackupStore backups) : AppPageModel
{
    /// <summary>False for a visitor: the page shows the welcome page.</summary>
    public bool SignedIn => Me.IsAuthenticated;

    /// <summary>The apps that are on (the welcome page shows them).</summary>
    public IReadOnlyList<AppView> PublicApps { get; private set; } = [];

    /// <summary>A visitor can create an account: on the welcome page (open registration and a mail server for the link) or at MatIdentity.</summary>
    public bool CanRegister { get; private set; }

    /// <summary>The welcome page's apps with pages of their own in the browser.</summary>
    public IEnumerable<AppView> PublicWebApps => PublicApps.Where(a => a.Home is not null);

    /// <summary>The welcome page's apps that only keep their data in step.</summary>
    public IEnumerable<AppView> PublicSyncApps => PublicApps.Where(a => a.Home is null);

    /// <summary>How many computers the tile lists.</summary>
    public const int ComputersShown = 3;

    public IReadOnlyList<MyAppView> Apps { get; private set; } = [];

    public MyData Data { get; private set; } = new([], 0, 0, 0, null);

    /// <summary>The space of the person's plan.</summary>
    public AccountStorage? Storage { get; private set; }

    public IReadOnlyList<ComputerView> Computers { get; private set; } = [];

    /// <summary>The person's own apps that have pages, in the order of the contract: a tile each.</summary>
    public IEnumerable<MyAppView> WebApps => Apps.Where(a => a.IsMine && a.App.Home is not null);

    /// <summary>The apps of the general sync without pages of their own, in which the person keeps something and which they did not hide.</summary>
    public IEnumerable<MyAppView> SyncApps => Data.Apps.Where(a => a.IsMine && a.App.Home is null);

    public int Devices => Data.Devices;

    /// <summary>The first word of the person's name, for the greeting.</summary>
    public string FirstName => FirstNameOf(Me.DisplayName);

    /// <summary>"Alex" of "Alex Beispiel"; of a name that is an e-mail address the part before the @ ("Admin" of "admin@example.com").</summary>
    public static string FirstNameOf(string displayName)
    {
        var first = displayName.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;
        var at = first.IndexOf('@');
        if (at > 0)
        {
            first = first[..at];
            first = char.ToUpper(first[0], System.Globalization.CultureInfo.CurrentCulture) + first[1..];
        }

        return first;
    }

    public string DisplayName => Me.DisplayName;

    /// <summary>The address of this MatCloud as the browser reached it (what an app needs).</summary>
    public string ServerAddress => $"{Request.Scheme}://{Request.Host}{Request.PathBase}";

    public async Task OnGetAsync()
    {
        var ct = HttpContext.RequestAborted;
        if (!SignedIn)
        {
            PublicApps = await AppService.EnabledAppsAsync(Db, ct);
            CanRegister = platform.IdentityEnabled || await RegistrationService.AvailableAsync(Db, mail, ct);
            return;
        }

        Apps = await AppService.MineAsync(Db, Actor, ct);
        Computers = await DeviceService.ComputersAsync(Db, Actor, ct);
        Data = AppService.MyDataOf(Apps, Computers.Count);
        Storage = await StorageService.OfAsync(Db, backups, Actor.UserId, ct);
    }
}
