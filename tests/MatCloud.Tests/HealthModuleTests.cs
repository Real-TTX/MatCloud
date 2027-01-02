using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using MatCloud.Contract;
using Microsoft.AspNetCore.Mvc.Testing;

namespace MatCloud.Tests;

/// <summary>
/// The module "health": the package MatHealth.CloudModule with MatHealth.Web (MatHealth's repository; its own tests are there) in the whole app – the pages under /MatHealth
/// in MatCloud's shell beside the health check at /health, its API for apps behind the device tokens of "health" only, what an account keeps for itself and shares by
/// invitation, and the end of its data.
/// </summary>
public sealed class HealthModuleTests
{
    private const string Api = "/api/v1/health/";

    [DbFact]
    public async Task MatHealth_lives_under_MatHealth_in_MatClouds_shell()
    {
        await using var test = await TestDatabase.CreateAsync();
        await test.AddUserAsync("anna", password: "anna-password");
        await using var app = TestApp.Create(test);

        var anonymous = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.Contains("/Account/Login", (await anonymous.GetAsync("/MatHealth/Home")).Headers.Location?.OriginalString);
        Assert.Contains("/Account/Login", (await anonymous.GetAsync("/MatHealth/Join/" + Guid.NewGuid())).Headers.Location?.OriginalString);
        Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync("/MatHealth/sw.js")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync("/_content/MatHealth.Web/css/app.css")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync($"{Api}calendar/{Guid.NewGuid()}.ics")).StatusCode);

        // the health check of MatCloud keeps its address
        var check = await anonymous.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, check.StatusCode);
        Assert.DoesNotContain("MatHealth", await check.Content.ReadAsStringAsync());

        var browser = await SignInAsync(app);
        Assert.Equal("/MatHealth/Home", (await browser.GetAsync("/MatHealth")).Headers.Location?.OriginalString);
        Assert.Equal("/MatHealth/Start", (await browser.GetAsync("/MatHealth/Home")).Headers.Location?.OriginalString);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/MatHealth/Start")).StatusCode);
        var device = await DeviceAsync(app, CloudApps.Health, "anna");
        await StartAsync(device, "Anna");
        var mia = await ProfileAsync(device, "human", "Mia");

        foreach (var path in new[] { "Home", "Add", "Calendar", "Diary", "Diary/Edit?kind=complaint", "Tags", "Food", "Cycle", "Medication", "Readings", "Doctor", "Print", "Pass", "Profiles", $"Profiles/View?id={mia}", $"Profiles/Invite?id={mia}", "Account/Notifications", "Account/Feed", "Data" })
        {
            var page = await browser.GetAsync("/MatHealth/" + path);
            Assert.True(page.StatusCode == HttpStatusCode.OK, $"{path}: {(int)page.StatusCode} {page.Headers.Location}");
            var html = await page.Content.ReadAsStringAsync();
            Assert.Contains("/_content/MatHealth.Web/css/app.css", html);
            Assert.Contains("data-app=\"mathealth\"", html);
            Assert.Contains("data-mathealth-worker=\"/MatHealth/sw.js\"", html);
        }

        // the pages of the other products at a similar name are still their own
        foreach (var path in new[] { "/Calendar", "/Study/Start", "/Do/Account/Notifications" })
        {
            Assert.DoesNotContain("data-mathealth-worker", await browser.GetStringAsync(path));
        }

        // the app in the store: its name alone stands in the menu of every page
        Assert.Contains("<li class=\"mc-app mc-app--store\" data-app=\"mathealth\">", await browser.GetStringAsync("/Apps/All"));
    }

    [DbFact]
    public async Task What_an_account_enters_about_itself_is_its_own_and_a_pet_is_shared_by_invitation()
    {
        await using var test = await TestDatabase.CreateAsync();
        await test.AddUserAsync("anna", password: "anna-password");
        await test.AddUserAsync("ben", password: "ben-password");
        await using var app = TestApp.Create(test);
        var anna = await DeviceAsync(app, CloudApps.Health, "anna");
        var ben = await DeviceAsync(app, CloudApps.Health, "ben");

        // the device of another app and a browser without a device do not reach it
        Assert.Equal(HttpStatusCode.Forbidden, (await (await DeviceAsync(app, CloudApps.Study, "anna")).GetAsync(Api + "me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.CreateClient().GetAsync(Api + "me")).StatusCode);

        var own = await StartAsync(anna, "Anna");
        await StartAsync(ben, "Ben");
        var balu = await ProfileAsync(anna, "pet", "Balu");
        var secret = await PostAsync(anna, $"profiles/{own}/entries", new { kind = "food", text = "Geheim" });
        await PostAsync(anna, $"profiles/{balu}/entries", new { kind = "food", text = "Trockenfutter" });

        // nobody else's before the invitation, and after it only the profile of the pet
        Assert.Equal(HttpStatusCode.NotFound, (await ben.GetAsync($"{Api}profiles/{balu}/entries")).StatusCode);
        var invite = await PostAsync(anna, $"profiles/{balu}/invites", new { role = "carer" });
        var token = Regex.Match(invite.GetRawText(), "[0-9a-f]{8}-[0-9a-f-]{27}").Value;
        Assert.True((await ben.PostAsJsonAsync($"{Api}invites/{token}/join", new { })).IsSuccessStatusCode);
        Assert.Contains("Trockenfutter", await ben.GetStringAsync($"{Api}profiles/{balu}/entries"));
        Assert.Contains("Balu", await ben.GetStringAsync($"{Api}profiles/{balu}/report"));
        foreach (var path in new[] { "entries", $"entries/{Id(secret)}", "report", "pass" })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await ben.GetAsync($"{Api}profiles/{own}/{path}")).StatusCode);
        }

        // "delete the data of this app" takes what is Anna's, and her devices of the app are signed out with it; Ben goes on
        var browser = await SignInAsync(app);
        var detail = await browser.GetStringAsync("/Apps/Detail?id=health");
        var form = Regex.Match(detail, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;
        var deleted = await browser.PostAsync("/Apps/Detail?id=health&handler=Delete", new FormUrlEncodedContent([new("id", "health"), new("__RequestVerificationToken", form)]));
        Assert.Equal(HttpStatusCode.Redirect, deleted.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anna.GetAsync(Api + "me")).StatusCode);
        Assert.Equal("/MatHealth/Start", (await browser.GetAsync("/MatHealth/Home")).Headers.Location?.OriginalString);
        Assert.Equal(HttpStatusCode.OK, (await ben.GetAsync(Api + "me")).StatusCode);
        Assert.Contains("Trockenfutter", await ben.GetStringAsync($"{Api}profiles/{balu}/entries"));
    }

    /// <summary>The own profile; its id.</summary>
    private static async Task<long> StartAsync(HttpClient device, string name)
    {
        var started = await device.PostAsJsonAsync(Api + "start", new { name, hasCycle = true });
        Assert.True(started.IsSuccessStatusCode, await started.Content.ReadAsStringAsync());
        var me = await device.GetFromJsonAsync<JsonElement>(Api + "me");
        return Id(me.GetProperty("profiles").EnumerateArray().Single(p => p.GetProperty("self").GetBoolean()));
    }

    private static async Task<long> ProfileAsync(HttpClient device, string kind, string name)
        => Id((await PostAsync(device, "profiles", kind == "pet" ? new { kind, name, species = "dog" } : (object)new { kind, name })).GetProperty("profile"));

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
