using MatCloud.Core.Business;
using MatCloud.Core.Web;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace MatCloud.Pages.Account;

/// <summary>
/// The confirmation of the registration. With <c>?token=</c> (the link of the mail): the address is confirmed, the person is signed in and goes on to the
/// overview; a wrong or expired link says so. Without: "look into your inbox" after the registration (the address from TempData) with a button for a new
/// mail, which also the sign-in offers for an account that is not confirmed. The answer to a new mail never tells whether the address has an account.
/// </summary>
[EnableRateLimiting("signin")]
public sealed class ConfirmModel : AppPageModel
{
    [BindProperty(SupportsGet = true)]
    public string? Token { get; set; }

    [BindProperty]
    public string Email { get; set; } = string.Empty;

    /// <summary>The link was wrong, expired or of an account that is gone.</summary>
    public bool Invalid { get; private set; }

    /// <summary>A new mail was asked for.</summary>
    public bool Resent { get; private set; }

    public async Task<IActionResult> OnGetAsync()
    {
        if (!string.IsNullOrEmpty(Token))
        {
            var user = await RegistrationService.ConfirmAsync(Db, RegistrationLinks.Protector(HttpContext), Token, HttpContext.RequestAborted);
            if (user is null)
            {
                Invalid = true;
                return Page();
            }

            await CookieSignIn.SignInAsync(HttpContext, Db, user, remember: true);
            Flash("Deine E-Mail-Adresse ist bestätigt. Willkommen in der MatCloud!");
            return LocalRedirect("/");
        }

        Email = TempData.Peek(RegisterModel.EmailKey) as string ?? string.Empty;
        return Page();
    }

    public async Task<IActionResult> OnPostResendAsync()
    {
        if (Email.Length > 0)
        {
            await RegistrationService.ResendAsync(Db, await RegistrationLinks.ContextAsync(HttpContext, Db), Email, HttpContext.RequestAborted);
        }

        TempData[RegisterModel.EmailKey] = Email;
        Resent = true;
        return Page();
    }
}
