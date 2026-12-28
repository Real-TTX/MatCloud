using MatCloud.Contract;
using MatCloud.Core.Business;

namespace MatCloud.Pages.Apps;

/// <summary>
/// Alle Apps, the store of this MatCloud: the apps with pages in the browser, to add to the person's own, and the apps for their devices, which come by
/// themselves once they keep something here.
/// </summary>
public sealed class AllModel : AppsPageModel
{
    // servers of a company that connect to an account: nothing a person looks for in a store
    private static readonly string[] Servers = [CloudApps.MatBillServer, CloudApps.MatPaperServer, CloudApps.MatBizServer, CloudApps.MatNoteServer, CloudApps.MatDriveServer,
        CloudApps.MatFileServer];

    public IEnumerable<MyAppView> WebApps => Apps.Where(a => a.App.Home is not null);

    public IEnumerable<MyAppView> DeviceApps => Apps.Where(a => a.App.Home is null && !Servers.Contains(a.App.Id))
        .OrderBy(a => a.App.Name, StringComparer.CurrentCultureIgnoreCase);
}
