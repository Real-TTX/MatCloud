using MatCloud.Core.Business;
using MatCloud.Core.Web;
using MatPlatform;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace MatCloud.Pages.Account;

/// <summary>
/// The registration of the welcome page: an account of one's own with an e-mail address (the user name), a name and a password. The account waits for the
/// confirmation of the address: the page goes on to <c>/Account/Confirm</c> ("look into your inbox"), the mail with the link goes through the spool.
/// While the administration has closed it, or no mail server is set up, the page says so. With MatIdentity configured the accounts are made there: the
/// page goes on to its sign-in. A hidden field that people leave empty (<see cref="Website"/>) turns away the simplest bots.
/// </summary>
[EnableRateLimiting("signin")]
public sealed class RegisterModel(MatPlatformSettings platform, MailSetup mail) : AppPageModel
{
    /// <summary>The address of the last registration, for the page that follows (TempData: never in the address bar).</summary>
    public const string EmailKey = "Registration.Email";

    [BindProperty]
    public string Email { get; set; } = string.Empty;

    [BindProperty]
    public string DisplayName { get; set; } = string.Empty;

    [BindProperty]
    public string Password { get; set; } = string.Empty;

    [BindProperty]
    public string Repeat { get; set; } = string.Empty;

    /// <summary>The trap for bots: hidden from people, so it stays empty.</summary>
    [BindProperty]
    public string Website { get; set; } = string.Empty;

    public bool Open { get; private set; }

    /// <summary>Open, but no mail server: the link could not be sent.</summary>
    public bool NoMail { get; private set; }

    public async Task<IActionResult> OnGetAsync()
    {
        if (User.Identity?.IsAuthenticated == true)
        {
            return LocalRedirect("/");
        }

        if (platform.IdentityEnabled)
        {
            return LocalRedirect("/Account/Login");
        }

        await PrepareAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (platform.IdentityEnabled)
        {
            return LocalRedirect("/Account/Login");
        }

        await PrepareAsync();
        if (Website.Length > 0)
        {
            AddError(nameof(Email), "Das hat nicht geklappt. Bitte noch einmal versuchen.");
            return Page();
        }

        var context = await RegistrationLinks.ContextAsync(HttpContext, Db);
        var outcome = await RegistrationService.RegisterAsync(Db, context, Email, DisplayName, Password, Repeat, HttpContext.RequestAborted);
        if (!outcome.Ok)
        {
            AddError(outcome.Field ?? nameof(Email), outcome.Error);
            return Page();
        }

        TempData[EmailKey] = outcome.Value!.UserName;
        return LocalRedirect("/Account/Confirm");
    }

    private async Task PrepareAsync()
    {
        var ct = HttpContext.RequestAborted;
        Open = await SystemService.RegistrationOpenAsync(Db, ct);
        NoMail = Open && await MailService.ServerAsync(Db, mail, ct) is null;
    }
}
