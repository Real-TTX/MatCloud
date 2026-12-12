using MatCloud.Apps.Do.Business;

namespace MatCloud.Apps.Do.Pages.Do;

/// <summary>"Aufgabe hinzufügen" of the menu and the top bar: only the quick add, open; it goes back to the page it came from (the inbox otherwise).</summary>
public sealed class AddModel : DoPageModel
{
    public DoQuickAddModel Editor { get; private set; } = null!;

    public async Task OnGetAsync(string? returnUrl)
    {
        await LoadAsync();
        var back = !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) && !returnUrl.StartsWith("/Do/Add", StringComparison.OrdinalIgnoreCase) ? returnUrl : "/Do/Inbox";
        Editor = new DoQuickAddModel("qa-add", back, new QuickAddDefaults(), Open: true);
    }
}
