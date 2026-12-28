using Microsoft.AspNetCore.Mvc;
using MatCloud.Core.Bridging;
using MatCloud.Core.Business;
using MatCloud.Core.Web;
using MatPlatform;

namespace MatCloud.Pages.Admin;

/// <summary>
/// The bridges of every account (administrators only): the domain (<c>MATCLOUD_BRIDGE_DOMAIN</c>), a warning when it shares MatCloud's own domain, and every
/// bridge with its account to remove.
/// </summary>
public sealed class BridgesModel(BridgeSettings settings, BridgeRegistry registry, MatPlatformSettings platform) : AppPageModel
{
    public BridgeSettings Settings => settings;

    public ToolbarModel Toolbar { get; private set; } = null!;

    public IReadOnlyList<BridgeView> Items { get; private set; } = [];

    /// <summary>MatCloud's own host lies under the same domain: a bridged page could set cookies for it.</summary>
    public bool SharesDomain { get; private set; }

    public async Task OnGetAsync()
    {
        var ct = HttpContext.RequestAborted;
        var search = ListQuery.Text(Request, "q");
        var (items, total) = await BridgeService.ListAllAsync(Db, Actor, settings, registry, search, ct);
        Items = items;
        SharesDomain = settings.SharesDomainWith(BridgeSettings.HostOf(platform.AppPublicUrl ?? await SystemService.PublicUrlAsync(Db, ct)) ?? Request.Host.Host);
        Toolbar = new ToolbarModel
        {
            Id = "bridges",
            Action = "/Admin/Bridges",
            Label = "Brücken",
            Search = search,
            SearchPlaceholder = "Brücken durchsuchen",
            Total = total,
            Matching = items.Count,
            Noun = "Brücken",
            NounOne = "Brücke",
        };
    }

    public async Task<IActionResult> OnPostRemoveAsync(long id)
    {
        var outcome = await BridgeService.RemoveAsync(Db, Actor, id, any: true, HttpContext.RequestAborted);
        if (outcome.NotFound)
        {
            return NotFound();
        }

        Flash("Die Brücke wurde entfernt.");
        return RedirectToPage();
    }
}
