using System.Net;
using System.Text.RegularExpressions;
using MatCloud.Apps.Drive.Business;
using MatCloud.Contract;
using MatCloud.Contract.Drive;
using MatCloud.Core.Business;
using Microsoft.AspNetCore.Mvc.Testing;

namespace MatCloud.Tests;

/// <summary>
/// The Drive is MatDrive's module now (packages MatDrive.Web + MatDrive.CloudModule, MatDriveModuleVersion; MatDrive docs/CLOUD-MODULE.md): an installation
/// of before – files of MatCloud's old Drive (the retired MatCloud.Apps.Drive) in its tables and its blobs – moves into MatDrive at the first start, and an
/// office app sees no difference: the same ids, the same ETags, the same bytes, and it saves on the ETag it kept. The pages are MatDrive's in MatCloud's
/// shell, the old addresses lead there. (The contract itself: DriveApiTests, unchanged.)
/// </summary>
public sealed class DriveModuleTests
{
    [DbFact]
    public async Task An_installation_of_before_moves_into_MatDrive_and_the_apps_see_no_difference()
    {
        await using var test = await TestDatabase.CreateAsync();
        var anna = await test.AddUserAsync("anna", password: "anna-password");
        var data = Directory.CreateTempSubdirectory("matcloud-drive-move-").FullName;

        // the old Drive, as MatCloud.Apps.Drive wrote it: a folder, a document with two versions (one from ThixWrite on ANNA-PC), a star, a file in the trash
        var store = new DriveStore(Path.Combine(data, "drive"));
        var web = new Actor(anna.Id, false);
        var pc = new Actor(anna.Id, false, 1, "ANNA-PC", CloudApps.Write) { GuestOf = [CloudApps.Drive] };
        var folder = (await DriveItems.CreateFolderAsync(test.NewContext(), web, null, "Briefe")).Value!;
        var letter = (await DriveFiles.CreateAsync(test.NewContext(), store, web, folder.Id, "Brief.docx", DriveNameConflict.Fail, Bytes("Entwurf"), 7, long.MaxValue)).Value!;
        var saved = (await DriveFiles.SaveVersionAsync(test.NewContext(), store, pc, letter.Id, letter.ETag, Bytes("Endfassung"), 10, long.MaxValue)).Value!;
        await DriveItems.StarAsync(test.NewContext(), web, letter.Id, true);
        var old = (await DriveFiles.CreateAsync(test.NewContext(), store, web, null, "Alt.txt", DriveNameConflict.Fail, Bytes("alt"), 3, long.MaxValue)).Value!;
        await DriveItems.TrashAsync(test.NewContext(), web, old.Id);

        // the first start with MatDrive's module
        await using var app = TestApp.Create(test, data);
        var (client, login) = await TestApp.DeviceAsync(app, CloudApps.Write, "ANNA-PC");
        using var write = new MatCloudClient(app.Server.BaseAddress.ToString(), login.Token, "ThixWrite/1.0.0 (windows)", app.Server.CreateHandler());
        var ct = CancellationToken.None;

        var listing = await write.ListDriveFolderAsync(folder.Id, ct);
        var item = listing.Items.Single();
        Assert.Equal((letter.Id, saved.ETag, 2, "ANNA-PC", "/Briefe"), (item.Id, item.ETag, item.Version, item.ModifiedBy, item.Location));
        Assert.True(item.IsStarred);
        using (var bytes = new MemoryStream())
        {
            Assert.Equal(saved.ETag, await write.DownloadDriveFileAsync(letter.Id, bytes, ct));
            Assert.Equal("Endfassung", System.Text.Encoding.UTF8.GetString(bytes.ToArray()));
        }

        // the versions keep their ids and who saved them; the trash is still the trash
        var versions = await write.ListDriveVersionsAsync(letter.Id, ct);
        Assert.Equal([2, 1], versions.Versions.Select(v => v.Number));
        Assert.Equal(("ANNA-PC", CloudApps.Write), (versions.Versions[0].Source, versions.Versions[0].App));
        Assert.Equal(old.Id, (await write.GetDriveTrashAsync(ct)).Items.Single().Id);

        // ThixWrite saves on the ETag it kept from before the move
        var next = await write.SaveDriveFileAsync(letter.Id, Bytes("Nach dem Umzug"), saved.ETag!, ct);
        Assert.Equal(3, next.Version);
        var stale = await Assert.ThrowsAsync<DriveConflictException>(() => write.SaveDriveFileAsync(letter.Id, Bytes("alt"), saved.ETag!, ct));
        Assert.Equal(next.ETag, stale.Current!.ETag);

        // the bytes stay where they were (MatDrive linked them), and a second start moves nothing again
        Assert.True(store.Exists(saved.Sha256!));
        await using (var again = TestApp.Create(test, data))
        {
            var (_, second) = await TestApp.DeviceAsync(again, CloudApps.Drive, "ANNA-MAC");
            using var drive = new MatCloudClient(again.Server.BaseAddress.ToString(), second.Token, "ThixDrive/1.0.0 (windows)", again.Server.CreateHandler());
            Assert.Equal(3, (await drive.ListDriveVersionsAsync(letter.Id, ct)).Versions.Count);
        }

        // the pages: MatDrive's, behind MatCloud's sign-in, in its shell with ThixDrive's brand; the old addresses lead to them
        var anonymous = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.Contains("/Account/Login", (await anonymous.GetAsync("/Drive/drive")).Headers.Location?.OriginalString);
        Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync("/_content/MatDrive.Web/css/app.css")).StatusCode);
        var browser = await SignInAsync(app);
        Assert.Equal("/Drive/drive/item/" + letter.Id, (await browser.GetAsync("/Drive/Item?id=" + letter.Id)).Headers.Location?.OriginalString);
        Assert.Equal("/Drive/drive/folder/" + folder.Id, (await browser.GetAsync("/Drive?folder=" + folder.Id)).Headers.Location?.OriginalString);
        foreach (var path in new[] { "/Drive/drive", "/Drive/drive/folder/" + folder.Id, "/Drive/drive/item/" + letter.Id, "/Drive/drive/item/" + letter.Id + "/versions",
                     "/Drive/drive/recent", "/Drive/drive/trash", "/Drive/drives" })
        {
            var page = await browser.GetAsync(path);
            var html = await page.Content.ReadAsStringAsync();
            Assert.True(page.StatusCode == HttpStatusCode.OK, $"{path}: {(int)page.StatusCode} {html[..Math.Min(400, html.Length)]}");
            Assert.Contains("data-app=\"thixdrive\"", html);
            Assert.Contains("/_content/MatDrive.Web/css/app.css", html);
            Assert.Contains("data-matdrive-base=\"/Drive/\"", html);
        }

        Assert.Contains("Brief.docx", await browser.GetStringAsync("/Drive/drive/folder/" + folder.Id));
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync("/Drive/locations/1")).StatusCode);
    }

    private static MemoryStream Bytes(string text) => new(System.Text.Encoding.UTF8.GetBytes(text));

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
