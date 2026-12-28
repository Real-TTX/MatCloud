using Microsoft.AspNetCore.Mvc;
using MatCloud.Core.Bridging;
using MatCloud.Core.Business;
using MatCloud.Core.Web;

namespace MatCloud.Pages.Account;

/// <summary>The tab "Brücken": the addresses the apps of the account at home are reachable under. A bridge is made in the app; here it is removed.</summary>
public sealed class BridgesModel(BridgeSettings settings, BridgeRegistry registry) : AppPageModel
{
    public IReadOnlyList<BridgeView> Items { get; private set; } = [];

    /// <summary>Why this account can have no bridge, or null.</summary>
    public string? Unavailable { get; private set; }

    public async Task OnGetAsync()
    {
        Unavailable = await BridgeService.UnavailableAsync(Db, Actor.UserId, settings, HttpContext.RequestAborted);
        Items = settings.Enabled ? await BridgeService.ListAsync(Db, Actor, settings, registry, HttpContext.RequestAborted) : [];
    }

    public async Task<IActionResult> OnPostRemoveAsync(long id)
    {
        var outcome = await BridgeService.RemoveAsync(Db, Actor, id, ct: HttpContext.RequestAborted);
        if (outcome.NotFound)
        {
            return NotFound();
        }

        Flash("Die Brücke wurde entfernt.");
        return RedirectToPage();
    }
}
