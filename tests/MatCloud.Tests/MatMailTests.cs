using System.Net;
using MatCloud.Contract;
using MatCloud.Core.Modules;
using MatCloud.Core.Web;
using Microsoft.AspNetCore.Mvc.Testing;

namespace MatCloud.Tests;

/// <summary>MatMail (app <c>matmail</c>, contract 1.50.0): accounts without passwords, signatures, templates and saved searches in the general sync. ThixMail (<c>mail</c>) is another app.</summary>
public sealed class MatMailTests
{
    [Fact]
    public void MatMail_is_an_app_of_the_general_sync_with_a_brand_of_its_own()
    {
        Assert.Equal("matmail", CloudApps.MatMail);
        Assert.Equal(("MatMail", "ThixMail"), (CloudApps.NameOf(CloudApps.MatMail), CloudApps.NameOf(CloudApps.Mail)));
        Assert.True(CloudModules.UsesGeneralSync(CloudApps.MatMail));
        Assert.False(CloudModules.HasModule(CloudApps.MatMail));
        Assert.DoesNotContain(CloudModules.All, module => CloudModules.IsReadingGuest(module.AppId, CloudApps.MatMail));
        var brand = AppBrands.Of(CloudApps.MatMail);
        Assert.Equal(("Mat", "Mail", "matmail"), (brand.Prefix, brand.Suffix, brand.DataApp));
        var web = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "MatCloud", "wwwroot");
        foreach (var image in new[] { brand.Logo, brand.Favicon, brand.Icon256!, brand.Icon512! })
        {
            Assert.True(File.Exists(Path.Combine(web, image.TrimStart('/'))), image);
        }

        Assert.Contains("[data-app=\"matmail\"] { --mat-app-accent: #475569; }", File.ReadAllText(Path.Combine(web, "css", "app.css")));
    }

    [DbFact]
    public async Task What_a_person_sets_up_is_on_every_device_of_the_account_and_ThixMail_sees_nothing_of_it()
    {
        await using var test = await TestDatabase.CreateAsync();
        await test.AddUserAsync("anna", password: "anna-password");
        await test.AddUserAsync("ben", password: "ben-password");
        await using var app = TestApp.Create(test);
        var ct = CancellationToken.None;
        using var pc = await ClientAsync(app, CloudApps.MatMail, "ANNA-PC");
        using var phone = await ClientAsync(app, CloudApps.MatMail, "ANNA-PHONE");
        using var thix = await ClientAsync(app, CloudApps.Mail, "ANNA-PC");
        using var other = await ClientAsync(app, CloudApps.MatMail, "BEN-PC", "ben", "ben-password");
        var now = DateTimeOffset.UtcNow;

        string[] collections = ["accounts", "signatures", "templates", "views"];
        var pushed = await pc.PushAsync(new SyncPushRequest([.. collections.Select(name => Item(name, """{"formatVersion":1,"name":"Privat"}""", now.AddMinutes(-2)))]), ct);
        Assert.All(pushed.Results, result => Assert.True(result.Applied));
        Assert.Equal(collections, (await phone.GetChangesAsync(0, 200, ct)).Items.Select(item => item.Collection).Order(StringComparer.Ordinal));

        // the last one wins, and a deletion travels
        Assert.True(Assert.Single((await phone.PushAsync(new SyncPushRequest([Item("accounts", """{"formatVersion":1,"name":"Zuhause"}""", now.AddMinutes(-1))]), ct)).Results).Applied);
        Assert.False(Assert.Single((await pc.PushAsync(new SyncPushRequest([Item("accounts", """{"formatVersion":1,"name":"Alt"}""", now.AddMinutes(-3))]), ct)).Results).Applied);
        Assert.Contains("Zuhause", (await pc.GetChangesAsync(0, 200, ct)).Items.Single(item => item.Collection == "accounts").Data);

        Assert.Empty((await other.GetChangesAsync(0, 200, ct)).Items);
        Assert.Empty((await thix.GetChangesAsync(0, 200, ct)).Items);
        var (launcher, _) = await TestApp.DeviceAsync(app, CloudApps.Launcher, "ANNA-PC");
        Assert.Equal(HttpStatusCode.Forbidden, (await launcher.GetAsync(SyncContract.Changes + "?app=matmail")).StatusCode);
    }

    private static SyncItemDto Item(string collection, string data, DateTimeOffset at) => new() { Collection = collection, Key = "9b1f", Data = data, UpdatedAt = at };

    private static async Task<MatCloudClient> ClientAsync(WebApplicationFactory<Program> app, string appId, string device, string user = "anna", string password = "anna-password")
    {
        var (_, login) = await TestApp.DeviceAsync(app, appId, device, user, password);
        return new MatCloudClient(app.Server.BaseAddress.ToString(), login.Token, "MatMail/0.1.0 (windows)", app.Server.CreateHandler());
    }
}
