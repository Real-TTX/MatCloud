using MatCloud.Contract;
using MatCloud.Core.Business;
using MatCloud.Core.Web;
using Microsoft.AspNetCore.Mvc;

namespace MatCloud.Pages.Apps;

/// <summary>What the two pages of the apps share (Meine Apps, Alle Apps): the apps of the person, adding one and hiding one (<see cref="AppChoices"/>).</summary>
public abstract class AppsPageModel : AppPageModel
{
    /// <summary>Every app that is on, with what it keeps for the person and their choice.</summary>
    protected IReadOnlyList<MyAppView> Apps { get; private set; } = [];

    public async Task OnGetAsync() => Apps = await AppService.MineAsync(Db, Actor, HttpContext.RequestAborted);

    public Task<IActionResult> OnPostShowAsync(string id) => SetAsync(id, true, "ist jetzt bei deinen Apps.");

    public Task<IActionResult> OnPostHideAsync(string id) => SetAsync(id, false, "ist ausgeblendet. Deine Daten bleiben.");

    private async Task<IActionResult> SetAsync(string id, bool shown, string done)
    {
        var outcome = await AppChoices.SetAsync(Db, Actor, id, shown, HttpContext.RequestAborted);
        if (!outcome.Ok)
        {
            return NotFound();
        }

        Flash($"{CloudApps.NameOf(id)} {done}");
        return RedirectToPage();
    }
}
