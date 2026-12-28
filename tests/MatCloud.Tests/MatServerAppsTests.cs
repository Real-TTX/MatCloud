using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using MatCloud.Contract;
using MatCloud.Core.Business;

namespace MatCloud.Tests;

/// <summary>
/// Contract 1.30.0: MatBill and MatPaper as web apps on a server (MatPlatform's MatCloudConnection, MatDesign docs/CLOUD.md section 4) have ids of their own, so their
/// backups and mails never mix with those of the desktop apps, and their devices are shown as servers. Contract 1.42.0: MatBiz the same way.
/// </summary>
public sealed class MatServerAppsTests
{
    [Theory]
    [InlineData("matbill", "MatBill (Server)")]
    [InlineData("matpaper", "MatPaper (Server)")]
    [InlineData("matbiz", "MatBiz (Server)")]
    [InlineData("matnote", "MatNote (Server)")]
    [InlineData("matdrive", "MatDrive (Server)")]
    [InlineData("matfile", "MatFile (Server)")]
    public void The_web_apps_have_ids_of_their_own(string id, string name)
    {
        Assert.True(CloudApps.IsKnown(id));
        Assert.Equal(name, CloudApps.NameOf(id));
        Assert.NotEqual(CloudApps.Bill, CloudApps.MatBillServer);
        Assert.NotEqual(CloudApps.Paper, CloudApps.MatPaperServer);
        Assert.NotEqual(CloudApps.Biz, CloudApps.MatBizServer);
        Assert.NotEqual(CloudApps.Note, CloudApps.MatNoteServer);
    }

    [Fact]
    public void Every_id_and_name_is_there_once()
    {
        Assert.Equal(CloudApps.All.Count, CloudApps.All.Select(a => a.Id).Distinct().Count());
        Assert.Equal(CloudApps.All.Count, CloudApps.All.Select(a => a.Name).Distinct().Count());
    }

    [Fact]
    public void A_server_is_shown_as_one()
    {
        Assert.Equal("Server", DeviceService.PlatformName("server"));
        Assert.Equal("server", DeviceService.PlatformIcon("server"));
    }

    /// <summary>MatBiz: its desktop app signs in as <c>biz</c>, the web app on a server as <c>matbiz</c>; an id the contract does not name is refused.</summary>
    [DbFact]
    public async Task A_device_of_biz_signs_in_and_one_of_matbiz_is_a_server()
    {
        Assert.True(CloudApps.IsKnown("biz"));
        Assert.Equal("MatBiz", CloudApps.NameOf("biz"));

        await using var test = await TestDatabase.CreateAsync();
        var anna = await test.AddUserAsync("anna", password: "anna-password");
        await using var app = TestApp.Create(test);
        using var client = app.CreateClient();

        async Task<HttpResponseMessage> SignInAsync(string id, string device, string platform)
            => await client.PostAsJsonAsync(CloudContract.DeviceLogin, new DeviceLoginRequest("anna", "anna-password", device, platform, "1.0.0", id), CloudContract.Json);

        // the desktop app: its token reads the account as a device of biz
        var desktop = await SignInAsync("biz", "ANNA-PC", "windows");
        Assert.Equal(HttpStatusCode.OK, desktop.StatusCode);
        var login = (await desktop.Content.ReadFromJsonAsync<DeviceLoginResponse>(CloudContract.Json))!;
        using var request = new HttpRequestMessage(HttpMethod.Get, CloudContract.Account);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", login.Token);
        var account = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, account.StatusCode);
        Assert.Equal("biz", (await account.Content.ReadFromJsonAsync<AccountInfo>(CloudContract.Json))!.App);

        // the web app of the company: a server in the list of devices, beside the desktop app
        Assert.Equal(HttpStatusCode.OK, (await SignInAsync("matbiz", "MatBiz", "server")).StatusCode);
        var (devices, total) = await DeviceService.ListAsync(test.NewContext(), new Actor(anna.Id, false), null, null, "app", false);
        Assert.Equal(2, total);
        Assert.Equal([("biz", "MatBiz", "Windows"), ("matbiz", "MatBiz (Server)", "Server")], devices.Select(d => (d.App, d.AppName, DeviceService.PlatformName(d.Platform))));

        // an id nobody registered
        var unknown = await SignInAsync("erp", "ANNA-PC", "windows");
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
        Assert.Equal("app", (await unknown.Content.ReadFromJsonAsync<ApiError>(CloudContract.Json))!.Field);
    }
}
