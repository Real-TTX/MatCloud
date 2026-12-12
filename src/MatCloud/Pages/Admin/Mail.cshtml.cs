using MatCloud.Core.Business;
using MatCloud.Core.Controls;
using MatCloud.Core.Web;
using Microsoft.AspNetCore.Mvc;

namespace MatCloud.Pages.Admin;

/// <summary>
/// Mail (administrators only): the mail server the apps send through (docs/CONTRACT.md "Mail"). MatSMTP when a broker bound <c>mail.smtp</c> – then
/// the own settings are shown as fixed –, else the server entered here; a test mail; the numbers of the last days (never a mail of an account).
/// </summary>
public sealed class MailModel(MailSetup mail) : AppPageModel
{
    public static readonly IReadOnlyList<Choice> SecurityChoices =
    [
        new(nameof(MailSecurity.StartTls), "STARTTLS (Port 587)"),
        new(nameof(MailSecurity.Tls), "TLS (Port 465)"),
        new(nameof(MailSecurity.None), "Ohne Verschlüsselung (nur im eigenen Netz)"),
    ];

    [BindProperty]
    public string Host { get; set; } = string.Empty;

    [BindProperty]
    public int? Port { get; set; }

    [BindProperty]
    public string Security { get; set; } = nameof(MailSecurity.StartTls);

    [BindProperty]
    public string UserName { get; set; } = string.Empty;

    [BindProperty]
    public string Password { get; set; } = string.Empty;

    [BindProperty]
    public bool ClearPassword { get; set; }

    [BindProperty]
    public string SenderAddress { get; set; } = string.Empty;

    [BindProperty]
    public int? DailyLimit { get; set; }

    [BindProperty]
    public int? MonthlyLimit { get; set; }

    [BindProperty]
    public int? CloudDailyLimit { get; set; }

    [BindProperty]
    public int? MaxRecipients { get; set; }

    [BindProperty]
    public string TestAddress { get; set; } = string.Empty;

    public bool HasPassword { get; private set; }

    /// <summary>The server in force (MatSMTP or the own one), or null: no mail.</summary>
    public MailServer? Server { get; private set; }

    public (int Today, int Month, int Refused) Counts { get; private set; }

    /// <summary>The accounts that sent mail in 30 days or have limits of their own.</summary>
    public IReadOnlyList<MailAccountRow> Accounts { get; private set; } = [];

    /// <summary>The numbers of the spool of MatCloud's own mails.</summary>
    public SpoolCounts Spool { get; private set; } = new(0, 0, 0);

    /// <summary>The latest mails of the spool.</summary>
    public IReadOnlyList<SpooledMailRow> Spooled { get; private set; } = [];

    public async Task OnGetAsync()
    {
        var settings = await MailService.SettingsAsync(Db, Actor, HttpContext.RequestAborted);
        Host = settings.Host ?? string.Empty;
        Port = settings.Port;
        Security = settings.Security.ToString();
        UserName = settings.UserName ?? string.Empty;
        SenderAddress = settings.SenderAddress ?? string.Empty;
        DailyLimit = settings.DailyLimit;
        MonthlyLimit = settings.MonthlyLimit;
        CloudDailyLimit = settings.CloudDailyLimit;
        MaxRecipients = settings.MaxRecipients;
        await LoadAsync();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        var security = Enum.TryParse<MailSecurity>(Security, out var s) ? s : MailSecurity.StartTls;
        var outcome = await MailService.SaveSettingsAsync(Db, Actor, mail,
            new MailSettingsInput(Host, Port, security, UserName, Password, ClearPassword, SenderAddress, DailyLimit, MonthlyLimit, CloudDailyLimit, MaxRecipients),
            HttpContext.RequestAborted);
        if (!outcome.Ok)
        {
            AddError(outcome.Field, outcome.Error);
            await LoadAsync();
            return Page();
        }

        Flash("Gespeichert.");
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostTestAsync()
    {
        var outcome = await MailService.SendTestAsync(Db, Actor, mail, TestAddress, HttpContext.RequestAborted);
        if (!outcome.Ok)
        {
            ModelState.Clear();
            AddError(outcome.Field, outcome.Error);
            await OnGetAsync();
            return Page();
        }

        Flash($"Die Testmail an {TestAddress.Trim()} ist unterwegs.");
        MailSpooler.Wake(); // a server that works now: what waits goes out too
        return RedirectToPage();
    }

    private async Task LoadAsync()
    {
        var settings = await MailService.SettingsAsync(Db, Actor, HttpContext.RequestAborted);
        HasPassword = settings.HasPassword;
        Server = await MailService.ServerAsync(Db, mail, HttpContext.RequestAborted);
        Counts = await MailService.CountsAsync(Db, Actor, HttpContext.RequestAborted);
        Accounts = await MailService.AccountsAsync(Db, Actor, HttpContext.RequestAborted);
        Spool = await MailSpooler.CountsAsync(Db, Actor, HttpContext.RequestAborted);
        Spooled = await MailSpooler.ListAsync(Db, Actor, 30, HttpContext.RequestAborted);
    }

    /// <summary>"Jetzt senden": every waiting mail of the spool is tried at once.</summary>
    public async Task<IActionResult> OnPostRetryAsync()
    {
        var count = await MailSpooler.RetryNowAsync(Db, Actor, HttpContext.RequestAborted);
        Flash(count == 0 ? "Keine Mail wartet auf einen späteren Versuch." : $"{count} wartende Mails werden jetzt gesendet.");
        return RedirectToPage();
    }

    /// <summary>Removes the records of the failed mails of the spool.</summary>
    public async Task<IActionResult> OnPostClearFailedAsync()
    {
        var count = await MailSpooler.ClearFailedAsync(Db, Actor, HttpContext.RequestAborted);
        Flash($"{count} fehlgeschlagene Mails entfernt.");
        return RedirectToPage();
    }
}
