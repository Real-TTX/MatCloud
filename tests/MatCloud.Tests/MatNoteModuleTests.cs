using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using MatCloud.Contract;
using Microsoft.AspNetCore.Mvc.Testing;

namespace MatCloud.Tests;

/// <summary>
/// The module "note" as MatCloud takes it now: the package MatNote.CloudModule with MatNote.Web (MatNote's repository; its own tests are there) in the whole app
/// (MatNote docs/CLOUD-MODULE.md step 4) – MatNote's pages under /Note in MatCloud's shell and language, its API for apps for the devices of "note", the notes of
/// the old module moved into MatNote at the first visit and their old addresses led there, no general sync of "note" any more.
/// </summary>
public sealed class MatNoteModuleTests
{
    [DbFact]
    public async Task MatNote_lives_under_Note_in_MatClouds_shell_and_takes_the_old_notes_at_the_first_visit()
    {
        await using var test = await TestDatabase.CreateAsync();
        var anna = await test.AddUserAsync("anna", password: "anna-password");
        await using var app = TestApp.Create(test);

        // the notes of the old module, as ThixNote and the old pages wrote them into the general sync
        await OldItemAsync(test, anna.Id, "folders", "Arbeit", "{}");
        await OldItemAsync(test, anna.Id, "notes", "0b9c7d1e-0000-4000-8000-000000000001", """{"path":"Arbeit/Plan.md","content":"# Plan\n\nÄpfel"}""");

        var anonymous = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.Contains("/Account/Login", (await anonymous.GetAsync("/Note/Notes")).Headers.Location?.OriginalString);
        Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync("/_content/MatNote.Web/css/app.css")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync("/_content/MatNote.Web/js/protected.js")).StatusCode);

        var browser = await SignInAsync(app);

        // the first visit makes the person and moves the old notes
        var home = await browser.GetAsync("/Note");
        var homeHtml = await home.Content.ReadAsStringAsync();
        Assert.True(home.StatusCode == HttpStatusCode.OK, $"/Note: {(int)home.StatusCode}");
        Assert.Contains("data-matnote-base=\"/Note\"", homeHtml);                // MatNote's scripts build their addresses from it
        Assert.Contains("data-matnote-live=\"/live/note\"", homeHtml);
        Assert.Contains("/_content/MatNote.Web/css/app.css", homeHtml);          // ICloudModule.Stylesheets
        Assert.Contains("/_content/MatNote.Web/js/app.js", homeHtml);            // _NoteLayout brought MatNote's scripts

        var list = await browser.GetStringAsync("/Note/Notes?layout=list");
        Assert.Contains("Plan", list);
        foreach (var path in new[] { "/Note/Notes", "/Note/Folders", "/Note/Tags", "/Note/Shares", "/Note/Shares/Mine", "/Note/Trash", "/Note/Notes/Edit", "/Note/Notes/Pane?embed=1" })
        {
            var page = await browser.GetAsync(path);
            Assert.True(page.StatusCode == HttpStatusCode.OK, $"{path}: {(int)page.StatusCode}");
        }

        // the open note beside the list is a frame of the same site: allowed for MatCloud's own pages, for no other
        var split = await browser.GetAsync("/Note/Notes?layout=split");
        Assert.Contains("name=\"note-pane\"", await split.Content.ReadAsStringAsync());
        var policy = string.Join(' ', split.Headers.GetValues("Content-Security-Policy"));
        Assert.Contains("frame-src 'self';", policy);
        Assert.Contains("frame-ancestors 'self'", policy);
        Assert.Equal(["SAMEORIGIN"], (await browser.GetAsync("/Note/Notes/Pane?embed=1")).Headers.GetValues("X-Frame-Options"));

        // the old address of a note leads to the moved note
        var moved = (await browser.GetAsync("/Note/View?key=0b9c7d1e-0000-4000-8000-000000000001")).Headers.Location?.OriginalString;
        Assert.Matches("^/Note/Notes/View\\?id=\\d+$", moved);
        Assert.Contains("Äpfel", await browser.GetStringAsync(moved));

        // the live list answers with the cookie
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/live/note/revision?since=0&timeout=1")).StatusCode);

        // a device of "note": MatNote's API under /api/v1/note with MatCloud's device token; the general sync of "note" takes nothing any more
        var (device, _) = await TestApp.DeviceAsync(app, CloudApps.Note, "ANNA-PC");
        device.DefaultRequestHeaders.Add(CloudContract.ProtocolHeader, CloudContract.ProtocolVersion.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var me = await device.GetAsync("/api/v1/note/me");
        Assert.True(me.StatusCode == HttpStatusCode.OK, $"/api/v1/note/me: {(int)me.StatusCode} {await me.Content.ReadAsStringAsync()}");
        Assert.Contains("0b9c7d1e-0000-4000-8000-000000000001", await device.GetStringAsync("/api/v1/note/legacy-ids"));
        var made = await device.PostAsJsonAsync("/api/v1/note/notes", new { title = "Vom Gerät", type = "text", content = "x" });
        Assert.Equal(HttpStatusCode.Created, made.StatusCode);
        Assert.Equal("ANNA-PC", (await made.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("source").GetString());

        var old = await device.PostAsJsonAsync(SyncContract.Push, new SyncPushRequest([new SyncItemDto { Collection = "notes", Key = "x", Data = "{}", UpdatedAt = DateTimeOffset.UtcNow }]), CloudContract.Json);
        Assert.Equal(HttpStatusCode.Forbidden, old.StatusCode);
    }

    /// <summary>MatNote docs/DRIVE.md step 5: the notes as files on the Drive of the same account – one module works in the other's data through the host only.</summary>
    [DbFact]
    public async Task The_notes_are_files_on_the_Drive_of_the_account()
    {
        await using var test = await TestDatabase.CreateAsync();
        await test.AddUserAsync("anna", password: "anna-password");
        await using var app = TestApp.Create(test);
        var browser = await SignInAsync(app);
        var protocol = CloudContract.ProtocolVersion.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var (notes, _) = await TestApp.DeviceAsync(app, CloudApps.Note, "ANNA-PC");
        notes.DefaultRequestHeaders.Remove(CloudContract.ProtocolHeader);
        notes.DefaultRequestHeaders.Add(CloudContract.ProtocolHeader, protocol);
        var (drive, _) = await TestApp.DeviceAsync(app, CloudApps.Drive, "ANNA-PC");
        drive.DefaultRequestHeaders.Remove(CloudContract.ProtocolHeader);
        drive.DefaultRequestHeaders.Add(CloudContract.ProtocolHeader, protocol);
        Assert.Equal(HttpStatusCode.Created, (await notes.PostAsJsonAsync("/api/v1/note/notes", new { title = "Ton", type = "markdown", content = "Freundlich." })).StatusCode);

        // the device of the notes gets nothing of the Drive by it
        Assert.Equal(HttpStatusCode.Forbidden, (await notes.GetAsync("/api/v1/drive/items")).StatusCode);

        var page = await browser.GetStringAsync("/Note/Connections");
        Assert.Contains("name=\"DrivePath\"", page);
        Assert.DoesNotContain("name=\"Server\"", page);
        var token = Regex.Match(page, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;
        var start = await browser.PostAsync("/Note/Connections?handler=Setup", new FormUrlEncodedContent([new("DrivePath", "Notizen"), new("NoteFolder", ""), new("Convert", "false"), new("__RequestVerificationToken", token)]));
        Assert.Equal(HttpStatusCode.Redirect, start.StatusCode);

        var folder = await ItemAsync("/api/v1/drive/items", "Notizen");
        var file = await ItemAsync("/api/v1/drive/items?parentId=" + folder.GetProperty("id").GetInt64(), "Ton.md");
        var id = file.GetProperty("id").GetInt64();
        Assert.Equal("Freundlich.", await drive.GetStringAsync($"/api/v1/drive/items/{id}/content"));

        // at the file "In MatNote öffnen" leads through the host's token to the note
        var open = await browser.GetAsync($"/Drive/drive/open/{id}");
        Assert.StartsWith("/Note/File?file=", open.Headers.Location?.OriginalString, StringComparison.Ordinal);
        Assert.Matches("^/Note/Notes/View\\?id=\\d+$", (await browser.GetAsync(open.Headers.Location)).Headers.Location?.OriginalString);
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync("/Note/File?file=forged")).StatusCode);

        async Task<JsonElement> ItemAsync(string list, string name)
        {
            for (var until = DateTime.UtcNow.AddSeconds(30); ; await Task.Delay(200))
            {
                var items = (await drive.GetFromJsonAsync<JsonElement>(list)).GetProperty("items").EnumerateArray().Where(i => i.GetProperty("name").GetString() == name).ToList();
                if (items.Count == 1)
                {
                    return items[0];
                }

                Assert.True(DateTime.UtcNow < until, $"{name} never came");
            }
        }
    }

    private static Task OldItemAsync(TestDatabase test, long userId, string collection, string key, string json)
        => test.ExecuteAsync($"""
            INSERT INTO "SyncItem" ("UserId", "App", "Collection", "Key", "Data", "Size", "ClientUpdateDate", "Source", "Revision", "UpdateState", "CreateDate", "UpdateDate")
            VALUES ({userId}, 'note', '{collection}', '{key}', '{json.Replace("'", "''", StringComparison.Ordinal)}', {json.Length}, now(), 'ANNA-PC', nextval('"SyncRevision"'), 1, now(), now())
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
