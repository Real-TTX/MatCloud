using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using MatCloud.Contract;
using MatCloud.Core.Business;
using MatCloud.Core.Modules;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace MatCloud.Tests;

/// <summary>Meine Apps: an app is the person's as soon as it keeps something of theirs; they hide it, or add an empty one on Alle Apps.</summary>
public sealed class AppChoiceTests
{
    private static MyAppView Mine(bool pages, long items, bool? choice)
        => new(new AppView("x", "X", string.Empty, true, pages, "refresh", pages ? "/X" : null), 0, new AppUsage(items, items, null), choice);

    [Theory]
    [InlineData(true, 0, null, false, false)]  // nothing there: not theirs
    [InlineData(true, 1, null, true, false)]   // data: theirs by itself
    [InlineData(true, 0, true, true, false)]   // added although empty
    [InlineData(true, 1, false, false, true)]  // hidden although it keeps something
    [InlineData(false, 1, null, true, false)]  // an app of the general sync with data
    [InlineData(false, 1, false, false, true)]
    [InlineData(false, 0, true, false, false)] // no pages and nothing kept: nothing to show
    [InlineData(false, 0, false, false, false)]
    public void The_choice_counts_else_the_data(bool pages, long items, bool? choice, bool mine, bool hidden)
    {
        var app = Mine(pages, items, choice);
        Assert.Equal(mine, app.IsMine);
        Assert.Equal(hidden, app.IsHidden);
    }

    [DbFact]
    public async Task Data_brings_an_app_into_the_menu_hiding_takes_it_out_and_adding_brings_it_back()
    {
        await using var test = await TestDatabase.CreateAsync();
        var anna = new Actor((await test.AddUserAsync("anna", password: "anna-password")).Id, false);
        var bob = new Actor((await test.AddUserAsync("bob", password: "bob-password")).Id, false);
        Assert.Empty(await AppChoices.MenuAsync(test.NewContext(), anna));

        await using var app = TestApp.Create(test);
        await PushListAsync(app);
        await AppService.MineAsync(test.NewContext(), anna); // the overview reads it afresh
        Assert.Equal([CloudApps.Do], await MenuAsync(test, anna));
        Assert.Empty(await MenuAsync(test, bob));

        Assert.True((await AppChoices.SetAsync(test.NewContext(), anna, CloudApps.Do, false)).Ok);
        Assert.Empty(await MenuAsync(test, anna));
        Assert.Equal([CloudApps.Do], await MenuAsync(test, anna, CloudApps.Do)); // the app that is open keeps its menu
        Assert.True((await AppService.MineAsync(test.NewContext(), anna, CloudApps.Do)).Value!.HasData);

        Assert.True((await AppChoices.SetAsync(test.NewContext(), anna, CloudApps.Do, true)).Ok);
        Assert.True((await AppChoices.SetAsync(test.NewContext(), anna, CloudApps.Clip, true)).Ok);
        Assert.Equal([CloudApps.Clip, CloudApps.Do], await MenuAsync(test, anna));
        Assert.Empty(await MenuAsync(test, bob));
        Assert.Equal(2, await test.NewContext().AppChoices.CountAsync());

        // nothing to choose: an unknown app, a device, an app that is switched off
        Assert.True((await AppChoices.SetAsync(test.NewContext(), anna, "nope", true)).NotFound);
        Assert.True((await AppChoices.SetAsync(test.NewContext(), new Actor(anna.UserId, false, 1, "PC", CloudApps.Do), CloudApps.Do, false)).NotFound);
        var admin = await test.AddUserAsync("admin", admin: true);
        await AppService.SetEnabledAsync(test.NewContext(), new Actor(admin.Id, true), CloudApps.Clip, false);
        Assert.Equal([CloudApps.Do], await MenuAsync(test, anna));
        Assert.True((await AppChoices.SetAsync(test.NewContext(), anna, CloudApps.Clip, true)).NotFound);

        // the account goes, and its choices with it
        Assert.True((await UserService.DeleteAsync(test.NewContext(), new Actor(admin.Id, true), anna.UserId)).Ok);
        Assert.Equal(0, await test.NewContext().AppChoices.CountAsync());
    }

    [DbFact]
    public async Task Deleting_its_data_takes_an_app_that_was_not_added_out_of_the_menu_at_once()
    {
        await using var test = await TestDatabase.CreateAsync();
        var anna = new Actor((await test.AddUserAsync("anna", password: "anna-password")).Id, false);
        await using var app = TestApp.Create(test);
        await PushListAsync(app);
        Assert.Equal([CloudApps.Do], await MenuAsync(test, anna));

        await AppService.DeleteMyDataAsync(test.NewContext(), anna, CloudApps.Do);

        Assert.Empty(await MenuAsync(test, anna));
    }

    [DbFact]
    public async Task The_first_file_opened_in_an_app_without_data_makes_it_one_of_theirs_but_not_against_their_choice()
    {
        await using var test = await TestDatabase.CreateAsync();
        var anna = new Actor((await test.AddUserAsync("anna")).Id, false);
        var bob = new Actor((await test.AddUserAsync("bob")).Id, false);
        Assert.True(CloudModules.IsEditorPage("/Office/Open")); // MatOffice keeps nothing itself

        await AppChoices.OpenedAsync(test.NewContext(), anna, CloudApps.Office);
        await AppChoices.OpenedAsync(test.NewContext(), anna, CloudApps.Office);
        await AppChoices.SetAsync(test.NewContext(), bob, CloudApps.Office, false);
        await AppChoices.OpenedAsync(test.NewContext(), bob, CloudApps.Office);

        Assert.Equal([CloudApps.Office], await MenuAsync(test, anna));
        Assert.Empty(await MenuAsync(test, bob));
    }

    [DbFact]
    public async Task Two_requests_at_once_leave_one_choice()
    {
        await using var test = await TestDatabase.CreateAsync();
        var anna = new Actor((await test.AddUserAsync("anna")).Id, false);

        var outcomes = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => AppChoices.SetAsync(test.NewContext(), anna, CloudApps.Clip, true)).ToList());

        Assert.All(outcomes, o => Assert.True(o.Ok));
        Assert.Equal(1, await test.NewContext().AppChoices.CountAsync());
    }

    [DbFact]
    public async Task The_pages_add_and_hide_an_app_for_the_switcher_and_the_overview()
    {
        await using var test = await TestDatabase.CreateAsync();
        await test.AddUserAsync("anna", password: "anna-password");
        await using var app = TestApp.Create(test);
        var browser = await SignInAsync(app);

        Assert.Contains("Noch keine Apps", await browser.GetStringAsync("/Apps"));
        Assert.Contains("href=\"/Apps/All\"", await browser.GetStringAsync("/"));
        var store = await browser.GetStringAsync("/Apps/All");
        foreach (var module in CloudModules.All)
        {
            Assert.Contains($"name=\"id\" value=\"{module.AppId}\"", store); // every app with pages can be added
        }

        Assert.DoesNotContain($"name=\"id\" value=\"{CloudApps.Write}\"", store); // an app for the devices comes by itself
        Assert.DoesNotContain("(Server)", store);
        Assert.DoesNotContain("style=", store);

        await PostAsync(browser, "/Apps/All", "Show", CloudApps.Clip, store);
        var home = await browser.GetStringAsync("/");
        Assert.Contains("<a class=\"mc-tile\" href=\"/Clip\"", home);
        Assert.Contains("data-nav-set=\"clip\"", home);
        Assert.DoesNotContain("data-nav-set=\"calendar\"", home);

        await PostAsync(browser, "/Apps", "Hide", CloudApps.Clip, await browser.GetStringAsync("/Apps"));
        home = await browser.GetStringAsync("/");
        Assert.DoesNotContain("href=\"/Clip\"", home);
        Assert.Contains("Ausgeblendet", await browser.GetStringAsync("/Apps"));
        Assert.Contains("data-nav-set=\"clip\"", await browser.GetStringAsync("/Clip")); // its pages still open
    }

    private static async Task<IEnumerable<string>> MenuAsync(TestDatabase test, Actor actor, string? open = null)
        => (await AppChoices.MenuAsync(test.NewContext(), actor, open)).Select(a => a.Id);

    /// <summary>The app "do" keeps something of anna's: one of her lists (all that the general sync of "do" takes, the tasks are MatDo's).</summary>
    private static async Task PushListAsync(WebApplicationFactory<Program> app)
    {
        var (device, _) = await TestApp.DeviceAsync(app, CloudApps.Do, "ANNA-PC");
        var item = new SyncItemDto { Collection = "libraries", Key = "l1", Data = "{\"name\":\"Haus\"}", UpdatedAt = DateTimeOffset.UtcNow.AddMinutes(-1) };
        Assert.Equal(HttpStatusCode.OK, (await device.PostAsJsonAsync(SyncContract.Push, new SyncPushRequest([item]), CloudContract.Json)).StatusCode);
    }

    private static string Token(string page) => Regex.Match(page, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;

    private static async Task PostAsync(HttpClient browser, string page, string handler, string id, string html)
    {
        var answer = await browser.PostAsync($"{page}?handler={handler}", new FormUrlEncodedContent([new("id", id), new("__RequestVerificationToken", Token(html))]));
        Assert.Equal(HttpStatusCode.Redirect, answer.StatusCode);
        Assert.Equal(page, answer.Headers.Location?.OriginalString);
    }

    private static async Task<HttpClient> SignInAsync(WebApplicationFactory<Program> app)
    {
        var client = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });
        var answer = await client.PostAsync("/Account/Login", new FormUrlEncodedContent(
            [new("UserName", "anna"), new("Password", "anna-password"), new("__RequestVerificationToken", Token(await client.GetStringAsync("/Account/Login")))]));
        Assert.Equal(HttpStatusCode.Redirect, answer.StatusCode);
        return client;
    }
}
