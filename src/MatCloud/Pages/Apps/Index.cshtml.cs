using MatCloud.Core.Business;

namespace MatCloud.Pages.Apps;

/// <summary>Meine Apps: what the switcher and the overview show the person, to open and to hide, and the apps they hid, to show again.</summary>
public sealed class IndexModel : AppsPageModel
{
    public IEnumerable<MyAppView> Mine => Apps.Where(a => a.IsMine);

    public IEnumerable<MyAppView> Hidden => Apps.Where(a => a.IsHidden);
}
