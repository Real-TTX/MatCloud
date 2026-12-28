using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using MatCloud.Contract;
using MatCloud.Core.Business;
using MatCloud.Core.Modules;
using MatCloud.Pages;
using Microsoft.AspNetCore.Mvc.Testing;

namespace MatCloud.Tests;

/// <summary>The overview (/) and Speicher (/Storage): only the person's own data, the apps with data, the computers, the bar of what is kept.</summary>
public sealed class HomeTests
{
    private static AppView View(string id, bool module = false) => new(id, CloudApps.NameOf(id), string.Empty, true, module, "refresh", module ? "/" + id : null);

    private static MyAppView Mine(string id, long items, long bytes, int devices = 1, DateTime? last = null)
        => new(View(id), devices, new AppUsage(items, bytes, last ?? (items > 0 ? DateTime.UtcNow : null)));

    private static SyncItemDto Item(string key, string data) => new() { Collection = "settings", Key = key, Data = data, UpdatedAt = DateTimeOffset.UtcNow.AddMinutes(-1) };

    [Fact]
    public void Only_apps_with_data_of_their_own_count_the_largest_first()
    {
        var data = AppService.MyDataOf(
            [Mine(CloudApps.Write, 3, 300), Mine(CloudApps.Photo, 0, 0, devices: 2), Mine(CloudApps.Note, 10, 9_000), Mine(CloudApps.Bar, 2, 300), Mine(CloudApps.Gate, 1, 0)],
            computers: 2);

        Assert.Equal([CloudApps.Note, CloudApps.Write, CloudApps.Bar, CloudApps.Gate], data.Apps.Select(a => a.App.Id));
        Assert.Equal(16, data.Items);
        Assert.Equal(9_600, data.Bytes);
        Assert.Equal(2, data.Devices);
        Assert.Equal(0.9375, data.ShareOf(data.Apps[0]));
        Assert.Equal(0, AppService.MyDataOf([Mine(CloudApps.Photo, 0, 0)], 1).ShareOf(Mine(CloudApps.Photo, 0, 0)));
    }

    [Fact]
    public void The_bar_shows_the_five_largest_apps_and_the_rest_together_and_a_small_part_stays_visible()
    {
        var apps = new[] { 1_000_000L, 50_000, 40_000, 10, 9, 8, 7 }.Select((bytes, i) => Mine(CloudApps.All[i].Id, 1, bytes)).ToList();
        var data = AppService.MyDataOf(apps, 1);

        var segments = HomeUi.UsageSegments(data);

        Assert.Equal(6, segments.Count);
        Assert.Null(segments[^1].App);
        Assert.Equal("Andere", segments[^1].Name);
        Assert.Equal(15, segments[^1].Bytes);
        Assert.All(segments, s => Assert.True(s.Width >= 1.2 - 1e-9, s.Name));
        Assert.Equal(100, segments.Sum(s => s.Width), 6);
        Assert.Equal(0, segments[0].Start);
        for (var i = 1; i < segments.Count; i++)
        {
            Assert.Equal(segments[i - 1].Start + segments[i - 1].Width, segments[i].Start, 6);
        }

        Assert.Empty(HomeUi.UsageSegments(AppService.MyDataOf([Mine(CloudApps.Gate, 1, 0)], 1)));
        Assert.Equal("0%", HomeUi.Percent(0));
        Assert.Equal("1.2%", HomeUi.Percent(0.0001));
        Assert.Equal("42.5%", HomeUi.Percent(0.425));
        Assert.Equal("100%", HomeUi.Percent(1));
    }

    [Theory]
    [InlineData("Alex Beispiel", "Alex")]
    [InlineData("admin@example.com", "Admin")]
    [InlineData("anna", "anna")]
    [InlineData("", "")]
    public void The_greeting_takes_the_first_name(string displayName, string expected) => Assert.Equal(expected, IndexModel.FirstNameOf(displayName));

    [DbFact]
    public async Task A_person_sees_only_their_own_data_an_administrator_too_and_the_apps_of_one_computer_are_one_device()
    {
        await using var test = await TestDatabase.CreateAsync();
        var anna = await test.AddUserAsync("anna", password: "anna-password");
        await test.AddUserAsync("bob", password: "bob-password");
        var admin = await test.AddUserAsync("admin", admin: true, password: "admin-password");
        await using var app = TestApp.Create(test);

        // anna: ThixWrite with data and MatPhoto without on one PC, ThixWrite on a Mac; bob: ThixBar with data
        var (write, _) = await TestApp.DeviceAsync(app, CloudApps.Write, "ANNA-PC");
        Assert.Equal(HttpStatusCode.OK, (await write.PostAsJsonAsync(SyncContract.Push, new SyncPushRequest([Item("a", "{\"x\":1}"), Item("b", "{\"y\":2}")]), CloudContract.Json)).StatusCode);
        await TestApp.DeviceAsync(app, CloudApps.Photo, "anna-pc ");
        await TestApp.DeviceAsync(app, CloudApps.Write, "Anna-Mac");
        var (bar, _) = await TestApp.DeviceAsync(app, CloudApps.Bar, "BOB-PC", "bob", "bob-password");
        Assert.Equal(HttpStatusCode.OK, (await bar.PostAsJsonAsync(SyncContract.Push, new SyncPushRequest([Item("w", "{\"z\":3}")]), CloudContract.Json)).StatusCode);

        var mine = await AppService.MyDataAsync(test.NewContext(), new Actor(anna.Id, false));
        var only = Assert.Single(mine.Apps);
        Assert.Equal(CloudApps.Write, only.App.Id);
        Assert.Equal(2, only.Usage.Items);
        Assert.Equal(2, only.Devices);
        Assert.Equal(2, mine.Devices);

        var computers = await DeviceService.ComputersAsync(test.NewContext(), new Actor(anna.Id, false));
        Assert.Equal(2, computers.Count);
        Assert.Equal([CloudApps.Photo, CloudApps.Write], computers.Single(c => c.Name.StartsWith("ANNA-PC", StringComparison.OrdinalIgnoreCase)).Apps.Order());

        var administrator = await AppService.MyDataAsync(test.NewContext(), new Actor(admin.Id, true));
        Assert.Empty(administrator.Apps);
        Assert.Equal(0, administrator.Devices);
    }

    [DbFact]
    public async Task The_pages_show_the_tiles_and_only_the_apps_with_data_of_the_person()
    {
        await using var test = await TestDatabase.CreateAsync();
        await test.AddUserAsync("anna", password: "anna-password");
        await test.AddUserAsync("bob", password: "bob-password");
        await using var app = TestApp.Create(test);
        var browser = await SignInAsync(app);

        // nothing yet: the overview invites to connect a device, Speicher says so
        var empty = await browser.GetStringAsync("/");
        Assert.Contains("Hallo anna", empty);
        Assert.Contains("Verbinde eine Thix-App", empty);
        Assert.Contains("Noch keine Daten", await browser.GetStringAsync("/Storage"));

        var (write, _) = await TestApp.DeviceAsync(app, CloudApps.Write, "ANNA-PC");
        await write.PostAsJsonAsync(SyncContract.Push, new SyncPushRequest([Item("a", "{\"x\":1}")]), CloudContract.Json);
        await TestApp.DeviceAsync(app, CloudApps.Photo, "ANNA-PC");
        var (bar, _) = await TestApp.DeviceAsync(app, CloudApps.Bar, "BOB-PC", "bob", "bob-password");
        await bar.PostAsJsonAsync(SyncContract.Push, new SyncPushRequest([Item("w", "{\"z\":3}")]), CloudContract.Json);

        var apps = await browser.GetStringAsync("/Storage");
        Assert.Contains("/Apps/Detail?id=write", apps);
        Assert.DoesNotContain("/Apps/Detail?id=photo", apps); // a device, but no data
        Assert.DoesNotContain("/Apps/Detail?id=bar", apps);   // bob's data
        Assert.DoesNotContain("/Apps/Detail?id=note", apps);  // an app with pages, but no data
        Assert.DoesNotContain("style=", apps);                // the CSP allows no inline styles

        var home = await browser.GetStringAsync("/");
        Assert.Contains("1 Gerät hält deine Daten gleich", WebUtility.HtmlDecode(home));
        foreach (var module in CloudModules.All)
        {
            Assert.DoesNotContain($"href=\"{module.Home}\"", home); // no tile and no menu for an app without data
        }

        Assert.Contains("Weitere Apps mit deinen Daten", home);
        Assert.Contains("/Apps/Detail?id=write", home);
        Assert.DoesNotContain("/Apps/Detail?id=bar", home);
        Assert.DoesNotContain("style=", home);
        Assert.Single(Regex.Matches(home, "<h1"));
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
