using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.RegularExpressions;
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

/// <summary>A transport that keeps the mails instead of sending them, or refuses them like a mail server.</summary>
public sealed class RecordingMailTransport : IMailTransport
{
    public List<(MailServer Server, MimeMessage Message)> Sent { get; } = [];

    public string? Refuse { get; set; }

    public Task SendAsync(MailServer server, MimeMessage message, CancellationToken ct)
    {
        if (Refuse is not null)
        {
            throw new InvalidOperationException(Refuse);
        }

        Sent.Add((server, message));
        return Task.CompletedTask;
    }
}

/// <summary>Mail through MatCloud (contract 1.23.0): what is checked before anything is sent and how the mail looks – without a database.</summary>
public sealed class MailUnitTests
{
    private static readonly MailServer Server = new("smtp.example.com", 587, MailSecurity.StartTls, "cloud", "secret", "cloud@example.com", Fixed: false);

    private static MailMessage Invoice(params MailAttachment[] attachments) => new()
    {
        To = ["kunde@example.org"],
        Cc = ["buchhaltung@example.org"],
        Subject = "Rechnung RE-2026-0042",
        Text = "Guten Tag,\nanbei die Rechnung.",
        SenderName = "Muster GmbH",
        ReplyTo = "rechnung@muster.example",
        Attachments = attachments,
    };

    [Fact]
    public void AMailIsFromTheCloudWithTheNameOfTheAppAndAnswersGoToItsAddress()
    {
        var pdf = Encoding.ASCII.GetBytes("%PDF-1.7 test");
        var mime = MailService.Compose(Invoice(new MailAttachment("RE-2026-0042.pdf", "application/pdf", pdf)), Server, "Muster GmbH", CloudApps.Bill);

        var from = Assert.Single(mime.From.Mailboxes);
        Assert.Equal("Muster GmbH", from.Name);
        Assert.Equal("cloud@example.com", from.Address);
        Assert.Equal("rechnung@muster.example", Assert.Single(mime.ReplyTo.Mailboxes).Address);
        Assert.Equal("kunde@example.org", Assert.Single(mime.To.Mailboxes).Address);
        Assert.Equal("buchhaltung@example.org", Assert.Single(mime.Cc.Mailboxes).Address);
        Assert.Equal("Rechnung RE-2026-0042", mime.Subject);
        Assert.Equal("bill", mime.Headers["X-MatCloud-App"]);
        Assert.Contains("anbei die Rechnung", mime.TextBody);
        var attachment = Assert.IsType<MimePart>(Assert.Single(mime.Attachments));
        Assert.Equal("RE-2026-0042.pdf", attachment.FileName);
        Assert.Equal("application/pdf", attachment.ContentType.MimeType);
        using var bytes = new MemoryStream();
        attachment.Content!.DecodeTo(bytes);
        Assert.Equal(pdf, bytes.ToArray());
    }

    [Theory]
    [InlineData("anna@example.com", true)]
    [InlineData(" anna@example.com ", true)]
    [InlineData("anna.beispiel+rechnung@sub.example.de", true)]
    [InlineData("anna", false)]
    [InlineData("anna@localhost", false)]
    [InlineData("Anna <anna@example.com>", false)]
    [InlineData("anna@example.com\r\nBcc: x@example.com", false)]
    [InlineData("a@b@example.com", false)]
    [InlineData("", false)]
    public void AnAddressIsOnePlainAddress(string address, bool valid) => Assert.Equal(valid, MailService.IsAddress(address));

    [Fact]
    public void WhatIsWrongIsSaidAtItsField()
    {
        Assert.Null(MailService.Validate(Invoice()));
        Assert.Equal("to", MailService.Validate(Invoice() with { To = [] })!.Field);
        Assert.Equal("to[1]", MailService.Validate(Invoice() with { To = ["kunde@example.org", "kein-empfänger"] })!.Field);
        Assert.Equal("bcc[0]", MailService.Validate(Invoice() with { Bcc = ["x"] })!.Field);
        Assert.Equal("to", MailService.Validate(Invoice() with { To = [.. Enumerable.Range(0, 51).Select(i => $"k{i}@example.org")] })!.Field);
        Assert.Equal("subject", MailService.Validate(Invoice() with { Subject = "  " })!.Field);
        Assert.Equal("subject", MailService.Validate(Invoice() with { Subject = "Rechnung\r\nBcc: x@example.com" })!.Field);
        Assert.Equal("text", MailService.Validate(Invoice() with { Text = null! })!.Field);
        Assert.Equal("senderName", MailService.Validate(Invoice() with { SenderName = "Muster\nGmbH" })!.Field);
        Assert.Equal("replyTo", MailService.Validate(Invoice() with { ReplyTo = "nein" })!.Field);
        Assert.Equal("attachments[0].fileName", MailService.Validate(Invoice(new MailAttachment("../a.pdf", "application/pdf", [1])))!.Field);
        Assert.Equal("attachments[0].contentType", MailService.Validate(Invoice(new MailAttachment("a.pdf", "pdf", [1])))!.Field);
        Assert.Equal("attachments[0].content", MailService.Validate(Invoice(new MailAttachment("a.pdf", "application/pdf", null!)))!.Field);
        Assert.All(new[] { MailService.Validate(null)!, MailService.Validate(Invoice() with { To = [] })! }, r => Assert.Equal(400, r.Status));
    }

    [Fact]
    public void TheSizeCountsTheTextsAndTheDecodedAttachments()
        => Assert.Equal(Encoding.UTF8.GetByteCount("Guten Tag,\nanbei die Rechnung.") + 1000,
            MailService.SizeOf(Invoice(new MailAttachment("a.pdf", "application/pdf", new byte[1000]))));
}

/// <summary>Mail through MatCloud over HTTP and in the business layer, against a real PostgreSQL (MATCLOUD_TEST_DB).</summary>
public sealed class MailTests
{
    private static WebApplicationFactory<Program> App(TestDatabase test, RecordingMailTransport transport, IDictionary<string, string?>? settings = null)
        => TestApp.Create(test, settings: settings).WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddSingleton<IMailTransport>(transport)));

    private static MailMessage Invoice(string to = "kunde@example.org") => new()
    {
        To = [to],
        Subject = "Rechnung RE-2026-0042",
        Text = "Guten Tag, anbei die Rechnung.",
        SenderName = "Muster GmbH",
        ReplyTo = "rechnung@muster.example",
        Attachments = [new MailAttachment("RE-2026-0042.pdf", "application/pdf", Encoding.ASCII.GetBytes("%PDF-1.7"))],
    };

    private static async Task SetUpOwnServerAsync(WebApplicationFactory<Program> app, TestDatabase test, User admin, int? dailyLimit = null)
    {
        var outcome = await MailService.SaveSettingsAsync(test.NewContext(), new Actor(admin.Id, true), app.Services.GetRequiredService<MailSetup>(),
            new MailSettingsInput("smtp.example.com", null, MailSecurity.StartTls, "cloud", "geheim-123", false, "cloud@example.com", dailyLimit));
        Assert.True(outcome.Ok, outcome.Error);
    }

    [DbFact]
    public async Task WithoutAMailServerTheCloudSaysSoAndSendsNothing()
    {
        await using var test = await TestDatabase.CreateAsync();
        await test.AddUserAsync("anna", password: "anna-password");
        var transport = new RecordingMailTransport();
        await using var app = App(test, transport);
        var (device, _) = await TestApp.DeviceAsync(app, CloudApps.Bill, "ANNA-PC");

        var status = (await device.GetFromJsonAsync<MailStatus>(MailContract.Status, CloudContract.Json))!;
        Assert.False(status.Available);
        Assert.Null(status.SenderAddress);
        Assert.Equal(MailContract.MaxRecipients, status.MaxRecipients);

        var send = await device.PostAsJsonAsync(MailContract.Send, Invoice(), CloudContract.Json);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, send.StatusCode);
        Assert.Contains("versendet keine Mails", (await send.Content.ReadFromJsonAsync<ApiError>(CloudContract.Json))!.Message);
        Assert.Empty(transport.Sent);
    }

    [DbFact]
    public async Task ADeviceOfAnyAppSendsThroughTheOwnServerAndTheAccountSeesItWithoutTheText()
    {
        await using var test = await TestDatabase.CreateAsync();
        var admin = await test.AddUserAsync("admin", admin: true, password: "admin-password");
        var anna = await test.AddUserAsync("anna", password: "anna-password");
        await test.AddUserAsync("bert", password: "bert-password");
        var transport = new RecordingMailTransport();
        await using var app = App(test, transport);
        await SetUpOwnServerAsync(app, test, admin);
        var (bill, _) = await TestApp.DeviceAsync(app, CloudApps.Bill, "ANNA-PC");

        var status = (await bill.GetFromJsonAsync<MailStatus>(MailContract.Status, CloudContract.Json))!;
        Assert.True(status.Available);
        Assert.Equal("cloud@example.com", status.SenderAddress);
        Assert.Equal(MailService.DefaultDailyLimit, status.DailyLimit);
        Assert.Equal(0, status.SentToday);

        var send = await bill.PostAsJsonAsync(MailContract.Send, Invoice(), CloudContract.Json);
        Assert.Equal(HttpStatusCode.OK, send.StatusCode);
        var sent = (await send.Content.ReadFromJsonAsync<MailSent>(CloudContract.Json))!;
        Assert.True(sent.Id > 0);

        var (server, message) = Assert.Single(transport.Sent);
        Assert.Equal("smtp.example.com", server.Host);
        Assert.Equal(587, server.Port);
        Assert.Equal("geheim-123", server.Password);
        Assert.Equal("\"Muster GmbH\" <cloud@example.com>", message.From.ToString());
        Assert.Equal("rechnung@muster.example", message.ReplyTo.Mailboxes.Single().Address);
        Assert.Equal("RE-2026-0042.pdf", Assert.IsType<MimePart>(Assert.Single(message.Attachments)).FileName);

        // a device of another app sends too: no module, no grant needed
        var (paper, _) = await TestApp.DeviceAsync(app, CloudApps.Paper, "ANNA-MAC");
        Assert.Equal(HttpStatusCode.OK, (await paper.PostAsJsonAsync(MailContract.Send, Invoice("steuer@example.org") with { SenderName = null, ReplyTo = null }, CloudContract.Json)).StatusCode);
        Assert.Equal("\"anna\" <cloud@example.com>", transport.Sent[1].Message.From.ToString());
        Assert.Empty(transport.Sent[1].Message.ReplyTo);
        Assert.Equal(2, (await bill.GetFromJsonAsync<MailStatus>(MailContract.Status, CloudContract.Json))!.SentToday);

        // the record: who, where to, the subject and the size – never the text
        var record = await test.NewContext().SentMails.AsNoTracking().SingleAsync(m => m.Id == sent.Id);
        Assert.Equal((anna.Id, "bill", "ANNA-PC", "kunde@example.org", "Rechnung RE-2026-0042", 1, true), (record.UserId, record.App, record.DeviceName, record.Recipients, record.Subject, record.Attachments, record.Delivered));
        var anyText = await test.NewContext().SentMails.AnyAsync(m => m.Subject.Contains("anbei") || m.Recipients.Contains("anbei"));
        Assert.False(anyText);

        // the account sees them, another account and the stored password do not show up anywhere
        var annaBrowser = await BrowserAsync(app, "anna", "anna-password");
        var page = await annaBrowser.GetStringAsync("/Account/Mails");
        Assert.Contains("Rechnung RE-2026-0042", page);
        Assert.Contains("steuer@example.org", page);
        Assert.Contains("ThixBill", page);
        Assert.Contains("ThixPaper", page);
        Assert.DoesNotContain("Rechnung RE-2026-0042", await (await BrowserAsync(app, "bert", "bert-password")).GetStringAsync("/Account/Mails"));
        var stored = await test.NewContext().SystemSettings.AsNoTracking().SingleAsync(s => s.Key == "Mail.Password");
        Assert.DoesNotContain("geheim-123", stored.Value);

        // the administration: settings and numbers, no mail of an account
        var adminBrowser = await BrowserAsync(app, "admin", "admin-password");
        var adminPage = await adminBrowser.GetStringAsync("/Admin/Mail");
        Assert.Contains("smtp.example.com", adminPage);
        Assert.Contains("Ein Passwort ist gespeichert", adminPage);
        Assert.DoesNotContain("geheim-123", adminPage);
        Assert.DoesNotContain("Rechnung RE-2026-0042", adminPage);
        Assert.NotEqual(HttpStatusCode.OK, (await annaBrowser.GetAsync("/Admin/Mail")).StatusCode);
    }

    [DbFact]
    public async Task TheDailyLimitTheSizeAndARefusingServerAreAnswered()
    {
        await using var test = await TestDatabase.CreateAsync();
        var admin = await test.AddUserAsync("admin", admin: true, password: "admin-password");
        await test.AddUserAsync("anna", password: "anna-password");
        var transport = new RecordingMailTransport();
        await using var app = App(test, transport);
        await SetUpOwnServerAsync(app, test, admin, dailyLimit: 2);
        var (device, _) = await TestApp.DeviceAsync(app, CloudApps.Bill, "ANNA-PC");

        // a wrong field is 400 at the field of the contract, too large is 413 – neither counts
        var wrong = await device.PostAsJsonAsync(MailContract.Send, Invoice("kein-empfänger"), CloudContract.Json);
        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        Assert.Equal("to[0]", (await wrong.Content.ReadFromJsonAsync<ApiError>(CloudContract.Json))!.Field);
        var large = Invoice() with { Attachments = [new MailAttachment("gross.pdf", "application/pdf", new byte[MailContract.MaxMessageBytes])] };
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await device.PostAsJsonAsync(MailContract.Send, large, CloudContract.Json)).StatusCode);

        // the mail server refuses: 502 with its words, recorded as refused, and it counts
        transport.Refuse = "5.7.1 Relaying denied";
        var refused = await device.PostAsJsonAsync(MailContract.Send, Invoice(), CloudContract.Json);
        Assert.Equal(HttpStatusCode.BadGateway, refused.StatusCode);
        Assert.Contains("5.7.1 Relaying denied", (await refused.Content.ReadFromJsonAsync<ApiError>(CloudContract.Json))!.Message);
        var record = await test.NewContext().SentMails.AsNoTracking().SingleAsync();
        Assert.False(record.Delivered);
        Assert.Equal("5.7.1 Relaying denied", record.Error);

        transport.Refuse = null;
        Assert.Equal(HttpStatusCode.OK, (await device.PostAsJsonAsync(MailContract.Send, Invoice(), CloudContract.Json)).StatusCode);
        var over = await device.PostAsJsonAsync(MailContract.Send, Invoice(), CloudContract.Json);
        Assert.Equal((HttpStatusCode)429, over.StatusCode);
        Assert.Contains("Tageslimit von 2", (await over.Content.ReadFromJsonAsync<ApiError>(CloudContract.Json))!.Message);
        Assert.Single(transport.Sent);

        // the housekeeping takes records older than 90 days
        await test.NewContext().SentMails.ExecuteUpdateAsync(s => s.SetProperty(m => m.SentDate, DateTime.UtcNow.AddDays(-MailService.KeepDays - 1)));
        Assert.Equal(2, await MailService.CleanUpAsync(test.NewContext()));
    }

    [DbFact]
    public async Task TheAdministrationSetsLimitsForTheCloudAndForEachAccount()
    {
        await using var test = await TestDatabase.CreateAsync();
        var admin = await test.AddUserAsync("admin", admin: true, password: "admin-password");
        var anna = await test.AddUserAsync("anna", password: "anna-password");
        var bert = await test.AddUserAsync("bert", password: "bert-password");
        var carl = await test.AddUserAsync("carl", password: "carl-password");
        await test.AddUserAsync("dora", password: "dora-password");
        var transport = new RecordingMailTransport();
        await using var app = App(test, transport);
        var setup = app.Services.GetRequiredService<MailSetup>();
        var actor = new Actor(admin.Id, true);

        // the defaults of the cloud: 30 days, all accounts together, recipients per mail – each checked
        MailSettingsInput Settings(int? monthly, int? cloud, int? recipients)
            => new("smtp.example.com", null, MailSecurity.StartTls, null, null, false, "cloud@example.com", 10, monthly, cloud, recipients);
        Assert.Equal("MonthlyLimit", (await MailService.SaveSettingsAsync(test.NewContext(), actor, setup, Settings(0, null, null))).Field);
        Assert.Equal("CloudDailyLimit", (await MailService.SaveSettingsAsync(test.NewContext(), actor, setup, Settings(null, 0, null))).Field);
        Assert.Equal("MaxRecipients", (await MailService.SaveSettingsAsync(test.NewContext(), actor, setup, Settings(null, null, MailContract.MaxRecipients + 1))).Field);
        Assert.True((await MailService.SaveSettingsAsync(test.NewContext(), actor, setup, Settings(3, 6, 2))).Ok);
        var settings = await MailService.SettingsAsync(test.NewContext(), actor);
        Assert.Equal((10, 3, 6, 2), (settings.DailyLimit, settings.MonthlyLimit, settings.CloudDailyLimit, settings.MaxRecipients));

        var (annaDevice, _) = await TestApp.DeviceAsync(app, CloudApps.Bill, "ANNA-PC");
        var status = (await annaDevice.GetFromJsonAsync<MailStatus>(MailContract.Status, CloudContract.Json))!;
        Assert.Equal((true, 2, 10, 3, 0), (status.Available, status.MaxRecipients, status.DailyLimit, status.MonthlyLimit, status.SentMonth));
        var many = await annaDevice.PostAsJsonAsync(MailContract.Send, Invoice() with { Cc = ["a@example.org", "b@example.org"] }, CloudContract.Json);
        Assert.Equal(HttpStatusCode.BadRequest, many.StatusCode);
        Assert.Contains("Höchstens 2 Empfänger", (await many.Content.ReadFromJsonAsync<ApiError>(CloudContract.Json))!.Message);

        // an own daily limit for anna
        Assert.Equal("MailDailyLimit", (await MailService.SaveUserLimitAsync(test.NewContext(), actor, anna.Id, new MailUserLimitInput(false, -1, null))).Field);
        Assert.True((await MailService.SaveUserLimitAsync(test.NewContext(), actor, anna.Id, new MailUserLimitInput(false, 1, null))).Ok);
        Assert.Equal(HttpStatusCode.OK, (await annaDevice.PostAsJsonAsync(MailContract.Send, Invoice(), CloudContract.Json)).StatusCode);
        var annaOver = await annaDevice.PostAsJsonAsync(MailContract.Send, Invoice(), CloudContract.Json);
        Assert.Equal((HttpStatusCode)429, annaOver.StatusCode);
        Assert.Contains("Tageslimit von 1 ", (await annaOver.Content.ReadFromJsonAsync<ApiError>(CloudContract.Json))!.Message);
        var annaLimit = (await MailService.UserLimitAsync(test.NewContext(), actor, anna.Id))!;
        Assert.Equal((1, 10, 1, 3, 1), (annaLimit.EffectiveDailyLimit, annaLimit.DefaultDailyLimit, annaLimit.SentToday, annaLimit.EffectiveMonthlyLimit, annaLimit.SentMonth));

        // bert is stopped: the apps do not offer it, a send is 403 and not recorded
        Assert.True((await MailService.SaveUserLimitAsync(test.NewContext(), actor, bert.Id, new MailUserLimitInput(true, null, null))).Ok);
        var (bertDevice, _) = await TestApp.DeviceAsync(app, CloudApps.Paper, "BERT-PC", "bert", "bert-password");
        var bertStatus = (await bertDevice.GetFromJsonAsync<MailStatus>(MailContract.Status, CloudContract.Json))!;
        Assert.False(bertStatus.Available);
        Assert.Contains("gesperrt", bertStatus.Note);
        Assert.Equal(HttpStatusCode.Forbidden, (await bertDevice.PostAsJsonAsync(MailContract.Send, Invoice(), CloudContract.Json)).StatusCode);

        // carl reaches the default for 30 days
        var (carlDevice, _) = await TestApp.DeviceAsync(app, CloudApps.Bill, "CARL-PC", "carl", "carl-password");
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await carlDevice.PostAsJsonAsync(MailContract.Send, Invoice(), CloudContract.Json)).StatusCode);
        }

        var carlOver = await carlDevice.PostAsJsonAsync(MailContract.Send, Invoice(), CloudContract.Json);
        Assert.Equal((HttpStatusCode)429, carlOver.StatusCode);
        Assert.Contains("30 Tagen", (await carlOver.Content.ReadFromJsonAsync<ApiError>(CloudContract.Json))!.Message);

        // all accounts together: 4 of 6 sent, dora sends 2, then the cloud is full for everyone
        var (doraDevice, _) = await TestApp.DeviceAsync(app, CloudApps.Bill, "DORA-PC", "dora", "dora-password");
        Assert.Equal(HttpStatusCode.OK, (await doraDevice.PostAsJsonAsync(MailContract.Send, Invoice(), CloudContract.Json)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await doraDevice.PostAsJsonAsync(MailContract.Send, Invoice(), CloudContract.Json)).StatusCode);
        var full = await doraDevice.PostAsJsonAsync(MailContract.Send, Invoice(), CloudContract.Json);
        Assert.Equal((HttpStatusCode)429, full.StatusCode);
        Assert.Contains("alle Konten", (await full.Content.ReadFromJsonAsync<ApiError>(CloudContract.Json))!.Message);
        Assert.Equal(6, transport.Sent.Count);

        // the administration sees the accounts with numbers and their limits; the page of an account has its mail limits
        var accounts = await MailService.AccountsAsync(test.NewContext(), actor);
        Assert.Equal(["carl", "dora", "anna", "bert"], accounts.Select(a => a.UserName));
        Assert.True(accounts.Single(a => a.UserName == "bert").Blocked);
        Assert.Equal((1, 1, true), accounts.Single(a => a.UserName == "anna") is var a ? (a.Today, a.DailyLimit, a.OwnLimits) : default);
        var adminBrowser = await BrowserAsync(app, "admin", "admin-password");
        var adminPage = await adminBrowser.GetStringAsync("/Admin/Mail");
        Assert.Contains("Gesperrt", adminPage);
        Assert.Contains("Alle Konten zusammen", adminPage);
        Assert.Contains("Mail über die MatCloud", await adminBrowser.GetStringAsync($"/Admin/Users/Edit?id={anna.Id}"));

        // nothing of its own left: the row goes, the defaults apply again
        Assert.True((await MailService.SaveUserLimitAsync(test.NewContext(), actor, anna.Id, new MailUserLimitInput(false, null, null))).Ok);
        Assert.False(await test.NewContext().MailLimits.AnyAsync(l => l.UserId == anna.Id));
        Assert.Null(await MailService.UserLimitAsync(test.NewContext(), actor, 999_999));
        Assert.True((await MailService.SaveUserLimitAsync(test.NewContext(), actor, 999_999, new MailUserLimitInput(true, null, null))).NotFound);
        await Assert.ThrowsAsync<NotAllowedException>(() => MailService.UserLimitAsync(test.NewContext(), new Actor(carl.Id, false), anna.Id));
    }

    [DbFact]
    public async Task MatSmtpBoundByABrokerWinsOverTheOwnSettings()
    {
        await using var test = await TestDatabase.CreateAsync();
        var admin = await test.AddUserAsync("admin", admin: true, password: "admin-password");
        await test.AddUserAsync("anna", password: "anna-password");
        var transport = new RecordingMailTransport();
        await using var app = App(test, transport, new Dictionary<string, string?>
        {
            ["MATSMTP_HOST"] = "mattiverse-matsmtp-matsmtp",
            ["MATSMTP_PORT"] = "2025",
            ["MATSMTP_USERNAME"] = "matcloud",
            ["MATSMTP_PASSWORD"] = "relay-secret",
            ["MATSMTP_FROM"] = "matcloud@example.net",
            ["MATSMTP_TLS"] = "none",
        });
        await SetUpOwnServerAsync(app, test, admin);
        var (device, _) = await TestApp.DeviceAsync(app, CloudApps.Bill, "ANNA-PC");

        Assert.Equal("matcloud@example.net", (await device.GetFromJsonAsync<MailStatus>(MailContract.Status, CloudContract.Json))!.SenderAddress);
        Assert.Equal(HttpStatusCode.OK, (await device.PostAsJsonAsync(MailContract.Send, Invoice(), CloudContract.Json)).StatusCode);
        var (server, message) = Assert.Single(transport.Sent);
        Assert.True(server.Fixed);
        Assert.Equal(("mattiverse-matsmtp-matsmtp", 2025, MailSecurity.None, "matcloud", "relay-secret"), (server.Host, server.Port, server.Security, server.UserName, server.Password));
        Assert.Equal("matcloud@example.net", message.From.Mailboxes.Single().Address);

        var page = await (await BrowserAsync(app, "admin", "admin-password")).GetStringAsync("/Admin/Mail");
        Assert.Contains("Die Mails gehen über MatSMTP", page);
        Assert.DoesNotContain("relay-secret", page);

        // MatCloud says what it consumes
        var definition = await app.CreateClient().GetStringAsync("/api");
        Assert.Contains("mail.smtp", definition);
    }

    [DbFact]
    public async Task TheAdministrationChecksTheSettingsAndSendsATestMail()
    {
        await using var test = await TestDatabase.CreateAsync();
        var admin = await test.AddUserAsync("admin", admin: true);
        var anna = await test.AddUserAsync("anna");
        var transport = new RecordingMailTransport();
        await using var app = App(test, transport);
        var setup = app.Services.GetRequiredService<MailSetup>();
        var actor = new Actor(admin.Id, true);

        Assert.Equal("SenderAddress", (await MailService.SaveSettingsAsync(test.NewContext(), actor, setup, new MailSettingsInput("smtp.example.com", null, MailSecurity.Tls, null, null, false, null, null))).Field);
        Assert.Equal("Host", (await MailService.SaveSettingsAsync(test.NewContext(), actor, setup, new MailSettingsInput("https://smtp.example.com", null, MailSecurity.Tls, null, null, false, "c@example.com", null))).Field);
        Assert.Equal("Port", (await MailService.SaveSettingsAsync(test.NewContext(), actor, setup, new MailSettingsInput("smtp.example.com", 70000, MailSecurity.Tls, null, null, false, "c@example.com", null))).Field);
        Assert.Equal("DailyLimit", (await MailService.SaveSettingsAsync(test.NewContext(), actor, setup, new MailSettingsInput("smtp.example.com", null, MailSecurity.Tls, null, null, false, "c@example.com", 0))).Field);
        await Assert.ThrowsAsync<NotAllowedException>(() => MailService.SaveSettingsAsync(test.NewContext(), new Actor(anna.Id, false), setup,
            new MailSettingsInput("smtp.example.com", null, MailSecurity.Tls, null, null, false, "c@example.com", null)));

        Assert.True((await MailService.SaveSettingsAsync(test.NewContext(), actor, setup, new MailSettingsInput(" smtp.example.com ", null, MailSecurity.Tls, "u", "p", false, "c@example.com", 50))).Ok);
        var settings = await MailService.SettingsAsync(test.NewContext(), actor);
        Assert.Equal(("smtp.example.com", 465, MailSecurity.Tls, "u", true, "c@example.com", 50), (settings.Host, settings.Port, settings.Security, settings.UserName, settings.HasPassword, settings.SenderAddress, settings.DailyLimit));

        // an empty password keeps the stored one, "remove" removes it
        Assert.True((await MailService.SaveSettingsAsync(test.NewContext(), actor, setup, new MailSettingsInput("smtp.example.com", 465, MailSecurity.Tls, "u", "", false, "c@example.com", 50))).Ok);
        Assert.Equal("p", (await MailService.ServerAsync(test.NewContext(), setup))!.Password);
        Assert.True((await MailService.SaveSettingsAsync(test.NewContext(), actor, setup, new MailSettingsInput("smtp.example.com", 465, MailSecurity.Tls, "u", "", true, "c@example.com", 50))).Ok);
        Assert.Null((await MailService.ServerAsync(test.NewContext(), setup))!.Password);

        Assert.True((await MailService.SendTestAsync(test.NewContext(), actor, setup, "admin@example.com")).Ok);
        Assert.Equal("Testmail der MatCloud", Assert.Single(transport.Sent).Message.Subject);
        Assert.Equal(0, await test.NewContext().SentMails.CountAsync());

        // an empty server switches the mail off
        Assert.True((await MailService.SaveSettingsAsync(test.NewContext(), actor, setup, new MailSettingsInput("", null, MailSecurity.StartTls, null, null, false, null, null))).Ok);
        Assert.Null(await MailService.ServerAsync(test.NewContext(), setup));
    }

    /// <summary>A browser signed in (the cookie stays in the client).</summary>
    private static async Task<HttpClient> BrowserAsync(WebApplicationFactory<Program> app, string userName, string password)
    {
        var client = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });
        var login = await client.GetStringAsync("/Account/Login");
        var token = Regex.Match(login, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;
        var answer = await client.PostAsync("/Account/Login", new FormUrlEncodedContent([new("UserName", userName), new("Password", password), new("__RequestVerificationToken", token)]));
        Assert.Equal(HttpStatusCode.Redirect, answer.StatusCode);
        return client;
    }
}
