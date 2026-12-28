using MatCloud.Core.Business;
using MatCloud.Core.Web;
using Microsoft.AspNetCore.Mvc;

namespace MatCloud.Pages.Admin;

/// <summary>
/// The queue (administrators only): the mail spool of MatCloud's own mails (<see cref="MailSpooler"/>) – the numbers, the latest mails with their state,
/// attempts and the server's words, "send the waiting ones now" and "remove the failed ones". The mail server itself is set up under Administration › Mail.
/// </summary>
public sealed class QueueModel(MailSetup mail) : AppPageModel
{
    public SpoolCounts Spool { get; private set; } = new(0, 0, 0);

    public IReadOnlyList<SpooledMailRow> Spooled { get; private set; } = [];

    /// <summary>A mail server is set up; without one the mails wait.</summary>
    public bool MailReady { get; private set; }

    public async Task OnGetAsync()
    {
        var ct = HttpContext.RequestAborted;
        Spool = await MailSpooler.CountsAsync(Db, Actor, ct);
        Spooled = await MailSpooler.ListAsync(Db, Actor, 100, ct);
        MailReady = await MailService.ServerAsync(Db, mail, ct) is not null;
    }

    /// <summary>"Wartende jetzt senden": every waiting mail is tried at once.</summary>
    public async Task<IActionResult> OnPostRetryAsync()
    {
        var count = await MailSpooler.RetryNowAsync(Db, Actor, HttpContext.RequestAborted);
        Flash(count == 0 ? "Keine Mail wartet auf einen späteren Versuch." : $"{count} wartende Mails werden jetzt gesendet.");
        return RedirectToPage();
    }

    /// <summary>Removes the records of the failed mails.</summary>
    public async Task<IActionResult> OnPostClearFailedAsync()
    {
        var count = await MailSpooler.ClearFailedAsync(Db, Actor, HttpContext.RequestAborted);
        Flash($"{count} fehlgeschlagene Mails entfernt.");
        return RedirectToPage();
    }
}
