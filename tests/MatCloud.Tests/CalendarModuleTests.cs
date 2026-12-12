using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using MatCloud.Contract;
using MatCloud.Contract.Calendar;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;

namespace MatCloud.Tests;

/// <summary>
/// The module Calendar as MatCloud takes it now: the package ThixCalendar.CloudModule (ThixCalendar's repository; its own tests are there) in the
/// whole app – the pages in MatCloud's shell, its stylesheet, the live route without a session, a device's hand-over into ThixCalendar's own schema.
/// </summary>
public sealed class CalendarModuleTests
{
    [DbFact]
    public async Task The_package_serves_its_pages_files_and_device_api_in_MatClouds_shell()
    {
        await using var test = await TestDatabase.CreateAsync();
        await test.AddUserAsync("anna", password: "anna-password");
        await using var app = TestApp.Create(test);

        // a device of ThixCalendar keeps an ICS account in MatCloud: the account item, then the hand-over
        var (device, login) = await TestApp.DeviceAsync(app, CloudApps.Calendar, "ANNA-PC");
        using var cloud = new MatCloudClient(app.Server.BaseAddress.ToString(), login.Token, "ThixCalendar/1.0.0 (windows)", app.Server.CreateHandler());
        var account = new CalendarAccountItem(CalendarAccountKind.Ics, "Feiertage", "", "https://example.org/feiertage.ics", true, CalendarSyncMode.Cloud);
        await cloud.PushAsync(new SyncPushRequest([new SyncItemDto
        {
            Collection = CalendarContract.Accounts, Key = "ics1", Data = JsonSerializer.Serialize(account, CloudContract.Json), UpdatedAt = DateTimeOffset.UtcNow,
        }]), CancellationToken.None);
        var handed = await cloud.HandOverCalendarAsync(new CalendarHandover("ics1", CalendarAccountKind.Ics, "", "", account.Url), CancellationToken.None);
        Assert.Equal(CalendarCloudState.Connecting, handed.State);
        await using (var connection = new NpgsqlConnection(test.ConnectionString))
        {
            await connection.OpenAsync();
            await using var count = new NpgsqlCommand("SELECT count(*) FROM calendar.\"CalendarConnection\" WHERE \"Account\" = 'ics1'", connection);
            Assert.Equal(1L, await count.ExecuteScalarAsync()); // ThixCalendar's own schema, made by its migrations at the start
        }

        // the pages: behind MatCloud's sign-in, in its shell, with the module's own stylesheet and scripts
        var anonymous = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.Contains("/Account/Login", (await anonymous.GetAsync("/Calendar")).Headers.Location?.OriginalString);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/live/calendar/revision?since=0&timeout=1")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync("/_content/ThixCalendar.Web/css/calendar.css")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync("/_content/ThixCalendar.Web/js/calendar-schedule.js")).StatusCode);

        var browser = await SignInAsync(app);
        foreach (var (path, text) in new[]
                 {
                     ("/Calendar", "Noch keine Kalender"), ("/Calendar/Events", "Termine"), ("/Calendar/Accounts", "Erster Abgleich"),
                     ("/Calendar/Settings", "Neue Konten abgleichen"), ("/Calendar/Event", "Neuer Termin"), ("/Calendar/Connect", "Code holen"),
                 })
        {
            var page = await browser.GetAsync(path);
            var html = await page.Content.ReadAsStringAsync();
            Assert.True(page.StatusCode == HttpStatusCode.OK, $"{path}: {(int)page.StatusCode}");
            Assert.True(html.Contains(text, StringComparison.Ordinal), $"{path}: no \"{text}\"");
            Assert.Contains("data-app=\"thixcalendar\"", html); // MatCloud's shell in ThixCalendar's brand
            Assert.Contains("/_content/ThixCalendar.Web/css/calendar.css", html);
        }

        Assert.Contains("\"latest\"", await browser.GetStringAsync("/live/calendar/revision?since=0&timeout=1"));
    }

    /// <summary>A browser signed in as anna (the cookie stays in the client).</summary>
    private static async Task<HttpClient> SignInAsync(WebApplicationFactory<Program> app)
    {
        var client = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });
        var login = await client.GetStringAsync("/Account/Login");
        var token = Regex.Match(login, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;
        var answer = await client.PostAsync("/Account/Login", new FormUrlEncodedContent(
            [new("UserName", "anna"), new("Password", "anna-password"), new("__RequestVerificationToken", token)]));
        Assert.Equal(HttpStatusCode.Redirect, answer.StatusCode);
        return client;
    }
}
