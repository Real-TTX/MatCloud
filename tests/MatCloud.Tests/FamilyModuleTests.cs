using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using MatCloud.Contract;
using Microsoft.AspNetCore.Mvc.Testing;

namespace MatCloud.Tests;

/// <summary>
/// The module "family": the package MatFamily.CloudModule with MatFamily.Web (MatFamily's repository; its own tests are there) in the whole app – the pages under /Family in
/// MatCloud's shell, its API for apps behind the device tokens of "family" only, a circle shared by invitation between two accounts, its usage and the end of an account.
/// </summary>
public sealed class FamilyModuleTests
{
    private const string Api = "/api/v1/family/";

    [DbFact]
    public async Task MatFamily_lives_under_Family_in_MatClouds_shell()
    {
        await using var test = await TestDatabase.CreateAsync();
        await test.AddUserAsync("anna", password: "anna-password");
        await using var app = TestApp.Create(test);

        var anonymous = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.Contains("/Account/Login", (await anonymous.GetAsync("/Family/Home")).Headers.Location?.OriginalString);
        Assert.Contains("/Account/Login", (await anonymous.GetAsync("/Family/Join/" + Guid.NewGuid())).Headers.Location?.OriginalString);
        Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync("/Family/sw.js")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync("/_content/MatFamily.Web/css/app.css")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync($"/api/v1/family/calendar/{Guid.NewGuid()}.ics")).StatusCode);

        var browser = await SignInAsync(app);
        Assert.Equal("/Family/Home", (await browser.GetAsync("/Family")).Headers.Location?.OriginalString);
        Assert.Equal("/Family/Circle/New", (await browser.GetAsync("/Family/Home")).Headers.Location?.OriginalString);
        var device = await DeviceAsync(app, CloudApps.Family, "anna");
        await CircleAsync(device, "Familie Berg");

        foreach (var path in new[] { "Home", "Calendar", "Calendar/Edit", "Lists", "Lists/Edit", "Meals", "Meals/Edit", "Recipes", "Recipes/Edit", "Board", "Board/New", "Circle", "Circle/Edit", "Circle/Member", "Circle/Invite", "Account/Notifications", "Account/Feed", "Data" })
        {
            var page = await browser.GetAsync("/Family/" + path);
            Assert.True(page.StatusCode == HttpStatusCode.OK, $"{path}: {(int)page.StatusCode} {page.Headers.Location}");
            var html = await page.Content.ReadAsStringAsync();
            Assert.Contains("/_content/MatFamily.Web/css/app.css", html);
            Assert.Contains("data-app=\"matfamily\"", html);
            Assert.Contains("data-matfamily-worker=\"/Family/sw.js\"", html);
        }

        // the pages of the other products at a similar name are still their own
        Assert.DoesNotContain("data-matfamily-worker", await browser.GetStringAsync("/Calendar"));
        Assert.DoesNotContain("data-matfamily-worker", await browser.GetStringAsync("/Do/Account/Notifications"));
        Assert.Contains("MatFamily", await browser.GetStringAsync("/Apps/All"));
    }

    [DbFact]
    public async Task A_circle_is_shared_by_invitation_and_goes_with_its_accounts()
    {
        await using var test = await TestDatabase.CreateAsync();
        await test.AddUserAsync("anna", password: "anna-password");
        await test.AddUserAsync("ben", password: "ben-password");
        await using var app = TestApp.Create(test);
        var anna = await DeviceAsync(app, CloudApps.Family, "anna");
        var ben = await DeviceAsync(app, CloudApps.Family, "ben");

        // the device of another app and a browser without a device do not reach it
        Assert.Equal(HttpStatusCode.Forbidden, (await (await DeviceAsync(app, CloudApps.Komma, "anna")).GetAsync(Api + "me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.CreateClient().GetAsync(Api + "me")).StatusCode);

        // an address the API does not have is told as its description says, not as a page of MatCloud
        var unknown = await anna.GetAsync(Api + "nothing");
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal("not_found", (await unknown.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());

        var circle = await CircleAsync(anna, "Familie Berg");
        Assert.True((await anna.PostAsJsonAsync($"{Api}{circle}/posts", new { text = "Hallo Familie" })).IsSuccessStatusCode);

        // nobody else's before the invitation
        Assert.Empty((await ben.GetFromJsonAsync<JsonElement>(Api + "me")).GetProperty("circles").EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, (await ben.GetAsync($"{Api}{circle}/posts")).StatusCode);

        var invite = await anna.PostAsJsonAsync($"{Api}{circle}/invites", new { role = "adult" });
        var token = Regex.Match(await invite.Content.ReadAsStringAsync(), "[0-9a-f]{8}-[0-9a-f-]{27}").Value;
        Assert.True((await ben.PostAsJsonAsync($"{Api}invites/{token}/join", new { })).IsSuccessStatusCode);
        Assert.Contains("Hallo Familie", await ben.GetStringAsync($"{Api}{circle}/posts"));

        // the browser asks for a photo every time: signing out or leaving ends it there too
        using var picture = new ByteArrayContent(Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg=="));
        picture.Headers.ContentType = new("image/png");
        using var note = new MultipartFormDataContent { { new StringContent("Mit Foto"), "text" }, { picture, "photos", "foto.png" } };
        var posted = await (await anna.PostAsync($"{Api}{circle}/posts", note)).Content.ReadFromJsonAsync<JsonElement>();
        var photo = await ben.GetAsync($"{Api}photos/{posted.GetProperty("photos")[0].GetProperty("id").GetInt64()}");
        Assert.Equal((HttpStatusCode.OK, true, false), (photo.StatusCode, photo.Headers.CacheControl!.NoCache, photo.Headers.CacheControl.MaxAge.HasValue));
        Assert.NotNull(photo.Headers.ETag);

        // what Anna keeps is counted for her, and with "delete the data of this app" she leaves; Ben keeps the circle
        var browser = await SignInAsync(app);
        Assert.Contains("MatFamily", await browser.GetStringAsync("/Storage"));
        var detail = await browser.GetStringAsync("/Apps/Detail?id=family");
        var form = Regex.Match(detail, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;
        var deleted = await browser.PostAsync("/Apps/Detail?id=family&handler=Delete", new FormUrlEncodedContent([new("id", "family"), new("__RequestVerificationToken", form)]));
        Assert.Equal(HttpStatusCode.Redirect, deleted.StatusCode);
        var members = (await ben.GetFromJsonAsync<JsonElement>(Api + circle)).GetProperty("members").EnumerateArray().ToList();
        Assert.DoesNotContain(members, m => m.GetProperty("name").GetString() == "anna");
        Assert.Equal(HttpStatusCode.Unauthorized, (await anna.GetAsync(Api + circle)).StatusCode); // her devices of the app are signed out with it
    }

    private static async Task<string> CircleAsync(HttpClient device, string name)
    {
        var made = await device.PostAsJsonAsync(Api + "circles", new { name });
        Assert.True(made.StatusCode == HttpStatusCode.Created, await made.Content.ReadAsStringAsync());
        return "circles/" + (await made.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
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
