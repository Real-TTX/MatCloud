using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using MatCloud.Contract;
using Microsoft.AspNetCore.Mvc.Testing;

namespace MatCloud.Tests;

/// <summary>
/// The module "tapsale": the package TapSale.CloudModule with TapSale.Web (TapSale's repository; its own tests are there) in the whole app – the till under /TapSale in
/// MatCloud's shell, its API for apps behind the device tokens of "tapsale" only, a sale list shared between two accounts, and MatCloud's worker that leaves the till's alone.
/// </summary>
public sealed class TapSaleModuleTests
{
    private static readonly string[] Pages = ["/TapSale/Sale", "/TapSale/Sale/Shift", "/TapSale/History", "/TapSale/Reports", "/TapSale/Lists", "/TapSale/Tse", "/TapSale/Help"];

    [DbFact]
    public async Task The_till_lives_under_TapSale_in_MatClouds_shell()
    {
        await using var test = await TestDatabase.CreateAsync();
        await test.AddUserAsync("anna", password: "anna-password");
        await using var app = TestApp.Create(test);

        var anonymous = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.Contains("/Account/Login", (await anonymous.GetAsync("/TapSale/Sale")).Headers.Location?.OriginalString);
        Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync("/TapSale/sw.js")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync("/_content/TapSale.Web/css/tapsale.css")).StatusCode);

        var browser = await SignInAsync(app);
        Assert.Equal("/TapSale/Sale", (await browser.GetAsync("/TapSale")).Headers.Location?.OriginalString);
        foreach (var path in Pages)
        {
            var page = await browser.GetAsync(path);
            Assert.True(page.StatusCode == HttpStatusCode.OK, $"{path}: {(int)page.StatusCode} {page.Headers.Location}");
            Assert.Contains("/_content/TapSale.Web/css/tapsale.css", await page.Content.ReadAsStringAsync());
        }
    }

    [DbFact]
    public async Task A_sale_list_is_shared_between_two_accounts()
    {
        await using var test = await TestDatabase.CreateAsync();
        await test.AddUserAsync("anna", password: "anna-password");
        await test.AddUserAsync("ben", password: "ben-password");
        await using var app = TestApp.Create(test);
        var anna = await DeviceAsync(app, CloudApps.TapSale, "anna");
        var ben = await DeviceAsync(app, CloudApps.TapSale, "ben");

        // the device of another app and a browser's cookie do not reach it
        Assert.Equal(HttpStatusCode.Forbidden, (await (await DeviceAsync(app, CloudApps.Komma, "anna")).GetAsync("/api/v1/tapsale/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.CreateClient().GetAsync("/api/v1/tapsale/me")).StatusCode);
        var me = await anna.GetFromJsonAsync<JsonElement>("/api/v1/tapsale/me");
        Assert.Equal("matcloud", me.GetProperty("server").GetString());
        Assert.Contains(me.GetProperty("features").EnumerateArray(), word => word.GetString() == "tse"); // its page is /TapSale/Tse

        var (list, product, version, sale) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        Assert.Equal(HttpStatusCode.Created, (await anna.PutAsJsonAsync($"/api/v1/tapsale/lists/{list}", new { name = "Sommerfest", currency = "CHF", receiptHeader = "Musikverein" })).StatusCode);
        Assert.True((await anna.PutAsJsonAsync($"/api/v1/tapsale/lists/{list}/products/{product}",
            new { id = product, versionId = version, name = "Cola", priceCents = 250, taxRate = 810, barcode = "4006381333931", kind = "product", color = "#167D6D", icon = "drink", sortOrder = 10, isActive = true })).IsSuccessStatusCode);

        // nobody else's before it is shared
        Assert.Empty(await ListsAsync(ben));
        Assert.Equal("list_unknown", (await SellAsync(ben, Guid.NewGuid(), list, product, version)).GetProperty("error").GetString());

        var shared = await anna.PostAsJsonAsync($"/api/v1/tapsale/lists/{list}/members", new { person = "ben", role = "seller" });
        Assert.True(shared.StatusCode == HttpStatusCode.Created, await shared.Content.ReadAsStringAsync());
        var his = Assert.Single(await ListsAsync(ben));
        Assert.Equal("seller", his.GetProperty("role").GetString());
        Assert.Equal("CHF", his.GetProperty("currency").GetString());
        Assert.Equal("Musikverein", his.GetProperty("receiptHeader").GetString());
        Assert.Equal("4006381333931", Assert.Single(his.GetProperty("products").EnumerateArray()).GetProperty("barcode").GetString());

        // he sells, she sees it; a seller does not change the prices
        Assert.Equal("accepted", (await SellAsync(ben, sale, list, product, version)).GetProperty("state").GetString());
        Assert.Equal("duplicate", (await SellAsync(ben, sale, list, product, version)).GetProperty("state").GetString());
        var feed = await anna.GetFromJsonAsync<JsonElement>($"/api/v1/tapsale/lists/{list}/feed?after=0");
        var seen = Assert.Single(feed.GetProperty("sales").EnumerateArray());
        Assert.Equal(500, seen.GetProperty("totalCents").GetInt64());
        Assert.Equal(810, seen.GetProperty("lines")[0].GetProperty("taxRate").GetInt32());
        Assert.Equal(sale, seen.GetProperty("id").GetGuid());
        Assert.Equal(HttpStatusCode.Forbidden, (await ben.PutAsJsonAsync($"/api/v1/tapsale/lists/{list}", new { name = "Bens Fest" })).StatusCode);

        // taken back: it is gone for him at once
        var members = await anna.GetFromJsonAsync<JsonElement>($"/api/v1/tapsale/lists/{list}/members");
        var ben2 = members.EnumerateArray().Single(m => m.GetProperty("role").GetString() == "seller").GetProperty("id").GetString();
        Assert.Equal(HttpStatusCode.NoContent, (await anna.DeleteAsync($"/api/v1/tapsale/lists/{list}/members/{ben2}")).StatusCode);
        Assert.Empty(await ListsAsync(ben));
        Assert.Equal(HttpStatusCode.NotFound, (await ben.GetAsync($"/api/v1/tapsale/lists/{list}/feed?after=0")).StatusCode);
    }

    [Fact]
    public void MatClouds_worker_leaves_the_caches_of_a_module_alone_until_the_sign_out()
    {
        var root = Path.Combine(Repository(), "src", "MatCloud", "wwwroot");
        var worker = File.ReadAllText(Path.Combine(root, "sw.js"));
        Assert.Contains("keys.filter(k => k.startsWith('matcloud-') && k !== VERSION)", worker, StringComparison.Ordinal);   // activate: only its own older shell
        Assert.Contains("keys.filter(k => !k.startsWith('matcloud-'))", worker, StringComparison.Ordinal);                  // sign-out: everything of the person
        Assert.Contains("key.indexOf('matcloud-') !== 0", File.ReadAllText(Path.Combine(root, "js", "pwa.js")), StringComparison.Ordinal);
    }

    private static string Repository()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "MatCloud.slnx")))
        {
            folder = folder.Parent;
        }

        return folder?.FullName ?? throw new DirectoryNotFoundException("MatCloud.slnx");
    }

    private static async Task<JsonElement> SellAsync(HttpClient device, Guid id, Guid list, Guid product, Guid version)
    {
        var answer = await device.PostAsJsonAsync("/api/v1/tapsale/sales", new
        {
            sales = new[] { new { id, listId = list, soldAt = DateTimeOffset.UtcNow.AddMinutes(-1), totalCents = 500, tenderedCents = 1000, lines = new[] { new { productId = product, versionId = version, quantity = 2 } } } },
        });
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        return Assert.Single((await answer.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("results").EnumerateArray());
    }

    private static async Task<List<JsonElement>> ListsAsync(HttpClient device)
        => [.. (await device.GetFromJsonAsync<JsonElement>("/api/v1/tapsale/lists")).GetProperty("lists").EnumerateArray()];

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
