using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MatCloud.Contract;
using MatCloud.Contract.Drive;
using MatCloud.Core.Business;
using MatCloud.Core.Modules;
using MatCloud.Core.Web;
using Microsoft.AspNetCore.Mvc.Testing;

namespace MatCloud.Tests;

/// <summary>MatPixel (app <c>pixel</c>, contract 1.45.0): its editor settings and connections in the general sync, its pictures in the Drive of its account (a guest).</summary>
public sealed class MatPixelTests
{
    /// <summary>A PNG of one pixel.</summary>
    private static readonly byte[] Png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8DwHwAFBQIAX8jx0gAAAABJRU5ErkJggg==");

    [Fact]
    public void MatPixel_is_an_app_of_the_general_sync_with_a_brand_of_its_own()
    {
        Assert.Equal("pixel", CloudApps.Pixel);
        Assert.Equal("MatPixel", CloudApps.NameOf(CloudApps.Pixel));
        Assert.True(CloudModules.UsesGeneralSync(CloudApps.Pixel));
        Assert.False(CloudModules.HasModule(CloudApps.Pixel));
        var brand = AppBrands.Of(CloudApps.Pixel);
        Assert.Equal(("Mat", "Pixel", "matpixel"), (brand.Prefix, brand.Suffix, brand.DataApp));
        var web = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "MatCloud", "wwwroot");
        foreach (var image in new[] { brand.Logo, brand.Favicon, brand.Icon256!, brand.Icon512! })
        {
            Assert.True(File.Exists(Path.Combine(web, image.TrimStart('/'))), image);
        }

        // the coral carries dark text (white reaches 3.1:1 only)
        Assert.Contains("[data-app=\"matpixel\"] { --mat-app-accent: #ff5470; --mat-app-on-accent: #2b0710;", File.ReadAllText(Path.Combine(web, "css", "app.css")));
    }

    [Fact]
    public void The_host_lets_MatPixel_into_the_Drive_until_the_module_names_it_itself()
    {
        Assert.Equal([(CloudApps.Drive, CloudApps.Pixel)], CloudModules.Grants);
        Assert.False(CloudModules.Find(CloudApps.Drive)!.GuestApps.Contains(CloudApps.Pixel),
            "MatDrive.Module names pixel in its GuestApps now: remove CloudModules.Grant from Modules.cs, and this test.");
        Assert.True(CloudModules.IsGuest(CloudApps.Drive, CloudApps.Pixel));

        // nothing else opens by it
        Assert.All(CloudModules.All.Where(m => m.AppId != CloudApps.Drive), m => Assert.False(CloudModules.IsReadingGuest(m.AppId, CloudApps.Pixel), m.AppId));
        Assert.False(CloudModules.IsGuest(CloudApps.Drive, CloudApps.Talk));

        // a grant names an installed module and another app of the contract; a wrong one changes nothing
        Assert.Throws<InvalidOperationException>(() => CloudModules.Grant((CloudApps.Tunnel, CloudApps.Pixel)));
        Assert.Throws<InvalidOperationException>(() => CloudModules.Grant((CloudApps.Drive, "unknown")));
        Assert.Throws<InvalidOperationException>(() => CloudModules.Grant((CloudApps.Drive, CloudApps.Drive)));
        Assert.Equal([(CloudApps.Drive, CloudApps.Pixel)], CloudModules.Grants);
    }

    [DbFact]
    public async Task The_settings_of_the_editor_and_the_connections_are_the_same_on_every_device_of_the_account()
    {
        await using var test = await TestDatabase.CreateAsync();
        await test.AddUserAsync("anna", password: "anna-password");
        await test.AddUserAsync("ben", password: "ben-password");
        await using var app = TestApp.Create(test);
        var ct = CancellationToken.None;
        using var pc = await ClientAsync(app, CloudApps.Pixel, "ANNA-PC");
        using var mac = await ClientAsync(app, CloudApps.Pixel, "ANNA-MAC");
        using var other = await ClientAsync(app, CloudApps.Pixel, "BEN-PC", "ben", "ben-password");
        var now = DateTimeOffset.UtcNow;

        var pushed = await pc.PushAsync(new SyncPushRequest(
        [
            new SyncItemDto { Collection = "editor", Key = "settings", Data = """{"brush":24}""", UpdatedAt = now.AddMinutes(-2) },
            new SyncItemDto { Collection = "connections", Key = "nas", Data = """{"name":"NAS"}""", UpdatedAt = now.AddMinutes(-2) },
        ]), ct);
        Assert.All(pushed.Results, r => Assert.True(r.Applied));
        Assert.Equal(["connections/nas", "editor/settings"], (await mac.GetChangesAsync(0, 200, ct)).Items.Select(i => i.Collection + "/" + i.Key).Order());

        // the last one wins, an older change does not
        Assert.True(Assert.Single((await mac.PushAsync(Settings("""{"brush":60}""", now.AddMinutes(-1)), ct)).Results).Applied);
        Assert.False(Assert.Single((await pc.PushAsync(Settings("""{"brush":8}""", now.AddMinutes(-3)), ct)).Results).Applied);
        Assert.Equal("""{"brush":60}""", (await pc.GetChangesAsync(0, 200, ct)).Items.Single(i => i.Collection == "editor").Data);

        Assert.Empty((await other.GetChangesAsync(0, 200, ct)).Items);
        var (launcher, _) = await TestApp.DeviceAsync(app, CloudApps.Launcher, "ANNA-PC");
        Assert.Equal(HttpStatusCode.Forbidden, (await launcher.GetAsync(SyncContract.Changes + "?app=pixel")).StatusCode);
    }

    [DbFact]
    public async Task MatPixel_opens_and_saves_its_pictures_in_the_Drive_of_its_own_account()
    {
        await using var test = await TestDatabase.CreateAsync();
        await test.AddUserAsync("anna", password: "anna-password");
        await test.AddUserAsync("ben", password: "ben-password");
        var admin = await test.AddUserAsync("admin", admin: true);
        await using var app = TestApp.Create(test);
        var ct = CancellationToken.None;
        using var pixel = await ClientAsync(app, CloudApps.Pixel, "ANNA-PC");

        // a folder, a picture and a layered picture in it
        var folder = await pixel.CreateDriveFolderAsync(null, "Bilder", ct);
        var picture = await pixel.UploadDriveFileAsync(folder.Id, "Sommer.png", new MemoryStream(Png), DriveNameConflict.Fail, ct);
        await pixel.UploadDriveFileAsync(folder.Id, "Sommer.matpixel", new MemoryStream([1, 2, 3]), DriveNameConflict.Fail, ct);
        var listing = await pixel.ListDriveFolderAsync(folder.Id, ct);
        Assert.Equal(["Sommer.matpixel", "Sommer.png"], listing.Items.Select(i => i.Name).Order(StringComparer.Ordinal));
        var listed = listing.Items.Single(i => i.Name == "Sommer.png");
        Assert.Equal((picture.Id, "image/png", (long)Png.Length, "ANNA-PC", "/Bilder"), (listed.Id, listed.ContentType, listed.Size, listed.ModifiedBy, listed.Location));
        Assert.Equal("application/octet-stream", listing.Items.Single(i => i.Name == "Sommer.matpixel").ContentType);

        // open, save on the ETag it opened, refused when another app of the account saved in between
        var etag = await DownloadAsync(pixel, picture.Id, Png);
        using var drive = await ClientAsync(app, CloudApps.Drive, "ANNA-PC");
        var changed = await drive.SaveDriveFileAsync(picture.Id, new MemoryStream([.. Png, 0]), etag, ct);
        var conflict = await Assert.ThrowsAsync<DriveConflictException>(() => pixel.SaveDriveFileAsync(picture.Id, new MemoryStream(Png), etag, ct));
        Assert.Equal(changed.ETag, conflict.Current!.ETag);
        var saved = await pixel.SaveDriveFileAsync(picture.Id, new MemoryStream(Png), changed.ETag!, ct);
        Assert.Equal(3, saved.Version);
        Assert.Equal(CloudApps.Pixel, (await drive.ListDriveVersionsAsync(picture.Id, ct)).Versions.Single(v => v.IsCurrent).App);

        // only the Drive of its own account, and no sharing: that stays MatDrive's own
        using var stranger = await ClientAsync(app, CloudApps.Pixel, "BEN-PC", "ben", "ben-password");
        Assert.Equal(0, (await stranger.ListDriveFolderAsync(null, ct)).Total);
        Assert.Equal(HttpStatusCode.NotFound, (await Assert.ThrowsAsync<CloudException>(() => stranger.GetDriveItemAsync(picture.Id, ct))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Assert.ThrowsAsync<CloudException>(() => pixel.GetDriveSharesAsync(picture.Id, ct))).StatusCode);

        // an app without the grant stays out, reading and writing
        using var talk = await ClientAsync(app, CloudApps.Talk, "ANNA-PC");
        Assert.Equal(HttpStatusCode.Forbidden, (await Assert.ThrowsAsync<CloudException>(() => talk.ListDriveFolderAsync(null, ct))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await Assert.ThrowsAsync<CloudException>(() => talk.UploadDriveFileAsync(null, "x.png", new MemoryStream(Png), DriveNameConflict.Fail, ct))).StatusCode);

        // the switch of the Drive stops MatPixel there; its own sign-in goes on
        Assert.True((await AppService.SetEnabledAsync(test.NewContext(), new Actor(admin.Id, true), CloudApps.Drive, false)).Ok);
        Assert.Equal(HttpStatusCode.Forbidden, (await Assert.ThrowsAsync<CloudException>(() => pixel.ListDriveFolderAsync(null, ct))).StatusCode);
        Assert.Equal(CloudApps.Pixel, (await pixel.GetAccountAsync(ct)).App);
        Assert.True((await AppService.SetEnabledAsync(test.NewContext(), new Actor(admin.Id, true), CloudApps.Drive, true)).Ok);
    }

    private static SyncPushRequest Settings(string data, DateTimeOffset at)
        => new([new SyncItemDto { Collection = "editor", Key = "settings", Data = data, UpdatedAt = at }]);

    private static async Task<MatCloudClient> ClientAsync(WebApplicationFactory<Program> app, string appId, string device, string user = "anna", string password = "anna-password")
    {
        var (_, login) = await TestApp.DeviceAsync(app, appId, device, user, password);
        return new MatCloudClient(app.Server.BaseAddress.ToString(), login.Token, "MatPixel/0.1.0 (windows)", app.Server.CreateHandler());
    }

    private static async Task<string> DownloadAsync(MatCloudClient client, long id, byte[] expected)
    {
        using var target = new MemoryStream();
        var etag = await client.DownloadDriveFileAsync(id, target, CancellationToken.None);
        Assert.Equal(expected, target.ToArray());
        return etag;
    }
}
