using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using MatCloud.Contract;
using MatCloud.Core.Business;
using Microsoft.AspNetCore.Mvc.Testing;

namespace MatCloud.Tests;

/// <summary>
/// The module "study": the package MatStudy.CloudModule with MatStudy.Web (MatStudy's repository; its own tests are there) in the whole app – the pages under /Study in
/// MatCloud's shell, its API for apps behind the device tokens of "study" only, what an account keeps for itself and shares in a group, its usage and the end of its data.
/// </summary>
public sealed class StudyModuleTests
{
    private const string Api = "/api/v1/study/";

    [DbFact]
    public async Task MatStudy_lives_under_Study_in_MatClouds_shell()
    {
        await using var test = await TestDatabase.CreateAsync();
        await test.AddUserAsync("anna", password: "anna-password");
        await using var app = TestApp.Create(test);

        var anonymous = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.Contains("/Account/Login", (await anonymous.GetAsync("/Study/Home")).Headers.Location?.OriginalString);
        Assert.Contains("/Account/Login", (await anonymous.GetAsync("/Study/Join/" + Guid.NewGuid())).Headers.Location?.OriginalString);
        Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync("/Study/sw.js")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync("/_content/MatStudy.Web/css/app.css")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync($"/api/v1/study/calendar/{Guid.NewGuid()}.ics")).StatusCode);

        var browser = await SignInAsync(app);
        Assert.Equal("/Study/Home", (await browser.GetAsync("/Study")).Headers.Location?.OriginalString);
        Assert.Equal("/Study/Start", (await browser.GetAsync("/Study/Home")).Headers.Location?.OriginalString);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/Study/Start")).StatusCode);
        var device = await DeviceAsync(app, CloudApps.Study, "anna");
        await StartAsync(device);
        var group = await GroupAsync(device, "Klasse 9b");

        foreach (var path in new[] { "Home", "Timetable", "Timetable/Edit", "Homework", "Exams", "Grades", "Cards", "Subjects", "Terms", "Calendar", "FreeDays", "Import", "Groups", $"Groups/View?id={group}", $"Groups/Invite?id={group}", "Account/Notifications", "Account/Feed", "Data" })
        {
            var page = await browser.GetAsync("/Study/" + path);
            Assert.True(page.StatusCode == HttpStatusCode.OK, $"{path}: {(int)page.StatusCode} {page.Headers.Location}");
            var html = await page.Content.ReadAsStringAsync();
            Assert.Contains("/_content/MatStudy.Web/css/app.css", html);
            Assert.Contains("data-app=\"matstudy\"", html);
            Assert.Contains("data-matstudy-worker=\"/Study/sw.js\"", html);
        }

        // the pages of the other products at a similar name are still their own
        foreach (var path in new[] { "/Calendar", "/Family/Circle/New", "/Do/Account/Notifications" })
        {
            Assert.DoesNotContain("data-matstudy-worker", await browser.GetStringAsync(path));
        }

        // the app in the store: its name alone stands in the menu of every page
        Assert.Contains("<li class=\"mc-app mc-app--store\" data-app=\"matstudy\">", await browser.GetStringAsync("/Apps/All"));
    }

    [DbFact]
    public async Task What_an_account_enters_is_its_own_and_a_group_shares_only_what_it_is_given()
    {
        await using var test = await TestDatabase.CreateAsync();
        var user = await test.AddUserAsync("anna", password: "anna-password");
        await test.AddUserAsync("ben", password: "ben-password");
        await using var app = TestApp.Create(test);
        var anna = await DeviceAsync(app, CloudApps.Study, "anna");
        var ben = await DeviceAsync(app, CloudApps.Study, "ben");

        // the device of another app and a browser without a device do not reach it
        Assert.Equal(HttpStatusCode.Forbidden, (await (await DeviceAsync(app, CloudApps.Family, "anna")).GetAsync(Api + "me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.CreateClient().GetAsync(Api + "me")).StatusCode);

        await StartAsync(anna);
        await StartAsync(ben);
        var group = await GroupAsync(anna, "Klasse 9b");
        var own = await PostAsync(anna, "events", new { title = "Zahnarzt", start = "2027-03-01" });
        var shared = await PostAsync(anna, "events", new { title = "Ausflug", start = "2027-03-02", group });

        // nobody else's before the invitation, and after it only what is shared
        Assert.Equal(HttpStatusCode.NotFound, (await ben.GetAsync($"{Api}groups/{group}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ben.GetAsync($"{Api}events/{Id(shared)}")).StatusCode);
        var invite = await PostAsync(anna, $"groups/{group}/invites", new { role = "member" });
        var token = Regex.Match(invite.GetRawText(), "[0-9a-f]{8}-[0-9a-f-]{27}").Value;
        Assert.True((await ben.PostAsJsonAsync($"{Api}invites/{token}/join", new { })).IsSuccessStatusCode);
        Assert.Contains("Ausflug", await ben.GetStringAsync($"{Api}events/{Id(shared)}"));
        Assert.Equal(HttpStatusCode.NotFound, (await ben.GetAsync($"{Api}events/{Id(own)}")).StatusCode);

        // the browser asks for a photo every time: signing out ends it there too; the photo of a private homework is nobody else's
        var before = await AppService.UsageAsync(test.Db, user.Id, CloudApps.Study);
        using var picture = new ByteArrayContent(Samples.Picture(400, 300));
        picture.Headers.ContentType = new("image/png");
        using var sheet = new MultipartFormDataContent { { new StringContent("Arbeitsblatt"), "text" }, { new StringContent("2027-03-03"), "due" }, { picture, "photos", "blatt.png" } };
        var sent = await anna.PostAsync(Api + "homework", sheet);
        Assert.True(sent.StatusCode == HttpStatusCode.Created, await sent.Content.ReadAsStringAsync());
        var kept = (await sent.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("photos")[0];
        var photo = await anna.GetAsync($"{Api}photos/{Id(kept)}");
        Assert.Equal((HttpStatusCode.OK, true, false), (photo.StatusCode, photo.Headers.CacheControl!.NoCache, photo.Headers.CacheControl.MaxAge.HasValue));
        Assert.NotNull(photo.Headers.ETag);
        Assert.Equal(HttpStatusCode.NotFound, (await ben.GetAsync($"{Api}photos/{Id(kept)}")).StatusCode);

        // what Anna keeps is counted for her, the photo too; "delete the data of this app" takes it all, and her devices of the app are signed out with it
        var usage = await AppService.UsageAsync(test.Db, user.Id, CloudApps.Study);
        var size = (await photo.Content.ReadAsByteArrayAsync()).Length;
        Assert.True(size > 0 && usage.Bytes - before.Bytes >= size, $"{size}: {before} -> {usage}");
        var browser = await SignInAsync(app);
        var row = Regex.Match(await browser.GetStringAsync("/Storage"), "<a class=\"mc-data__row\" href=\"/Apps/Detail\\?id=study\".*?</a>", RegexOptions.Singleline).Value;
        Assert.Contains(UiHtml.Bytes(usage.Bytes), WebUtility.HtmlDecode(row));
        var detail = await browser.GetStringAsync("/Apps/Detail?id=study");
        var form = Regex.Match(detail, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;
        var deleted = await browser.PostAsync("/Apps/Detail?id=study&handler=Delete", new FormUrlEncodedContent([new("id", "study"), new("__RequestVerificationToken", form)]));
        Assert.Equal(HttpStatusCode.Redirect, deleted.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anna.GetAsync(Api + "me")).StatusCode);
        Assert.Equal("/Study/Start", (await browser.GetAsync("/Study/Home")).Headers.Location?.OriginalString);
        Assert.Equal(HttpStatusCode.OK, (await ben.GetAsync(Api + "me")).StatusCode);
    }

    /// <summary>A pupil with a running term and one subject.</summary>
    private static async Task StartAsync(HttpClient device)
    {
        Assert.Equal(HttpStatusCode.OK, (await device.GetAsync(Api + "me")).StatusCode);
        static string Day(int days) => DateTime.UtcNow.AddDays(days).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        await PostAsync(device, "start", new { kind = "school", term = new { name = "Halbjahr", start = Day(-30), end = Day(120), scale = "de16", weeks = 1 }, subjects = new[] { "Mathe" } });
    }

    private static async Task<long> GroupAsync(HttpClient device, string name) => Id((await PostAsync(device, "groups", new { name })).GetProperty("group"));

    private static long Id(JsonElement record) => record.GetProperty("id").GetInt64();

    private static async Task<JsonElement> PostAsync(HttpClient device, string path, object body)
    {
        var made = await device.PostAsJsonAsync(Api + path, body);
        Assert.True(made.StatusCode == HttpStatusCode.Created, $"{path}: {(int)made.StatusCode} {await made.Content.ReadAsStringAsync()}");
        return await made.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<HttpClient> DeviceAsync(WebApplicationFactory<Program> app, string id, string user)
    {
        var (device, _) = await TestApp.DeviceAsync(app, id, $"{user}-{id}", user, $"{user}-password");
        device.DefaultRequestHeaders.Add(CloudContract.ProtocolHeader, CloudContract.ProtocolVersion.ToString(System.Globalization.CultureInfo.InvariantCulture));
        return device;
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
