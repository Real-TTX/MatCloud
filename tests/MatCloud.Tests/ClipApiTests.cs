using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using MatCloud.Contract;
using MatCloud.Contract.Clip;

namespace MatCloud.Tests;

/// <summary>The API of the devices over HTTP, the whole app in memory against a real PostgreSQL (MATCLOUD_TEST_DB).</summary>
public sealed class ApiTests
{
    private static WebApplicationFactory<Program> App(TestDatabase test, string dataDirectory) => new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
    {
        b.UseEnvironment("Testing");
        b.UseSetting("ConnectionStrings:Default", test.ConnectionString);
        b.UseSetting("DataDirectory", dataDirectory);
    });

    private static async Task<HttpClient> SignedInAsync(WebApplicationFactory<Program> app, string device)
    {
        var client = app.CreateClient();
        var login = await client.PostAsJsonAsync(CloudContract.DeviceLogin, new DeviceLoginRequest("anna", "anna-password", device, "windows", "0.1.1", CloudApps.Clip), CloudContract.Json);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.Equal("1", login.Headers.GetValues(CloudContract.ProtocolHeader).Single());
        var answer = (await login.Content.ReadFromJsonAsync<DeviceLoginResponse>(CloudContract.Json))!;
        Assert.Equal("anna", answer.Account.UserName);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", answer.Token);
        client.DefaultRequestHeaders.UserAgent.ParseAdd("ThixClip/0.1.2");
        return client;
    }

    [DbFact]
    public async Task ADeviceSyncsTextsAndImagesAndLosesAccessWhenItSignsOut()
    {
        await using var test = await TestDatabase.CreateAsync();
        await test.AddUserAsync("anna", password: "anna-password");
        var data = Directory.CreateTempSubdirectory("matcloud-test-").FullName;
        await using var app = App(test, data);

        var anonymous = app.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(ClipContract.Changes)).StatusCode);
        var wrong = await anonymous.PostAsJsonAsync(CloudContract.DeviceLogin, new DeviceLoginRequest("anna", "wrong", "PC", "windows", "1", CloudApps.Clip), CloudContract.Json);
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.False(string.IsNullOrEmpty((await wrong.Content.ReadFromJsonAsync<ApiError>(CloudContract.Json))!.Message));

        var pc = await SignedInAsync(app, "PC-1");
        var mac = await SignedInAsync(app, "Mac");

        // the Mac waits; the PC pushes a text and a picture
        var waiting = mac.GetFromJsonAsync<WaitResult>($"{ClipContract.Wait}?since=0&timeout=20", CloudContract.Json);
        var png = Samples.Picture(300, 200);
        var text = Samples.Text("Release-Plan Q2: Features, Tests, Rollout");
        var image = Samples.Image(png, ocr: "Diagramm");
        var push = await pc.PostAsJsonAsync(ClipContract.Push, new ClipPushRequest([text, image]), CloudContract.Json);
        Assert.Equal(HttpStatusCode.OK, push.StatusCode);
        var pushed = (await push.Content.ReadFromJsonAsync<ClipPushResponse>(CloudContract.Json))!;
        Assert.True(pushed.Results[1].NeedsImage);
        Assert.True((await waiting.WaitAsync(TimeSpan.FromSeconds(10)))!.Latest > 0);

        var upload = await pc.PutAsync(ClipContract.Image(image.SyncId), new ByteArrayContent(png) { Headers = { ContentType = new MediaTypeHeaderValue("image/png") } });
        Assert.Equal(HttpStatusCode.OK, upload.StatusCode);

        var changes = (await mac.GetFromJsonAsync<ClipChangeSet>($"{ClipContract.Changes}?since=0", CloudContract.Json))!;
        Assert.Equal(2, changes.Clips.Count);
        Assert.Equal("PC-1", changes.Clips[0].Source);
        Assert.True(changes.Clips.Single(c => c.Kind == ClipKind.Image).HasImage);
        Assert.Equal(png, await mac.GetByteArrayAsync(ClipContract.Image(image.SyncId)));
        Assert.Equal("image/png", (await mac.GetAsync(ClipContract.Thumbnail(image.SyncId))).Content.Headers.ContentType!.MediaType);

        // a bad push is refused whole, with the field
        var bad = await pc.PostAsJsonAsync(ClipContract.Push, new ClipPushRequest([Samples.Text("x") with { ContentHash = "nope" }]), CloudContract.Json);
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Equal("clips[0].contentHash", (await bad.Content.ReadFromJsonAsync<ApiError>(CloudContract.Json))!.Field);

        // the settings of the clips: retention from a device
        var settings = await mac.PutAsJsonAsync(ClipContract.Settings, new ClipSettings(7), CloudContract.Json);
        Assert.Equal(7, (await settings.Content.ReadFromJsonAsync<ClipSettings>(CloudContract.Json))!.RetentionDays);
        Assert.Equal(7, (await mac.GetFromJsonAsync<ClipSettings>(ClipContract.Settings, CloudContract.Json))!.RetentionDays);
        Assert.Equal("clip", (await mac.GetFromJsonAsync<AccountInfo>(CloudContract.Account, CloudContract.Json))!.App);
        Assert.Equal(HttpStatusCode.BadRequest, (await mac.PutAsJsonAsync(ClipContract.Settings, new ClipSettings(3), CloudContract.Json)).StatusCode);

        // signing out ends the token
        Assert.Equal(HttpStatusCode.NoContent, (await pc.PostAsync(CloudContract.DeviceLogout, null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await pc.GetAsync(ClipContract.Changes)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await mac.GetAsync(ClipContract.Changes)).StatusCode);
    }

    [DbFact]
    public async Task AnAppInstalledByTheLauncherSignsInWithItsHandOver()
    {
        await using var test = await TestDatabase.CreateAsync();
        await test.AddUserAsync("anna", password: "anna-password");
        var data = Directory.CreateTempSubdirectory("matcloud-test-").FullName;
        await using var app = App(test, data);
        var handler = app.Server.CreateHandler();
        const string server = "http://localhost";

        using var anonymous = new MatCloudClient(server, null, "MatLauncher/1.0.0 (windows)", handler);
        var login = await anonymous.LoginAsync(new DeviceLoginRequest("anna", "anna-password", "ANNA-PC", "windows", "1.0.0", CloudApps.Launcher), CancellationToken.None);
        using var launcher = new MatCloudClient(server, login.Token, "MatLauncher/1.0.0 (windows)", handler);
        var start = await launcher.HandOffAsync(new DeviceHandoffRequest(CloudApps.Clip, "0.1.12"), CancellationToken.None);

        using var fresh = new MatCloudClient(server, null, "ThixClip/0.1.12 (windows)", handler);
        var handoff = new DeviceHandoff(server, start.PollToken, "anna", DateTimeOffset.UtcNow.AddSeconds(start.ExpiresInSeconds));
        var clipLogin = (await fresh.RedeemHandoffAsync(handoff, CancellationToken.None))!;
        Assert.Equal((CloudApps.Clip, "ANNA-PC"), (clipLogin.Account.App, clipLogin.Account.DeviceName));
        Assert.Null(await fresh.RedeemHandoffAsync(handoff, CancellationToken.None));

        using var clip = new MatCloudClient(server, clipLogin.Token, "ThixClip/0.1.12 (windows)", handler);
        Assert.Equal(CloudApps.Clip, (await clip.GetAccountAsync(CancellationToken.None)).App);

        // only the launcher hands over (403); the launcher cannot hand over to an unknown app (400)
        var refused = await Assert.ThrowsAsync<CloudException>(() => clip.HandOffAsync(new DeviceHandoffRequest(CloudApps.Note, "1"), CancellationToken.None));
        Assert.True(refused.IsForbidden);
        var unknown = await Assert.ThrowsAsync<CloudException>(() => launcher.HandOffAsync(new DeviceHandoffRequest("unknown", "1"), CancellationToken.None));
        Assert.Equal(("app", HttpStatusCode.BadRequest), (unknown.Field, unknown.StatusCode));
    }

    [DbFact]
    public async Task PagesNeedASignInAndTheSetupComesFirst()
    {
        await using var test = await TestDatabase.CreateAsync();
        var data = Directory.CreateTempSubdirectory("matcloud-test-").FullName;
        await using var app = App(test, data);
        var client = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        // a fresh installation leads to the setup assistant
        var first = await client.GetAsync("/Clip");
        Assert.Equal("/Account/Setup", first.Headers.Location?.OriginalString);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/Account/Setup")).StatusCode);

        await test.AddUserAsync("anna");
        var fresh = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        // the setup state is remembered per process: a new factory would see the account; here the redirect to the sign-in is what matters
        foreach (var path in new[] { "/manifest.webmanifest", "/sw.js", "/robots.txt", "/llms.txt", "/offline.html", "/health" })
        {
            Assert.Equal(HttpStatusCode.OK, (await fresh.GetAsync(path)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await fresh.GetAsync("/live/clip/revision?since=0&timeout=1")).StatusCode);
        var page = await fresh.GetAsync("/Account/Login");
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Contains("script-src 'self'", page.Headers.GetValues("Content-Security-Policy").Single());
    }

    /// <summary>
    /// ThixClip's module comes from ThixClip's repository (the package ThixClip.CloudModule): its pages in MatCloud's layout and brand, its menu in the
    /// switcher, its tables in the schema "clip" after MatCloud's own migrations, the erasure and the usage of the platform through the module.
    /// </summary>
    [DbFact]
    public async Task TheModuleOfThixClipComesAsAPackageAndLivesInMatCloud()
    {
        await using var test = await TestDatabase.CreateAsync();
        var anna = await test.AddUserAsync("anna", password: "anna-password");
        await using var app = TestApp.Create(test);
        var (pc, _) = await TestApp.DeviceAsync(app, CloudApps.Clip, "PC-1");
        var push = await pc.PostAsJsonAsync(ClipContract.Push, new ClipPushRequest([Samples.Text("aus dem Paket")]), CloudContract.Json);
        Assert.Equal(HttpStatusCode.OK, push.StatusCode);

        Assert.IsType<ThixClip.CloudModule.ClipModule>(MatCloud.Core.Modules.CloudModules.Find(CloudApps.Clip));
        Assert.Empty(MatCloud.Core.Modules.CloudModules.Problems(MatCloud.Core.Modules.CloudModules.Find(CloudApps.Clip)!));

        var browser = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });
        var login = await browser.GetStringAsync("/Account/Login");
        var token = System.Text.RegularExpressions.Regex.Match(login, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;
        var signedIn = await browser.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["UserName"] = "anna", ["Password"] = "anna-password", ["__RequestVerificationToken"] = token,
        }));
        Assert.Equal(HttpStatusCode.Redirect, signedIn.StatusCode);

        var history = await browser.GetStringAsync("/Clip");
        Assert.Contains("data-app=\"thixclip\"", history);
        Assert.Contains("aus dem Paket", history);
        Assert.Contains("/_content/ThixClip.Web/css/clip.css", history);
        Assert.Contains("/_content/ThixClip.Web/js/clip-live.js", history);
        Assert.Contains("data-nav-panel=\"clip\"", history);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/Clip/Settings")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/_content/ThixClip.Web/js/clip-image.js")).StatusCode);

        // the tables are ThixClip's, in its schema; MatCloud's model has none of them any more
        Assert.Equal(1, await test.ScalarAsync("""SELECT count(*) FROM clip."ClipEntry" """));
        Assert.Equal(0, await test.ScalarAsync("""SELECT count(*) FROM pg_tables WHERE schemaname = 'public' AND tablename LIKE 'Clip%'"""));
        Assert.Equal(1, await test.ScalarAsync("""SELECT count(*) FROM clip."__EFMigrationsHistory" """));

        // the platform asks the module: the usage of the account, then the erasure of its data
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MatCloud.Core.Data.AppDbContext>();
        var usage = await MatCloud.Core.Business.AppService.UsageAsync(db, anna.Id, CloudApps.Clip, CancellationToken.None);
        Assert.Equal(1, usage.Items);
        await MatCloud.Core.Business.AppService.DeleteDataAsync(db, anna.Id, CloudApps.Clip, CancellationToken.None);
        Assert.Equal(0, await test.ScalarAsync("""SELECT count(*) FROM clip."ClipEntry" """));
    }

    /// <summary>
    /// An installation from before the move: the clips MatCloud's own module kept in "public". The new MatCloud migrates (its migration
    /// ClipMovesToThixClip drops nothing), then the module's own history takes the tables over into "clip" – every clip, picture, setting and counter
    /// is there for the devices and the browser, and the next change continues the revisions.
    /// </summary>
    [DbFact]
    public async Task TheClipsOfAnInstallationFromBeforeMoveIntoTheModuleWithEveryRow()
    {
        await using var test = await TestDatabase.CreateAsync(upTo: "20261206181239_MailLimit");
        var anna = await test.AddUserAsync("anna", password: "anna-password");
        var png = Samples.Picture(64, 48);
        var thumb = Samples.Picture(16, 12);
        await test.ExecuteAsync($"""
            SELECT setval('"ClipRevision"', 99);
            INSERT INTO "ClipEntry" ("UserId", "SyncId", "Kind", "Text", "ContentHash", "IsFavorite", "IsPinned", "CopiedDate", "ClientCreateDate",
                                     "ClientUpdateDate", "Source", "HasImage", "ImageWidth", "ImageHeight", "ImageBytes", "Revision", "CreateDate",
                                     "CreateUserId", "UpdateDate", "UpdateUserId", "UpdateState") VALUES
              ({anna.Id}, '11111111-0000-4000-8000-000000000001', 0, 'Vor dem Umzug kopiert', '{ThixClip.Web.Business.ClipContent.HashText("Vor dem Umzug kopiert")}',
               TRUE, FALSE, now() - interval '1 day', now() - interval '1 day', now() - interval '1 day', 'PC-ALT', FALSE, NULL, NULL, NULL, 97, now(), {anna.Id}, now(), {anna.Id}, 1),
              ({anna.Id}, '11111111-0000-4000-8000-000000000002', 2, NULL, '{ThixClip.Web.Business.ClipContent.HashBytes(png)}',
               FALSE, TRUE, now() - interval '2 hours', now() - interval '2 hours', now() - interval '2 hours', 'Mac-ALT', TRUE, 64, 48, {png.Length}, 98, now(), {anna.Id}, now(), {anna.Id}, 1);
            INSERT INTO "ClipImage" ("ClipEntryId", "Png", "Thumbnail", "CreateDate", "UpdateDate")
              SELECT "Id", decode('{Convert.ToHexString(png)}', 'hex'), decode('{Convert.ToHexString(thumb)}', 'hex'), now(), now() FROM "ClipEntry" WHERE "Kind" = 2;
            INSERT INTO "ClipAccount" ("UserId", "RetentionDays", "CreateDate", "UpdateDate") VALUES ({anna.Id}, 365, now(), now());
            """);

        await using var app = TestApp.Create(test);
        var (pc, _) = await TestApp.DeviceAsync(app, CloudApps.Clip, "PC-NEU");
        var changes = (await pc.GetFromJsonAsync<ClipChangeSet>($"{ClipContract.Changes}?since=0", CloudContract.Json))!;
        Assert.Equal(["Vor dem Umzug kopiert", null], changes.Clips.Select(c => c.Text));
        Assert.Equal((98L, 365), (changes.Latest, changes.RetentionDays));
        Assert.Equal(("PC-ALT", true), (changes.Clips[0].Source, changes.Clips[0].IsFavorite));
        Assert.Equal(png, await pc.GetByteArrayAsync(ClipContract.Image(Guid.Parse("11111111-0000-4000-8000-000000000002"))));
        Assert.Equal(thumb, await pc.GetByteArrayAsync(ClipContract.Thumbnail(Guid.Parse("11111111-0000-4000-8000-000000000002"))));

        // the next change continues the revisions of before
        var push = (await (await pc.PostAsJsonAsync(ClipContract.Push, new ClipPushRequest([Samples.Text("nach dem Umzug")]), CloudContract.Json))
            .Content.ReadFromJsonAsync<ClipPushResponse>(CloudContract.Json))!;
        Assert.Equal(100, push.Latest);

        Assert.Equal(0, await test.ScalarAsync("""SELECT count(*) FROM pg_tables WHERE schemaname = 'public' AND tablename LIKE 'Clip%'"""));
        Assert.Equal(3, await test.ScalarAsync("""SELECT count(*) FROM clip."ClipEntry" """));
        Assert.Equal(0, await test.ScalarAsync("""SELECT count(*) FROM pg_constraint WHERE contype = 'f' AND confrelid = '"User"'::regclass AND conrelid::regclass::text LIKE 'clip.%'"""));
    }

    /// <summary>MatCloud's migration that lets the clips go changes the snapshot only: a DropTable there would lose every clip before the module takes them over.</summary>
    [Fact]
    public void TheMigrationThatLetsTheClipsGoDropsNothing()
    {
        var migration = new MatCloud.Data.Migrations.ClipMovesToThixClip();
        Assert.Empty(migration.UpOperations);
        Assert.Empty(migration.DownOperations);
    }
}
