using System.Net;
using MatCloud.Contract;
using MatCloud.Contract.Mail;
using MatCloud.Core.Data;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace MatCloud.Core.Business;

/// <summary>What the registration needs besides the database: the mail server and the protector of the links.</summary>
/// <param name="BaseUrl">The address of this MatCloud for a browser (public address, else the request's), without a slash at the end.</param>
public sealed record RegistrationContext(MailSetup Mail, ITimeLimitedDataProtector Links, string BaseUrl);

/// <summary>
/// The registration of the welcome page (<c>/Account/Register</c>): anybody creates an account of their own with an e-mail address while the
/// administration keeps it open (<see cref="SystemService.RegistrationOpenAsync"/>) and a mail server is set up. The address is the user name (MatDesign
/// LOGIN.md: an account is an e-mail address); the account is a user, never an administrator, and stays <see cref="User.EmailUnconfirmed"/> – no
/// sign-in, no device – until the link of the mail (<see cref="LinkLifetime"/>, through the <see cref="MailSpooler"/>) is opened. Registering again with
/// an address that is not confirmed yet replaces name and password and sends a new link; an account that is never confirmed goes after
/// <see cref="UnconfirmedDays"/> days.
/// </summary>
public static class RegistrationService
{
    /// <summary>The purpose of the Data Protection key of the links.</summary>
    public const string LinkPurpose = "MatCloud.Registration.Confirm";

    /// <summary>The purpose of the mails in the spool.</summary>
    public const string MailPurpose = "confirm";

    public const int UnconfirmedDays = 7;

    public static readonly TimeSpan LinkLifetime = TimeSpan.FromHours(48);

    /// <summary>A new mail with the link at most this often per account.</summary>
    public static readonly TimeSpan ResendPause = TimeSpan.FromMinutes(1);

    /// <summary>True while a visitor can register: open and a mail server set up (the link has to reach them).</summary>
    public static async Task<bool> AvailableAsync(AppDbContext db, MailSetup mail, CancellationToken ct = default)
        => await SystemService.RegistrationOpenAsync(db, ct) && await MailService.ServerAsync(db, mail, ct) is not null;

    /// <summary>Creates the account (or renews one that is not confirmed yet) and puts the mail with the link into the spool.</summary>
    public static async Task<Outcome<User>> RegisterAsync(AppDbContext db, RegistrationContext context, string email, string displayName, string password, string repeat,
        CancellationToken ct = default)
    {
        if (!await SystemService.RegistrationOpenAsync(db, ct))
        {
            return Outcome<User>.Fail("Die Registrierung ist auf dieser MatCloud geschlossen. Konten legt die Administration an.");
        }

        if (await MailService.ServerAsync(db, context.Mail, ct) is null)
        {
            return Outcome<User>.Fail("Die Registrierung ist gerade nicht möglich: Diese MatCloud kann noch keine Mails senden.");
        }

        var name = UserService.NormalizeUserName(email);
        if (UserService.EmailProblem(name) is { } emailProblem)
        {
            return Outcome<User>.Fail(emailProblem, "Email");
        }

        if (Passwords.Problem(password, repeat) is { } passwordProblem)
        {
            return Outcome<User>.Fail(passwordProblem, "Password");
        }

        var user = await db.Users.IgnoreQueryFilters().FirstOrDefaultAsync(u => u.UserName == name, ct);
        if (user is not null && !user.EmailUnconfirmed)
        {
            return Outcome<User>.Fail("Mit dieser E-Mail-Adresse gibt es schon ein Konto. Bitte anmelden.", "Email");
        }

        if (user is null)
        {
            user = new User { UserName = name, IsAdmin = false, IsActive = true, EmailUnconfirmed = true };
            db.Users.Add(user);
        }

        user.DisplayName = UserService.CleanDisplayName(displayName, name);
        user.PasswordHash = Passwords.Hash(user, password);
        await db.SaveChangesAsync(ct);
        await SendLinkAsync(db, context, user, ct);
        return Outcome<User>.Success(user);
    }

    /// <summary>
    /// A new mail with the link for an address that is registered and not confirmed yet (at most every <see cref="ResendPause"/>). Answers nothing about
    /// the address: the page says the same either way.
    /// </summary>
    public static async Task ResendAsync(AppDbContext db, RegistrationContext context, string email, CancellationToken ct = default)
    {
        var name = UserService.NormalizeUserName(email);
        var user = await db.Users.FirstOrDefaultAsync(u => u.UserName == name && u.EmailUnconfirmed, ct);
        if (user is null || user.ConfirmMailDate > DateTime.UtcNow - ResendPause || await MailService.ServerAsync(db, context.Mail, ct) is null)
        {
            return;
        }

        await SendLinkAsync(db, context, user, ct);
    }

    /// <summary>Opens the link: the address is confirmed and the account may sign in. Null for a link that is wrong, expired or of an account that is gone.</summary>
    public static async Task<User?> ConfirmAsync(AppDbContext db, ITimeLimitedDataProtector links, string? token, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return null;
        }

        string payload;
        try
        {
            payload = links.Unprotect(token.Trim());
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            return null;
        }

        var parts = payload.Split('\n');
        if (parts.Length != 2 || !long.TryParse(parts[0], out var id))
        {
            return null;
        }

        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == id && u.UserName == parts[1], ct);
        if (user is null || !user.IsActive)
        {
            return null;
        }

        if (user.EmailUnconfirmed)
        {
            user.EmailUnconfirmed = false;
            user.FailedLogins = 0;
            user.LockoutUntil = null;
        }

        user.LastLoginDate = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return user;
    }

    /// <summary>The token of the link of an account (also for the tests).</summary>
    public static string TokenOf(ITimeLimitedDataProtector links, User user) => links.Protect($"{user.Id}\n{user.UserName}", LinkLifetime);

    private static async Task SendLinkAsync(AppDbContext db, RegistrationContext context, User user, CancellationToken ct)
    {
        var link = $"{context.BaseUrl}/Account/Confirm?token={Uri.EscapeDataString(TokenOf(context.Links, user))}";
        var hello = user.DisplayName == user.UserName ? "Hallo" : $"Hallo {user.DisplayName}";
        var text = $"""
            {hello},

            willkommen in der MatCloud! Bitte bestätige deine E-Mail-Adresse mit diesem Link:

            {link}

            Der Link gilt {LinkLifetime.TotalHours:0} Stunden. Danach kannst du dich im Browser und in deinen Apps mit {user.UserName} anmelden.

            Du hast dich nicht registriert? Dann ignoriere diese Mail einfach – ohne Bestätigung wird das Konto nach {UnconfirmedDays} Tagen gelöscht.

            MatCloud – die Cloud deiner Apps
            """;
        var html = $"""
            <!DOCTYPE html>
            <html lang="de"><body style="margin:0;padding:24px;background:#f5f4f1;font-family:Segoe UI,Helvetica,Arial,sans-serif;color:#1c1c1a">
            <table role="presentation" width="100%" cellspacing="0" cellpadding="0"><tr><td align="center">
            <table role="presentation" width="520" cellspacing="0" cellpadding="0" style="max-width:520px;background:#ffffff;border-radius:16px;padding:32px">
            <tr><td>
            <p style="margin:0 0 4px;font-size:22px;font-weight:700"><span>Mat</span><span style="color:#0369a1">Cloud</span></p>
            <h1 style="margin:16px 0 12px;font-size:20px">{WebUtility.HtmlEncode(hello)},</h1>
            <p style="margin:0 0 20px;line-height:1.55">willkommen in der MatCloud! Bitte bestätige deine E-Mail-Adresse, dann kannst du dich im Browser und in deinen Apps mit <strong>{WebUtility.HtmlEncode(user.UserName)}</strong> anmelden.</p>
            <p style="margin:0 0 24px"><a href="{WebUtility.HtmlEncode(link)}" style="display:inline-block;background:#0369a1;color:#ffffff;text-decoration:none;font-weight:600;padding:12px 22px;border-radius:999px">E-Mail-Adresse bestätigen</a></p>
            <p style="margin:0 0 8px;font-size:13px;color:#6b6b66;line-height:1.5">Der Link gilt {LinkLifetime.TotalHours:0} Stunden. Falls der Knopf nicht geht: <a href="{WebUtility.HtmlEncode(link)}" style="color:#0369a1;word-break:break-all">{WebUtility.HtmlEncode(link)}</a></p>
            <p style="margin:16px 0 0;font-size:13px;color:#6b6b66;line-height:1.5">Du hast dich nicht registriert? Dann ignoriere diese Mail einfach – ohne Bestätigung wird das Konto nach {UnconfirmedDays} Tagen gelöscht.</p>
            </td></tr></table>
            </td></tr></table>
            </body></html>
            """;
        var message = new MailMessage
        {
            To = [user.UserName],
            Subject = "Bestätige deine E-Mail-Adresse für die MatCloud",
            Text = text,
            Html = html,
        };
        user.ConfirmMailDate = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        await MailSpooler.EnqueueAsync(db, message, MailPurpose, user.Id, ct: ct);
    }
}
