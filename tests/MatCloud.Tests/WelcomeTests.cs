using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using MailKit.Net.Smtp;
using MatCloud.Contract;
using MatCloud.Contract.Mail;
using MatCloud.Core.Business;
using MatCloud.Core.Data;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MimeKit;

namespace MatCloud.Tests;

/// <summary>
/// The welcome page (/ for a visitor), the registration with the confirmation of the e-mail address and the mail spool that sends its link.
/// </summary>
public sealed class WelcomeTests
{
    [Theory]
    [InlineData("anna@example.com", true)]
    [InlineData("anna.meier+cloud@mail.example.de", true)]
    [InlineData("anna", false)]
    [InlineData("anna@example", false)]
    [InlineData("anna@@example.com", false)]
    [InlineData("@example.com", false)]
    [InlineData("anna@example.com.", false)]
    [InlineData("", false)]
    public void Email_addresses(string email, bool ok) => Assert.Equal(ok, UserService.EmailProblem(email) is null);

    [Fact]
    public void Only_a_refused_recipient_or_sender_is_given_up_at_once()
    {
        Assert.True(MailSpooler.IsPermanent(new SmtpCommandException(SmtpErrorCode.RecipientNotAccepted, SmtpStatusCode.MailboxUnavailable, "no such user")));
        Assert.False(MailSpooler.IsPermanent(new SmtpCommandException(SmtpErrorCode.RecipientNotAccepted, SmtpStatusCode.MailboxBusy, "try later")));
        Assert.False(MailSpooler.IsPermanent(new SmtpCommandException(SmtpErrorCode.UnexpectedStatusCode, SmtpStatusCode.AuthenticationInvalidCredentials, "auth")));
        Assert.False(MailSpooler.IsPermanent(new InvalidOperationException("connection refused")));
    }

    [DbFact]
    public async Task A_visitor_registers_confirms_the_link_of_the_mail_and_is_signed_in()
    {
        await using var test = await TestDatabase.CreateAsync();
        var admin = await test.AddUserAsync("admin", password: "admin-password", admin: true);
        var transport = new RecordingMailTransport();
        await using var app = App(test, transport);
        await SetUpServerAsync(app, test, admin);
        var visitor = Browser(app);

        var page = await (await visitor.GetAsync("/")).Content.ReadAsStringAsync();
        Assert.Contains("href=\"/Account/Register\"", page);
        Assert.Contains("href=\"/Account/Login\"", page);
        Assert.DoesNotContain("style=", page); // the CSP allows no inline styles
        Assert.Single(Regex.Matches(page, "<h1"));

        var answer = await RegisterAsync(visitor, "Anna@Example.com", "anna-password");
        Assert.Equal(HttpStatusCode.Redirect, answer.StatusCode);
        Assert.Equal("/Account/Confirm", answer.Headers.Location?.OriginalString);
        Assert.Contains("anna@example.com", await visitor.GetStringAsync("/Account/Confirm"));
        Assert.Contains("Konto erstellen", await visitor.GetStringAsync("/")); // still the welcome page: not signed in

        // not confirmed: no sign-in in the browser, none of a device
        var signIn = await UserService.SignInAsync(test.NewContext(), "anna@example.com", "anna-password");
        Assert.False(signIn.Ok);
        Assert.Equal("Unconfirmed", signIn.Field);
        var device = await app.CreateClient().PostAsJsonAsync(CloudContract.DeviceLogin,
            new DeviceLoginRequest("anna@example.com", "anna-password", "ANNA-PC", "windows", "1.0.0", CloudApps.Note), CloudContract.Json);
        Assert.NotEqual(HttpStatusCode.OK, device.StatusCode);

        // the mail goes out through the spool, with the link
        var mail = await MailAsync(app, test, transport, 1);
        Assert.Equal("anna@example.com", Assert.Single(mail.To.Mailboxes).Address);
        Assert.Equal("cloud@example.com", Assert.Single(mail.From.Mailboxes).Address);
        var link = Regex.Match(mail.TextBody, @"https?://\S+/Account/Confirm\?token=\S+").Value;
        Assert.NotEmpty(link);
        Assert.Contains(WebUtility.HtmlEncode(link), mail.HtmlBody);

        var confirmed = await visitor.GetAsync(new Uri(link).PathAndQuery);
        Assert.Equal(HttpStatusCode.Redirect, confirmed.StatusCode);
        Assert.Equal("/", confirmed.Headers.Location?.OriginalString);
        Assert.Contains("Hallo Anna", await visitor.GetStringAsync("/"));

        var anna = await UserService.SignInAsync(test.NewContext(), "anna@example.com", "anna-password");
        Assert.True(anna.Ok);
        Assert.False(anna.Value!.IsAdmin);
        Assert.False(anna.Value.EmailUnconfirmed);

        // the address is taken now; a broken link says so
        var again = await RegisterAsync(Browser(app), "anna@example.com", "other-password");
        Assert.Contains("gibt es schon ein Konto", WebUtility.HtmlDecode(await again.Content.ReadAsStringAsync()));
        Assert.Contains("Der Link geht nicht mehr", await Browser(app).GetStringAsync("/Account/Confirm?token=kaputt"));
    }

    [DbFact]
    public async Task Registering_again_before_the_confirmation_renews_the_account_and_sends_a_new_link_old_accounts_go()
    {
        await using var test = await TestDatabase.CreateAsync();
        var admin = await test.AddUserAsync("admin", password: "admin-password", admin: true);
        var transport = new RecordingMailTransport();
        await using var app = App(test, transport);
        await SetUpServerAsync(app, test, admin);

        await RegisterAsync(Browser(app), "bob@example.com", "first-password");
        await MailAsync(app, test, transport, 1);
        await RegisterAsync(Browser(app), "bob@example.com", "second-password");
        await MailAsync(app, test, transport, 2);
        Assert.Equal(2, transport.Sent.Count);

        await using (var db = test.NewContext())
        {
            var bob = await db.Users.SingleAsync(u => u.UserName == "bob@example.com");
            Assert.True(bob.EmailUnconfirmed);
            Assert.True(Passwords.Verify(bob, "second-password"));

            // the resend waits a minute
            var context = new RegistrationContext(app.Services.GetRequiredService<MailSetup>(), Protector(app), "https://cloud.example.com");
            await RegistrationService.ResendAsync(db, context, "bob@example.com");
            Assert.Equal(2, await db.SpooledMails.CountAsync());

            // never confirmed: gone after the days
            await db.Users.Where(u => u.Id == bob.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.CreateDate, DateTime.UtcNow.AddDays(-RegistrationService.UnconfirmedDays - 1)));
            Assert.Equal(1, await UserService.RemoveUnconfirmedAsync(db));
            Assert.Equal(1, await db.Users.IgnoreQueryFilters().CountAsync());
        }
    }

    [DbFact]
    public async Task Without_a_mail_server_or_while_closed_nobody_can_register()
    {
        await using var test = await TestDatabase.CreateAsync();
        var admin = await test.AddUserAsync("admin", password: "admin-password", admin: true);
        var transport = new RecordingMailTransport();
        await using var app = App(test, transport);
        var visitor = Browser(app);

        // no mail server: the link could not reach anybody
        Assert.DoesNotContain("/Account/Register", await visitor.GetStringAsync("/"));
        Assert.Contains("keine Mails senden", WebUtility.HtmlDecode(await visitor.GetStringAsync("/Account/Register")));
        var context = new RegistrationContext(app.Services.GetRequiredService<MailSetup>(), Protector(app), "https://cloud.example.com");
        Assert.False((await RegistrationService.RegisterAsync(test.NewContext(), context, "anna@example.com", "Anna", "anna-password", "anna-password")).Ok);

        // closed by the administration
        await SetUpServerAsync(app, test, admin);
        Assert.Contains("/Account/Register", await visitor.GetStringAsync("/"));
        await SystemService.SetRegistrationOpenAsync(test.NewContext(), new Actor(admin.Id, true), open: false);
        Assert.DoesNotContain("/Account/Register", await visitor.GetStringAsync("/"));
        Assert.Contains("geschlossen", WebUtility.HtmlDecode(await visitor.GetStringAsync("/Account/Register")));
        Assert.False((await RegistrationService.RegisterAsync(test.NewContext(), context, "anna@example.com", "Anna", "anna-password", "anna-password")).Ok);
        Assert.Equal(1, await test.NewContext().Users.CountAsync());
        Assert.Throws<NotAllowedException>(() => SystemService.SetRegistrationOpenAsync(test.NewContext(), new Actor(admin.Id + 1, false), true).GetAwaiter().GetResult());
    }

    [DbFact]
    public async Task The_spool_waits_without_a_server_tries_again_and_gives_up_on_a_refused_recipient()
    {
        await using var test = await TestDatabase.CreateAsync();
        var admin = await test.AddUserAsync("admin", password: "admin-password", admin: true);
        var transport = new RecordingMailTransport();
        await using var app = App(test, transport, spool: false);
        var setup = app.Services.GetRequiredService<MailSetup>();
        var message = new MailMessage { To = ["kunde@example.org"], Subject = "Hallo", Text = "Text" };

        await using var db = test.NewContext();
        var waiting = await MailSpooler.EnqueueAsync(db, message, "test");
        Assert.Equal(0, await MailSpooler.DeliverDueAsync(db, setup)); // no server: waits, no attempt
        Assert.Equal(0, (await Reload(test, waiting.Id)).Attempts);

        await SetUpServerAsync(app, test, admin);
        transport.Refuse = "421 try again later";
        Assert.Equal(0, await MailSpooler.DeliverDueAsync(db, setup));
        var retry = await Reload(test, waiting.Id);
        Assert.Equal(SpooledMailState.Pending, retry.State);
        Assert.Equal(1, retry.Attempts);
        Assert.True(retry.NextAttemptDate > DateTime.UtcNow.AddSeconds(30));
        Assert.Contains("try again", retry.LastError);

        // the administration sends it now, the server takes it
        transport.Refuse = null;
        Assert.Equal(1, await MailSpooler.RetryNowAsync(test.NewContext(), new Actor(admin.Id, true)));
        Assert.Equal(1, await MailSpooler.DeliverDueAsync(db, setup));
        var sent = await Reload(test, waiting.Id);
        Assert.Equal(SpooledMailState.Sent, sent.State);
        Assert.Empty(sent.Message); // the text does not stay
        Assert.Equal("Hallo", Assert.Single(transport.Sent).Message.Subject);
        Assert.Equal(0, await MailSpooler.DeliverDueAsync(db, setup)); // never twice

        // the counts and the list of the administration
        var counts = await MailSpooler.CountsAsync(test.NewContext(), new Actor(admin.Id, true));
        Assert.Equal(new SpoolCounts(0, 0, 1), counts);
        Assert.Single(await MailSpooler.ListAsync(test.NewContext(), new Actor(admin.Id, true)));
        Assert.Throws<NotAllowedException>(() => MailSpooler.ListAsync(test.NewContext(), new Actor(admin.Id + 1, false)).GetAwaiter().GetResult());

        // every attempt fails: given up after the last pause
        var doomed = await MailSpooler.EnqueueAsync(db, message, "test");
        transport.Refuse = "connection refused";
        for (var i = 0; i <= MailSpooler.Pauses.Length; i++)
        {
            await test.NewContext().SpooledMails.Where(m => m.Id == doomed.Id).ExecuteUpdateAsync(s => s.SetProperty(m => m.NextAttemptDate, DateTime.UtcNow.AddSeconds(-1)));
            await MailSpooler.DeliverDueAsync(test.NewContext(), setup);
        }

        var failed = await Reload(test, doomed.Id);
        Assert.Equal(SpooledMailState.Failed, failed.State);
        Assert.Equal(MailSpooler.Pauses.Length + 1, failed.Attempts);
        Assert.Equal(1, await MailSpooler.ClearFailedAsync(test.NewContext(), new Actor(admin.Id, true)));
    }

    private static WebApplicationFactory<Program> App(TestDatabase test, RecordingMailTransport transport, bool spool = true)
        => TestApp.Create(test)
            .WithWebHostBuilder(b => b.ConfigureTestServices(s =>
            {
                s.AddSingleton<IMailTransport>(transport);
                if (!spool)
                {
                    // the tests drive the spool themselves
                    var worker = s.FirstOrDefault(d => d.ImplementationType?.Name == "MailSpoolWorker");
                    if (worker is not null)
                    {
                        s.Remove(worker);
                    }
                }
            }));

    private static HttpClient Browser(WebApplicationFactory<Program> app)
        => app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });

    private static Microsoft.AspNetCore.DataProtection.ITimeLimitedDataProtector Protector(WebApplicationFactory<Program> app)
        => Microsoft.AspNetCore.DataProtection.DataProtectionAdvancedExtensions.ToTimeLimitedDataProtector(
            Microsoft.AspNetCore.DataProtection.DataProtectionCommonExtensions.CreateProtector(
                app.Services.GetRequiredService<Microsoft.AspNetCore.DataProtection.IDataProtectionProvider>(), RegistrationService.LinkPurpose));

    private static async Task SetUpServerAsync(WebApplicationFactory<Program> app, TestDatabase test, User admin)
    {
        var outcome = await MailService.SaveSettingsAsync(test.NewContext(), new Actor(admin.Id, true), app.Services.GetRequiredService<MailSetup>(),
            new MailSettingsInput("smtp.example.com", null, MailSecurity.StartTls, "cloud", "geheim-123", false, "cloud@example.com", null));
        Assert.True(outcome.Ok, outcome.Error);
    }

    /// <summary>
    /// The <paramref name="number"/>th mail the spool sent (the worker or this call, whichever is first: the worker may have sent it before the test
    /// looks, so it waits for a count, not for "one more").
    /// </summary>
    private static async Task<MimeMessage> MailAsync(WebApplicationFactory<Program> app, TestDatabase test, RecordingMailTransport transport, int number)
    {
        for (var i = 0; i < 100 && transport.Sent.Count < number; i++)
        {
            await MailSpooler.DeliverDueAsync(test.NewContext(), app.Services.GetRequiredService<MailSetup>());
            if (transport.Sent.Count < number)
            {
                await Task.Delay(100);
            }
        }

        Assert.True(transport.Sent.Count >= number, $"mail {number} did not go out");
        return transport.Sent[number - 1].Message;
    }

    private static async Task<SpooledMail> Reload(TestDatabase test, long id) => await test.NewContext().SpooledMails.AsNoTracking().SingleAsync(m => m.Id == id);

    private static async Task<HttpResponseMessage> RegisterAsync(HttpClient client, string email, string password)
    {
        var form = await client.GetStringAsync("/Account/Register");
        var token = Regex.Match(form, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;
        return await client.PostAsync("/Account/Register", new FormUrlEncodedContent(
            [new("Email", email), new("DisplayName", ""), new("Password", password), new("Repeat", password), new("Website", ""), new("__RequestVerificationToken", token)]));
    }
}
