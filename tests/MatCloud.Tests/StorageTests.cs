using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using MatCloud.Contract;
using MatCloud.Core.Business;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatCloud.Tests;

/// <summary>Plans: what is said and counted without a database.</summary>
public sealed class StorageUnitTests
{
    [Fact]
    public void TheSpaceIsSharedAndFullAtTheLimit()
    {
        var half = new AccountStorage(StorageService.Gigabyte / 2, StorageService.Gigabyte, 1, "Free");
        Assert.Equal(StorageService.Gigabyte / 2, half.FreeBytes);
        Assert.False(half.IsFull);
        Assert.Equal(0.5, half.Share);

        var full = half with { UsedBytes = StorageService.Gigabyte + 5 };
        Assert.Equal(0, full.FreeBytes);
        Assert.True(full.IsFull);
        Assert.Equal(1, full.Share);
        Assert.Contains("Tarif Free", StorageService.FullText(full));

        var unlimited = new AccountStorage(42, null, 2, "Unbegrenzt");
        Assert.Null(unlimited.FreeBytes);
        Assert.False(unlimited.IsFull);
    }

    [Theory]
    [InlineData(1073741824L, "1 GB")]
    [InlineData(536870912L, "512 MB")]
    [InlineData(1610612736L, "1,5 GB")]
    [InlineData(10L * 1073741824, "10 GB")]
    public void ASpaceReadsInGerman(long bytes, string text) => Assert.Equal(text, StorageService.QuotaText(bytes));

    [Fact]
    public void NoLimitReadsUnbegrenzt() => Assert.Equal("Unbegrenzt", StorageService.QuotaText(null));
}

/// <summary>Plans against PostgreSQL: the seed, the administration, and the space before an upload over the API and in the browser.</summary>
public sealed class StorageTests
{
    private static Actor Admin(Core.Data.User user) => new(user.Id, true);

    [DbFact]
    public async Task FreeIsTheDefaultOfEveryAccountAndOnlyAnAdministratorChangesPlans()
    {
        await using var test = await TestDatabase.CreateAsync();
        var admin = await test.AddUserAsync("admin", admin: true);
        var anna = await test.AddUserAsync("anna");
        var store = new BackupStore(TempFolders.Create("matcloud-plans-"));

        // the seed: Free with 1 GB is the default, Unbegrenzt has no limit
        var plans = await StorageService.PlansAsync(test.Db, Admin(admin));
        var free = Assert.Single(plans, p => p.IsDefault);
        Assert.Equal((StorageService.FreePlan, StorageService.Gigabyte), (free.Name, free.QuotaBytes));
        var unlimited = Assert.Single(plans, p => p.Name == StorageService.UnlimitedPlan);
        Assert.Null(unlimited.QuotaBytes);
        Assert.Equal(2, free.Accounts);

        var storage = await StorageService.OfAsync(test.NewContext(), store, anna.Id);
        Assert.Equal(("Free", StorageService.Gigabyte, 0L), (storage.PlanName, storage.QuotaBytes, storage.UsedBytes));

        // a person is no administrator
        await Assert.ThrowsAsync<NotAllowedException>(() => StorageService.PlansAsync(test.NewContext(), new Actor(anna.Id, false)));
        await Assert.ThrowsAsync<NotAllowedException>(() => StorageService.AssignAsync(test.NewContext(), new Actor(anna.Id, false), anna.Id, unlimited.Id));

        // a new plan, given to anna
        var plus = await StorageService.SavePlanAsync(test.NewContext(), Admin(admin), new PlanInput(null, "Plus", 50, false));
        Assert.True(plus.Ok);
        Assert.False((await StorageService.SavePlanAsync(test.NewContext(), Admin(admin), new PlanInput(null, "plus", 5, false))).Ok);
        Assert.Equal("QuotaGb", (await StorageService.SavePlanAsync(test.NewContext(), Admin(admin), new PlanInput(null, "Null", 0, false))).Field);
        Assert.True((await StorageService.AssignAsync(test.NewContext(), Admin(admin), anna.Id, plus.Value)).Ok);
        Assert.Equal(("Plus", 50 * StorageService.Gigabyte), ((await StorageService.OfAsync(test.NewContext(), store, anna.Id)) is var s ? (s.PlanName, s.QuotaBytes) : default));

        // the default moves; the default cannot be deleted
        Assert.True((await StorageService.SavePlanAsync(test.NewContext(), Admin(admin), new PlanInput(unlimited.Id, "Unbegrenzt", null, true))).Ok);
        plans = await StorageService.PlansAsync(test.NewContext(), Admin(admin));
        Assert.Equal("Unbegrenzt", Assert.Single(plans, p => p.IsDefault).Name);
        Assert.False((await StorageService.DeletePlanAsync(test.NewContext(), Admin(admin), unlimited.Id)).Ok);

        // a deleted plan leaves its accounts with the default
        Assert.True((await StorageService.DeletePlanAsync(test.NewContext(), Admin(admin), plus.Value)).Ok);
        Assert.Equal("Unbegrenzt", (await StorageService.OfAsync(test.NewContext(), store, anna.Id)).PlanName);
        Assert.Null(await StorageService.AssignedPlanAsync(test.NewContext(), Admin(admin), anna.Id));
    }

    [DbFact]
    public async Task AnUploadThatDoesNotFitIsRefusedWith507AndDeletingStillWorks()
    {
        await using var test = await TestDatabase.CreateAsync();
        var admin = await test.AddUserAsync("admin", admin: true);
        await test.AddUserAsync("anna", password: "anna-password");
        // a small default: 1 MB
        var free = (await StorageService.PlansAsync(test.Db, Admin(admin))).Single(p => p.IsDefault);
        Assert.True((await StorageService.SavePlanAsync(test.NewContext(), Admin(admin), new PlanInput(free.Id, "Free", 1m / 1024, true))).Ok);

        var data = TempFolders.Create("matcloud-plans-");
        await using var app = TestApp.Create(test, data).WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddSingleton(new BackupStore(data, null))));
        var (_, login) = await TestApp.DeviceAsync(app, CloudApps.Bill, "ANNA-PC");
        using var bill = new MatCloudClient(app.Server.BaseAddress.ToString(), login.Token, "MatBill/0.1.30 (windows)", app.Server.CreateHandler());

        // a backup that fits, then one that does not (the plan, not the backups' own limit)
        var first = await bill.UploadBackupAsync("a.zip", new MemoryStream(new byte[600 * 1024]), CancellationToken.None);
        var listed = await bill.ListBackupsAsync(CancellationToken.None);
        Assert.Equal(1024 * 1024, listed.QuotaBytes);
        var refused = await Assert.ThrowsAsync<CloudException>(() => bill.UploadBackupAsync("b.zip", new MemoryStream(new byte[600 * 1024]), CancellationToken.None, keep: 2));
        Assert.Equal((HttpStatusCode)507, refused.StatusCode);

        // the general sync (KommasKorrektus: the note app keeps none, its notes are MatNote's module): a large push does not fit, a delete always does
        var (sync, _) = await TestApp.DeviceAsync(app, CloudApps.Komma, "ANNA-PC");
        SyncItemDto Item(string key, string? text) => new() { Collection = "notes", Key = key, Data = text, UpdatedAt = DateTimeOffset.UtcNow.AddMinutes(-1), IsDeleted = text is null };
        var push = await sync.PostAsJsonAsync(SyncContract.Push, new SyncPushRequest([Item("gross", new string('x', 500 * 1024))]), CloudContract.Json);
        Assert.Equal((HttpStatusCode)507, push.StatusCode);
        var error = await push.Content.ReadFromJsonAsync<ApiError>(CloudContract.Json);
        Assert.Equal("quota", error!.Field);
        Assert.Contains("Tarif Free", error.Message);
        Assert.Equal(HttpStatusCode.OK, (await sync.PostAsJsonAsync(SyncContract.Push, new SyncPushRequest([Item("klein", "eine Zeile")]), CloudContract.Json)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await sync.PostAsJsonAsync(SyncContract.Push, new SyncPushRequest([Item("klein", null)]), CloudContract.Json)).StatusCode);

        // an upload in the browser under /live: 507 as JSON before any module sees it
        var browser = await BrowserAsync(app, "anna", "anna-password");
        var live = await browser.PostAsync("/live/drive/upload", new ByteArrayContent(new byte[600 * 1024]));
        Assert.Equal((HttpStatusCode)507, live.StatusCode);
        Assert.Equal("quota", (await live.Content.ReadFromJsonAsync<ApiError>(CloudContract.Json))!.Field);

        // the person sees the space of the plan
        Assert.Contains("Tarif Free", await browser.GetStringAsync("/Storage"));

        // deleting makes room again
        await bill.DeleteBackupAsync(first.Id, CancellationToken.None);
        await bill.UploadBackupAsync("b.zip", new MemoryStream(new byte[600 * 1024]), CancellationToken.None);

        // an administrator gives anna Unbegrenzt: everything fits
        var anna = await test.NewContext().Users.SingleAsync(u => u.UserName == "anna");
        var unlimited = (await StorageService.PlansAsync(test.NewContext(), Admin(admin))).Single(p => p.QuotaBytes is null);
        Assert.True((await StorageService.AssignAsync(test.NewContext(), Admin(admin), anna.Id, unlimited.Id)).Ok);
        await bill.UploadBackupAsync("c.zip", new MemoryStream(new byte[600 * 1024]), CancellationToken.None, keep: 3);
    }

    [DbFact]
    public async Task TheAdministrationShowsAndChangesThePlans()
    {
        await using var test = await TestDatabase.CreateAsync();
        await test.AddUserAsync("admin", admin: true, password: "admin-password");
        var anna = await test.AddUserAsync("anna");
        await using var app = TestApp.Create(test);
        var browser = await BrowserAsync(app, "admin", "admin-password");

        var plans = await browser.GetStringAsync("/Admin/Plans");
        Assert.Contains("Free", plans);
        Assert.Contains("Unbegrenzt", plans);

        // a new plan with 0,5 GB (German comma)
        var form = await browser.GetStringAsync("/Admin/Plans/Edit");
        var created = await browser.PostAsync("/Admin/Plans/Edit", new FormUrlEncodedContent([new("Name", "Halb"), new("QuotaGb", "0,5"), new("__RequestVerificationToken", Token(form))]));
        Assert.Equal(HttpStatusCode.Redirect, created.StatusCode);
        var halb = (await StorageService.PlansAsync(test.NewContext(), new Actor(1, true))).Single(p => p.Name == "Halb");
        Assert.Equal(StorageService.Gigabyte / 2, halb.QuotaBytes);

        // the account page offers the plans; saving gives anna the plan
        var edit = WebUtility.HtmlDecode(await browser.GetStringAsync($"/Admin/Users/Edit?id={anna.Id}"));
        Assert.Contains("Halb · 512 MB", edit);
        var saved = await browser.PostAsync($"/Admin/Users/Edit?id={anna.Id}", new FormUrlEncodedContent([
            new("UserName", "anna"), new("DisplayName", "Anna"), new("Role", "user"), new("IsActive", "true"), new("Password", ""), new("MailAllowed", "true"),
            new("PlanId", halb.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)), new("__RequestVerificationToken", Token(edit))]));
        Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        Assert.Equal(halb.Id, await StorageService.AssignedPlanAsync(test.NewContext(), new Actor(1, true), anna.Id));
        Assert.Contains("Halb", await browser.GetStringAsync("/Admin/Users"));

        // a person does not reach the plans
        var annaBrowser = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.NotEqual(HttpStatusCode.OK, (await annaBrowser.GetAsync("/Admin/Plans")).StatusCode);
    }

    private static string Token(string page) => Regex.Match(page, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;

    private static async Task<HttpClient> BrowserAsync(WebApplicationFactory<Program> app, string userName, string password)
    {
        var client = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });
        var login = await client.GetStringAsync("/Account/Login");
        var answer = await client.PostAsync("/Account/Login", new FormUrlEncodedContent([new("UserName", userName), new("Password", password), new("__RequestVerificationToken", Token(login))]));
        Assert.Equal(HttpStatusCode.Redirect, answer.StatusCode);
        return client;
    }
}
