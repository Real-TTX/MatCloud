using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using MatCloud.Contract;
using MatCloud.Contract.Backups;
using MatCloud.Core.Business;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace MatCloud.Tests;

/// <summary>Backups to MatCloud (contract 1.29.0): what is checked before anything is stored – without a database.</summary>
public sealed class BackupUnitTests
{
    [Theory]
    [InlineData("MatBill-Nordlicht-2026-12-12.zip", true)]
    [InlineData("Sicherung 12.12.2026 (ANNA-PC).zip.enc", true)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("..", false)]
    [InlineData("a/b.zip", false)]
    [InlineData("a\\b.zip", false)]
    [InlineData("C:x.zip", false)]
    [InlineData("zeile\nzwei.zip", false)]
    public void ABackupHasAPlainName(string name, bool valid) => Assert.Equal(valid, BackupService.NameProblem(name) is null);

    [Fact]
    public void TheRouteOfAnUploadCarriesTheNameTheKeepingAndTheEncryption()
    {
        Assert.Equal("/api/v1/backups/MatBill%202026.zip?keep=3&encrypted=true", BackupContract.Upload("MatBill 2026.zip", 3, encrypted: true));
        Assert.Equal("/api/v1/backups/a.zip?keep=10&encrypted=false", BackupContract.Upload("a.zip"));
    }
}

public sealed class BackupTests
{
    private static WebApplicationFactory<Program> App(TestDatabase test, string data, long? quota = null)
        => TestApp.Create(test, data).WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddSingleton(new BackupStore(data, quota))));

    private static MatCloudClient Client(WebApplicationFactory<Program> app, DeviceLoginResponse login, string userAgent = "MatBill/0.1.30 (windows)")
        => new(app.Server.BaseAddress.ToString(), login.Token, userAgent, app.Server.CreateHandler());

    private static byte[] Bytes(int size, int seed)
    {
        var bytes = new byte[size];
        new Random(seed).NextBytes(bytes);
        return bytes;
    }

    [DbFact]
    public async Task ADeviceBacksUpAndAnotherDeviceOfTheAppRestoresItTheRestSeeNothing()
    {
        await using var test = await TestDatabase.CreateAsync();
        await test.AddUserAsync("anna", password: "anna-password");
        await test.AddUserAsync("bert", password: "bert-password");
        var data = Directory.CreateTempSubdirectory("matcloud-backup-").FullName;
        await using var app = App(test, data);
        var (_, annaPc) = await TestApp.DeviceAsync(app, CloudApps.Bill, "ANNA-PC");
        var (_, annaMac) = await TestApp.DeviceAsync(app, CloudApps.Bill, "ANNA-MAC");
        var (_, annaPaper) = await TestApp.DeviceAsync(app, CloudApps.Paper, "ANNA-PC");
        var (_, bertPc) = await TestApp.DeviceAsync(app, CloudApps.Bill, "BERT-PC", "bert", "bert-password");
        using var pc = Client(app, annaPc);
        using var mac = Client(app, annaMac);
        using var paper = Client(app, annaPaper, "MatPaper/1.0.0 (windows)");
        using var bert = Client(app, bertPc);

        // larger than one buffer, not seekable on the way in: streamed
        var library = Bytes(3 * 1024 * 1024 + 17, 1);
        var sent = await pc.UploadBackupAsync("MatBill-Nordlicht-2026-12-12.zip", new MemoryStream(library), CancellationToken.None, encrypted: true);
        Assert.Equal(library.Length, sent.Size);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(library)), sent.Sha256);
        Assert.True(sent.Encrypted);
        Assert.True(sent.OwnDevice);
        Assert.Equal("ANNA-PC", sent.DeviceName);

        // the other computer of the account lists it and gets the same bytes back
        var listed = await mac.ListBackupsAsync(CancellationToken.None);
        var item = Assert.Single(listed.Items);
        Assert.Equal(sent.Id, item.Id);
        Assert.False(item.OwnDevice);
        Assert.Equal(library.Length, listed.UsedBytes);
        Assert.Equal(BackupContract.DefaultKeep, listed.Keep);
        using var restored = new MemoryStream();
        await mac.DownloadBackupAsync(item.Id, restored, CancellationToken.None);
        Assert.Equal(library, restored.ToArray());

        // another app of the account and another account see nothing and reach nothing
        Assert.Empty((await paper.ListBackupsAsync(CancellationToken.None)).Items);
        Assert.Empty((await bert.ListBackupsAsync(CancellationToken.None)).Items);
        var foreign = await Assert.ThrowsAsync<CloudException>(() => bert.DownloadBackupAsync(sent.Id, new MemoryStream(), CancellationToken.None));
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Assert.ThrowsAsync<CloudException>(() => paper.DeleteBackupAsync(sent.Id, CancellationToken.None))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Assert.ThrowsAsync<CloudException>(() => pc.DownloadBackupAsync("../../keys", new MemoryStream(), CancellationToken.None))).StatusCode);

        // a bad name is said at its field
        var bad = await Assert.ThrowsAsync<CloudException>(() => pc.UploadBackupAsync("a:b.zip", new MemoryStream([1]), CancellationToken.None));
        Assert.Equal((HttpStatusCode.BadRequest, "name"), (bad.StatusCode, bad.Field));

        // the browser of the account sees it and downloads it; bert's does not
        var browser = await BrowserAsync(app, "anna", "anna-password");
        var page = await browser.GetStringAsync("/Apps/Detail?id=bill");
        Assert.Contains("MatBill-Nordlicht-2026-12-12.zip", page);
        Assert.Contains("ANNA-PC", page);
        Assert.Equal(library, await browser.GetByteArrayAsync($"/Apps/Detail?id=bill&handler=Backup&backup={sent.Id}"));
        var bertBrowser = await BrowserAsync(app, "bert", "bert-password");
        Assert.DoesNotContain("MatBill-Nordlicht", await bertBrowser.GetStringAsync("/Apps/Detail?id=bill"));
        Assert.Equal(HttpStatusCode.NotFound, (await bertBrowser.GetAsync($"/Apps/Detail?id=bill&handler=Backup&backup={sent.Id}")).StatusCode);

        // deleted by a device
        await mac.DeleteBackupAsync(sent.Id, CancellationToken.None);
        Assert.Empty((await pc.ListBackupsAsync(CancellationToken.None)).Items);
    }

    [DbFact]
    public async Task TheLastOnesOfEachDeviceStayAndTheSpaceOfTheAccountIsKept()
    {
        await using var test = await TestDatabase.CreateAsync();
        var anna = await test.AddUserAsync("anna", password: "anna-password");
        var data = Directory.CreateTempSubdirectory("matcloud-backup-").FullName;
        await using var app = App(test, data, quota: 1000);
        var (_, annaPc) = await TestApp.DeviceAsync(app, CloudApps.Bill, "ANNA-PC");
        var (_, annaMac) = await TestApp.DeviceAsync(app, CloudApps.Bill, "ANNA-MAC");
        using var pc = Client(app, annaPc);
        using var mac = Client(app, annaMac);

        var macBackup = await mac.UploadBackupAsync("mac.zip", new MemoryStream(Bytes(100, 9)), CancellationToken.None);
        for (var i = 1; i <= 4; i++)
        {
            await pc.UploadBackupAsync($"pc-{i}.zip", new MemoryStream(Bytes(100, i)), CancellationToken.None, keep: 2);
        }

        // the PC keeps its last two, the Mac's stays
        var names = (await pc.ListBackupsAsync(CancellationToken.None)).Items.Select(b => b.Name).ToList();
        Assert.Equal(["pc-4.zip", "pc-3.zip", "mac.zip"], names);
        Assert.Equal(300, (await pc.ListBackupsAsync(CancellationToken.None)).UsedBytes);

        // 1000 bytes: 300 used, 800 more do not fit – unless what they push out is counted
        var full = await Assert.ThrowsAsync<CloudException>(() => mac.UploadBackupAsync("big.zip", new MemoryStream(Bytes(800, 3)), CancellationToken.None));
        Assert.Equal((HttpStatusCode)507, full.StatusCode);
        Assert.Contains("voll", full.Message);
        var replaced = await mac.UploadBackupAsync("big.zip", new MemoryStream(Bytes(800, 3)), CancellationToken.None, keep: 1);
        Assert.DoesNotContain((await pc.ListBackupsAsync(CancellationToken.None)).Items, b => b.Id == macBackup.Id);
        Assert.Contains((await pc.ListBackupsAsync(CancellationToken.None)).Items, b => b.Id == replaced.Id);
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(data, "backups"), "*.part", SearchOption.AllDirectories));

        var keep = await Assert.ThrowsAsync<CloudException>(() => pc.UploadBackupAsync("x.zip", new MemoryStream([1]), CancellationToken.None, keep: 11));
        Assert.Equal((HttpStatusCode.BadRequest, "keep"), (keep.StatusCode, keep.Field));

        // the data of the app deleted in the browser: the backups go too
        var browser = await BrowserAsync(app, "anna", "anna-password");
        var detail = await browser.GetStringAsync("/Apps/Detail?id=bill");
        var token = Regex.Match(detail, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;
        var delete = await browser.PostAsync("/Apps/Detail?id=bill&handler=Delete", new FormUrlEncodedContent([new("__RequestVerificationToken", token)]));
        Assert.Equal(HttpStatusCode.Redirect, delete.StatusCode);
        Assert.False(Directory.Exists(Path.Combine(data, "backups", anna.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), "bill")));
    }

    private static async Task<HttpClient> BrowserAsync(WebApplicationFactory<Program> app, string userName, string password)
    {
        var client = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });
        var login = await client.GetStringAsync("/Account/Login");
        var token = Regex.Match(login, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;
        var answer = await client.PostAsync("/Account/Login", new FormUrlEncodedContent([new("UserName", userName), new("Password", password), new("__RequestVerificationToken", token)]));
        Assert.Equal(HttpStatusCode.Redirect, answer.StatusCode);
        return client;
    }
}
