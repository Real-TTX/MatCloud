using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using MatCloud.Contract;
using Microsoft.AspNetCore.Mvc.Testing;

namespace MatCloud.Tests;

/// <summary>
/// The module "do" as MatCloud takes it now: the package MatDo.CloudModule with MatDo.Web (MatDo's repository; its own tests are there) in the whole app
/// (MatDesign docs/PRODUCT-MODULES.md step 4) – MatDo's pages under /Do in MatCloud's shell and brand, its app API for the devices of "do", the items of the
/// old /Do moved into MatDo at the first visit and their old addresses led there, the general sync of "do" keeping only "libraries".
/// </summary>
public sealed class MatDoModuleTests
{
    [DbFact]
    public async Task MatDo_lives_under_Do_in_MatClouds_shell_and_takes_the_old_items_at_the_first_visit()
    {
        await using var test = await TestDatabase.CreateAsync();
        var anna = await test.AddUserAsync("anna", password: "anna-password");
        await using var app = TestApp.Create(test);

        // the cloud list of the old /Do, as ThixDo and the old pages wrote it into the general sync
        await OldItemAsync(test, anna.Id, "projects", "inbox", """{"id":"inbox","revision":1,"updatedAt":"2026-12-01T09:00:00+00:00","updatedBy":"ANNA-PC","name":"Eingang","color":"#808080","isInbox":true,"sortOrder":0,"sections":[],"view":"list"}""");
        await OldItemAsync(test, anna.Id, "tasks", "8c1f5c2e-0000-4000-8000-000000000001", """{"id":"8c1f5c2e-0000-4000-8000-000000000001","revision":3,"updatedAt":"2026-12-01T09:00:00+00:00","updatedBy":"ANNA-PC","createdAt":"2026-12-01T09:00:00+00:00","projectId":"inbox","content":"Milch kaufen","priority":2,"dueDate":"2026-12-02","dueTime":"09:00","durationMinutes":45,"labels":[],"isCompleted":false,"sortOrder":0,"source":"App","comments":[],"completions":[]}""");

        var anonymous = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.Contains("/Account/Login", (await anonymous.GetAsync("/Do/Today")).Headers.Location?.OriginalString);
        Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync("/_content/MatDo.Web/css/app.css")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync("/_content/MatDo.Web/js/quickadd.js")).StatusCode);

        var browser = await SignInAsync(app);
        Assert.Equal("/Do/Today", (await browser.GetAsync("/Do")).Headers.Location?.OriginalString);

        // the first visit makes the person and moves the old items: the task is in MatDo's inbox
        var forward = (await browser.GetAsync("/Do/Inbox")).Headers.Location?.OriginalString;
        Assert.Matches("^/Do/Projects/View\\?id=\\d+", forward);               // MatDo's inbox is the page of its project
        var inbox = await browser.GetAsync(forward);
        var html = await inbox.Content.ReadAsStringAsync();
        Assert.True(inbox.StatusCode == HttpStatusCode.OK, $"{forward}: {(int)inbox.StatusCode}");
        Assert.Contains("Milch kaufen", html);
        Assert.Contains("data-app=\"matdo\"", html);                       // MatCloud's shell in MatDo's brand
        Assert.Contains("/_content/MatDo.Web/css/app.css", html);          // ICloudModule.Stylesheets
        Assert.Contains("data-matdo-base=\"/Do\"", html);                  // MatDo's scripts build their addresses from it
        Assert.Contains("data-matdo-api=\"/live/do\"", html);
        Assert.Contains("id=\"md-quick\"", html);                          // _MatDoLayout brought the quick add dialog
        Assert.Contains("Eingang", html);                                  // MatDo speaks MatCloud's language (German; "Inbox" in English)

        foreach (var path in new[] { "/Do/Today", "/Do/Upcoming", "/Do/Projects", "/Do/Labels", "/Do/Teams", "/Do/Tasks", "/Do/Tasks/Completed", "/Do/Account/Keywords", "/Do/Account/Webhooks", "/Do/Account/Import" })
        {
            var page = await browser.GetAsync(path);
            Assert.True(page.StatusCode == HttpStatusCode.OK, $"{path}: {(int)page.StatusCode}");
        }

        // all tasks as a board with a column per project and as a calendar (MatDo.Module 1.7), switched under /Do
        foreach (var (view, mark) in new[] { ("board", "data-board-project=\""), ("calendar", "md-cal"), ("list", "md-viewswitch") })
        {
            var tasks = await browser.GetStringAsync("/Do/Tasks");
            var switched = await browser.PostAsync("/Do/Tasks?handler=View", new FormUrlEncodedContent(
                [new("__RequestVerificationToken", Regex.Match(tasks, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value), new("view", view)]));
            Assert.Equal(HttpStatusCode.Redirect, switched.StatusCode);
            Assert.StartsWith("/Do/Tasks", switched.Headers.Location?.OriginalString);
            var shown = await browser.GetStringAsync("/Do/Tasks");
            Assert.Contains(mark, shown);
            Assert.Matches($"value=\"{view}\" aria-pressed=\"true\"", shown);
        }

        // an old address leads to the moved task
        var moved = (await browser.GetAsync("/Do/Task?id=8c1f5c2e-0000-4000-8000-000000000001")).Headers.Location?.OriginalString;
        Assert.Matches("^/Do/Tasks/Edit\\?id=\\d+$", moved);
        Assert.Contains("Milch kaufen", await browser.GetStringAsync(moved));

        // the import from Todoist (MatDo.Module 1.5) in MatCloud's shell: a project of its own, the result on the page under /Do
        var form = Regex.Match(await browser.GetStringAsync("/Do/Account/Import"), "<form[^>]*id=\"import-form\".*?</form>", RegexOptions.Singleline).Value;
        using var upload = new MultipartFormDataContent
        {
            { new StringContent(Regex.Match(form, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value), "__RequestVerificationToken" },
            { new StringContent("TYPE,CONTENT,DESCRIPTION,PRIORITY,INDENT,AUTHOR,RESPONSIBLE,DATE,DATE_LANG,TIMEZONE\ntask,Stammtisch,,1,1,,,every 3rd friday,en,\n"), "upload", "Verein.csv" },
        };
        var imported = await browser.PostAsync("/Do/Account/Import", upload);
        Assert.Equal(HttpStatusCode.Redirect, imported.StatusCode);
        Assert.Matches("^/Do/Account/Import\\?id=", imported.Headers.Location?.OriginalString);
        var result = await browser.GetStringAsync(imported.Headers.Location);
        Assert.Contains("id=\"import-done\"", result);
        Assert.Contains("Verein", result);

        // a device of "do": MatDo's app API under /api/v1/do with MatCloud's device token; the general sync of "do" keeps only "libraries"
        var (device, _) = await TestApp.DeviceAsync(app, CloudApps.Do, "ANNA-PC");
        device.DefaultRequestHeaders.Add(CloudContract.ProtocolHeader, CloudContract.ProtocolVersion.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var me = await device.GetAsync("/api/v1/do/me");
        Assert.True(me.StatusCode == HttpStatusCode.OK, $"/api/v1/do/me: {(int)me.StatusCode} {await me.Content.ReadAsStringAsync()}");
        var features = await me.Content.ReadAsStringAsync();
        Assert.Contains("\"attachments\"", features);                     // what the programs offer only when the server can do it
        Assert.Contains("\"duration\"", features);
        Assert.Contains("\"durationMinutes\":45", await device.GetStringAsync("/api/v1/do/changes"));
        Assert.Contains("8c1f5c2e-0000-4000-8000-000000000001", await device.GetStringAsync("/api/v1/do/legacy-ids"));

        // the parser is the package's own (MatDo.Domain 1.5): a day in short, as the apps write it
        var parsed = await device.PostAsJsonAsync("/api/v1/do/parse", new { text = "Zahnarzt mo 9 Uhr" });
        using var read = System.Text.Json.JsonDocument.Parse(await parsed.Content.ReadAsStringAsync());
        Assert.Equal(DayOfWeek.Monday, DateOnly.Parse(read.RootElement.GetProperty("dueDate").GetString()!, System.Globalization.CultureInfo.InvariantCulture).DayOfWeek);

        // … and an ordinal before a weekday is that weekday of the month (MatDo.Domain 1.6)
        parsed = await device.PostAsJsonAsync("/api/v1/do/parse", new { text = "Stammtisch every 3rd friday" });
        Assert.Contains("m:1:3x5", await parsed.Content.ReadAsStringAsync());
        Assert.Contains("\"recurrence\":\"m:1:3x5\"", await device.GetStringAsync("/api/v1/do/changes"));
        // … and any ending of "jede" before a number (MatDo.Domain 1.6.1)
        parsed = await device.PostAsJsonAsync("/api/v1/do/parse", new { text = "Waschmaschine reinigen jede 3 Monate" });
        Assert.Contains("\"m:3\"", await parsed.Content.ReadAsStringAsync());

        var old = await device.PostAsJsonAsync(SyncContract.Push, new SyncPushRequest([new SyncItemDto { Collection = "tasks", Key = "x", Data = "{}", UpdatedAt = DateTimeOffset.UtcNow }]), CloudContract.Json);
        Assert.Equal(HttpStatusCode.Forbidden, old.StatusCode);
        var library = await device.PostAsJsonAsync(SyncContract.Push, new SyncPushRequest([new SyncItemDto { Collection = "libraries", Key = "l1", Data = "{\"name\":\"Büro\"}", UpdatedAt = DateTimeOffset.UtcNow }]), CloudContract.Json);
        Assert.Equal(HttpStatusCode.OK, library.StatusCode);
    }

    private static Task OldItemAsync(TestDatabase test, long userId, string collection, string key, string json)
        => test.ExecuteAsync($"""
            INSERT INTO "SyncItem" ("UserId", "App", "Collection", "Key", "Data", "Size", "ClientUpdateDate", "Source", "Revision", "UpdateState", "CreateDate", "UpdateDate")
            VALUES ({userId}, 'do', '{collection}', '{key}', '{json.Replace("'", "''", StringComparison.Ordinal)}', {json.Length}, now(), 'ANNA-PC', nextval('"SyncRevision"'), 1, now(), now())
            """);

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
