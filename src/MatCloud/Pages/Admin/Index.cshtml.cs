using MatCloud.Core.Business;
using MatCloud.Core.Web;
using MatPlatform;
using Microsoft.AspNetCore.Mvc;

namespace MatCloud.Pages.Admin;

/// <summary>
/// The system (administrators only): the numbers of the installation, the public address (for the sign-in of devices in the browser; fixed while
/// <c>MAT_PUBLIC_URL</c> is set) and the housekeeping that otherwise runs every hour.
/// </summary>
public sealed class IndexModel(MatPlatformSettings platform, MailSetup mail) : AppPageModel
{
    [BindProperty]
    public string PublicUrl { get; set; } = string.Empty;

    /// <summary>Anybody may create an account on the welcome page.</summary>
    [BindProperty]
    public bool RegistrationOpen { get; set; }

    public SystemSnapshot Snapshot { get; private set; } = null!;

    /// <summary>A mail server is set up (the registration needs it for its link).</summary>
    public bool MailReady { get; private set; }

    /// <summary>The public address set by <c>MAT_PUBLIC_URL</c> (then it is not edited here).</summary>
    public string? FixedPublicUrl => platform.AppPublicUrl;

    public bool IdentityEnabled => platform.IdentityEnabled;

    public async Task OnGetAsync()
    {
        UserService.RequireAdmin(Actor);
        Snapshot = await SystemService.SnapshotAsync(Db, HttpContext.RequestAborted);
        PublicUrl = await SystemService.PublicUrlAsync(Db, HttpContext.RequestAborted) ?? string.Empty;
        RegistrationOpen = await SystemService.RegistrationOpenAsync(Db, HttpContext.RequestAborted);
        MailReady = await MailService.ServerAsync(Db, mail, HttpContext.RequestAborted) is not null;
    }

    public async Task<IActionResult> OnPostAsync()
    {
        await SystemService.SetRegistrationOpenAsync(Db, Actor, RegistrationOpen, HttpContext.RequestAborted);
        if (FixedPublicUrl is not null)
        {
            Flash("Gespeichert.");
            return RedirectToPage();
        }

        var outcome = await SystemService.SetPublicUrlAsync(Db, Actor, PublicUrl, HttpContext.RequestAborted);
        if (!outcome.Ok)
        {
            AddError(outcome.Field, outcome.Error);
            Snapshot = await SystemService.SnapshotAsync(Db, HttpContext.RequestAborted);
            return Page();
        }

        Flash("Gespeichert.");
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostCleanUpAsync()
    {
        UserService.RequireAdmin(Actor);
        var (sessions, links, tombstones, modules, mails) = await SystemService.CleanUpAsync(Db, HttpContext.RequestAborted);
        Flash($"Aufgeräumt: {sessions} Sitzungen, {links} Geräte-Anmeldungen, {tombstones} alte Löschmarken, {modules} abgelaufene Einträge der Apps, {mails} alte Mail-Einträge.");
        return RedirectToPage();
    }
}
