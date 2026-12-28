using MatCloud.Contract.Backups;
using MatCloud.Core.Business;
using MatCloud.Core.Modules;
using MatCloud.Core.Web;
using Microsoft.AspNetCore.Mvc;

namespace MatCloud.Pages.Apps;

/// <summary>
/// One app of the person: its devices, what it keeps (for an app of the general sync: per collection), its backups (download, delete) and, after a gap,
/// the removal of its data in the cloud (its devices are signed out, its backups go; the data on them stays).
/// </summary>
public sealed class DetailModel(BackupStore backups) : AppPageModel
{
    [BindProperty(SupportsGet = true)]
    public string Id { get; set; } = string.Empty;

    public MyAppView App { get; private set; } = null!;

    public IReadOnlyList<DeviceView> Devices { get; private set; } = [];

    public IReadOnlyList<(string Collection, long Items, long Bytes, DateTime? LastChange)> Collections { get; private set; } = [];

    public BackupList Backups { get; private set; } = new([], 0, null, BackupContract.DefaultKeep);

    public async Task<IActionResult> OnGetAsync()
    {
        var outcome = await AppService.MineAsync(Db, Actor, Id, HttpContext.RequestAborted);
        if (!outcome.Ok)
        {
            return NotFound();
        }

        App = outcome.Value!;
        Devices = (await DeviceService.ListAsync(Db, Actor, null, Id, "seen", true)).Items;
        if (CloudModules.UsesGeneralSync(Id))
        {
            Collections = await SyncService.CollectionsAsync(Db, Actor, Id, HttpContext.RequestAborted);
        }

        Backups = BackupService.List(backups, Actor, Id);
        return Page();
    }

    /// <summary>The bytes of one backup of this app, as the app uploaded them.</summary>
    public async Task<IActionResult> OnGetBackupAsync(string backup)
    {
        if (!(await AppService.MineAsync(Db, Actor, Id, HttpContext.RequestAborted)).Ok || BackupService.Find(backups, Actor, Id, backup) is not { } found)
        {
            return NotFound();
        }

        return PhysicalFile(found.Path, "application/octet-stream", found.Info.Name);
    }

    public async Task<IActionResult> OnPostDeleteBackupAsync(string backup)
    {
        if (!await BackupService.DeleteAsync(backups, Actor, Id, backup, HttpContext.RequestAborted))
        {
            return NotFound();
        }

        Flash("Die Sicherung wurde gelöscht.");
        return RedirectToPage(new { id = Id });
    }

    public async Task<IActionResult> OnPostDeleteAsync()
    {
        var outcome = await AppService.DeleteMyDataAsync(Db, Actor, Id, HttpContext.RequestAborted);
        if (outcome.NotFound)
        {
            return NotFound();
        }

        BackupService.DeleteAll(backups, Actor.UserId, Id);
        Flash("Die Daten und Sicherungen wurden aus der MatCloud gelöscht und die Geräte dieser App abgemeldet.");
        return RedirectToPage(new { id = Id });
    }
}
