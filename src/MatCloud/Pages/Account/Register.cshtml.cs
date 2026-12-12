using MatCloud.Core.Business;
using MatCloud.Core.Web;
using MatPlatform;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace MatCloud.Pages.Account;

/// <summary>
/// The registration of the welcome page: an account of one's own with an e-mail address (the user name), a name and a password; signed in at once and on
/// to the overview. While the administration has closed it the page says so. With MatIdentity configured the accounts are made there: the page goes on to
/// its sign-in. A hidden field that people leave empty (<see cref="Website"/>) turns away the simplest bots.
/// </summary>
[EnableRateLimiting("signin")]
public sealed class RegisterModel(MatPlatformSettings platform) : AppPageModel
{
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

        Open = await SystemService.RegistrationOpenAsync(Db, HttpContext.RequestAborted);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (platform.IdentityEnabled)
        {
            return LocalRedirect("/Account/Login");
        }

        Open = await SystemService.RegistrationOpenAsync(Db, HttpContext.RequestAborted);
        if (Website.Length > 0)
        {
            AddError(nameof(Email), "Das hat nicht geklappt. Bitte noch einmal versuchen.");
            return Page();
        }

        var outcome = await UserService.RegisterAsync(Db, Email, DisplayName, Password, Repeat, HttpContext.RequestAborted);
        if (!outcome.Ok)
        {
            AddError(outcome.Field ?? nameof(Email), outcome.Error);
            return Page();
        }

        await CookieSignIn.SignInAsync(HttpContext, Db, outcome.Value!, remember: true);
        Flash("Willkommen in der MatCloud! Dein Konto ist angelegt.");
        return LocalRedirect("/");
    }
}
