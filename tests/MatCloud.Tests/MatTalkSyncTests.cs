using System.Net;
using System.Net.Http.Json;
using MatCloud.Contract;
using MatCloud.Core.Modules;
using MatCloud.Core.Web;

namespace MatCloud.Tests;

public sealed class MatTalkSyncTests
{
    [Fact]
    public void MatTalkIsADesktopAppOfTheGeneralSync()
    {
        Assert.Equal("talk", CloudApps.Talk);
        Assert.Equal("MatTalk", CloudApps.NameOf(CloudApps.Talk));
        Assert.True(CloudModules.UsesGeneralSync(CloudApps.Talk));
        var brand = AppBrands.Of(CloudApps.Talk);
        Assert.Equal(("Mat", "Talk", "mattalk"), (brand.Prefix, brand.Suffix, brand.DataApp));
        foreach (var image in new[] { brand.Logo, brand.Favicon, brand.Icon256!, brand.Icon512! })
        {
            Assert.True(File.Exists(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "MatCloud", "wwwroot", image.TrimStart('/'))), image);
        }
    }

    [DbFact]
    public async Task LauncherHandsOffToMatTalkAndOnlyThatAccountsMatTalkDevicesSeeTheProfiles()
    {
        await using var test = await TestDatabase.CreateAsync();
        var anna = await test.AddUserAsync("anna", password: "anna-password");
        await test.AddUserAsync("ben", password: "ben-password");
        await using var app = TestApp.Create(test);
        var (launcher, login) = await TestApp.DeviceAsync(app, CloudApps.Launcher, "PC");
        using var owner = new MatCloudClient("http://localhost", login.Token, "MatLauncher/1", app.Server.CreateHandler());
        var ct = CancellationToken.None;
        var start = await owner.HandOffAsync(new DeviceHandoffRequest(CloudApps.Talk, "1"), ct);
        var handoff = new DeviceHandoff("http://localhost", start.PollToken, "anna", DateTimeOffset.UtcNow.AddSeconds(start.ExpiresInSeconds));
        using var first = new MatCloudClient(handoff.ServerUrl, null, "MatTalk/1", app.Server.CreateHandler());
        var device = (await first.RedeemHandoffAsync(handoff, ct))!;
        Assert.Null(await first.RedeemHandoffAsync(handoff, ct));
        using var pc = new MatCloudClient(handoff.ServerUrl, device.Token, "MatTalk/1", app.Server.CreateHandler());
        Assert.Equal(CloudApps.Talk, device.Account.App);
        Assert.Equal(anna.Id, (await pc.GetAccountAsync(ct)).UserId);

        var (second, _) = await TestApp.DeviceAsync(app, CloudApps.Talk, "Laptop");
        var (other, _) = await TestApp.DeviceAsync(app, CloudApps.Talk, "PC", "ben", "ben-password");
        var item = new SyncItemDto
        {
            Collection = "voice-profiles", Key = Guid.NewGuid().ToString(), Data = "opaque", UpdatedAt = DateTimeOffset.UtcNow.AddMinutes(-1)
        };
        var pushed = Assert.Single((await pc.PushAsync(new SyncPushRequest([item]), ct)).Results);
        Assert.True(pushed.Applied);
        Assert.Equal(item.Data, Assert.Single((await second.GetFromJsonAsync<SyncChangeSet>(SyncContract.Changes, CloudContract.Json))!.Items).Data);
        Assert.Empty((await other.GetFromJsonAsync<SyncChangeSet>(SyncContract.Changes, CloudContract.Json))!.Items);
        Assert.Equal(HttpStatusCode.Forbidden, (await launcher.GetAsync(SyncContract.Changes + "?app=talk")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await second.GetAsync(SyncContract.Changes + "?app=launcher")).StatusCode);

        var deletion = item with { IsDeleted = true, Data = null, UpdatedAt = DateTimeOffset.UtcNow };
        var response = await second.PostAsJsonAsync(SyncContract.Push, new SyncPushRequest([deletion]), CloudContract.Json);
        response.EnsureSuccessStatusCode();
        var tombstone = Assert.Single((await pc.GetChangesAsync(pushed.Revision, 200, ct)).Items);
        Assert.True(tombstone.IsDeleted);
        Assert.Null(tombstone.Data);
        var stale = Assert.Single((await pc.PushAsync(new SyncPushRequest([item]), ct)).Results);
        Assert.False(stale.Applied);
        Assert.True(stale.Current!.IsDeleted);
    }
}
