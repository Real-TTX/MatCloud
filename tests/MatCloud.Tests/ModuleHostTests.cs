using MatCloud.Contract;
using MatCloud.Core.Business;
using MatCloud.Core.Data;
using MatCloud.Core.Modules;
using Microsoft.Extensions.DependencyInjection;

namespace MatCloud.Tests;

/// <summary>The host services of the module SDK (MatCloud.Modules) as a module gets them from the running app, against a real PostgreSQL.</summary>
public sealed class ModuleHostTests
{
    [DbFact]
    public async Task The_host_services_answer_a_module_from_the_running_app()
    {
        await using var test = await TestDatabase.CreateAsync();
        var anna = await test.AddUserAsync("Anna");
        var admin = await test.AddUserAsync("Admin", admin: true);
        var data = TempFolders.Create("matcloud-test-");
        await using var app = TestApp.Create(test, data);
        using var scope = app.Services.CreateScope();
        var services = scope.ServiceProvider;

        // the folder of a module in the data volume: one per app of the contract, made at the first ask
        var files = services.GetRequiredService<IModuleFiles>();
        Assert.Equal(Path.Combine(data, CloudApps.Contacts), files.DirectoryOf(CloudApps.Contacts));
        Assert.True(Directory.Exists(Path.Combine(data, CloudApps.Contacts)));
        Assert.Throws<ArgumentException>(() => files.DirectoryOf("../keys"));

        // the database of a module's own DbContext is the host's
        Assert.Equal(test.ConnectionString, services.GetRequiredService<IModuleDatabase>().ConnectionString);

        // accounts: by id, by many ids, by the exact sign-in name (case ignored), the one to share with; nobody acts outside a request
        var accounts = services.GetRequiredService<ICloudAccounts>();
        Assert.Null(accounts.Current);
        Assert.Equal(new CloudAccount(anna.Id, "anna", "Anna", false, true), await accounts.FindAsync(anna.Id));
        Assert.Null(await accounts.FindAsync(anna.Id + 1000));
        Assert.Equal([anna.Id, admin.Id], (await accounts.FindManyAsync([anna.Id, admin.Id, anna.Id, 4711])).Keys.Order());
        Assert.Equal(anna.Id, (await accounts.FindBySignInNameAsync(" ANNA "))!.Id);
        Assert.Null(await accounts.FindBySignInNameAsync("ann"));
        Assert.Equal(anna.Id, (await accounts.FindToShareWithAsync("anna"))!.Id);
        Assert.Null(await accounts.FindToShareWithAsync(string.Empty));

        // the switch of an app
        var apps = services.GetRequiredService<ICloudAppSwitch>();
        Assert.True(await apps.IsEnabledAsync(CloudApps.Komma));
        Assert.False(await apps.IsEnabledAsync("unbekannt"));
        Assert.True((await AppService.SetEnabledAsync(test.NewContext(), new Actor(admin.Id, true), CloudApps.Komma, false)).Ok);
        AppService.Forget();
        Assert.False(await services.CreateScope().ServiceProvider.GetRequiredService<ICloudAppSwitch>().IsEnabledAsync(CloudApps.Komma));
        Assert.Contains("ausgeschaltet", apps.SwitchedOffText(CloudApps.Komma), StringComparison.Ordinal);
        Assert.True((await AppService.SetEnabledAsync(test.NewContext(), new Actor(admin.Id, true), CloudApps.Komma, true)).Ok);
        AppService.Forget();

        // the files of other modules (1.3): MatOffice opens Word, Excel and PowerPoint files, the Drive offers its files; a file nobody has is not there
        var cloudFiles = services.GetRequiredService<ICloudFiles>();
        Assert.Equal(["office.text"], (await cloudFiles.HandlersForAsync("Bericht.docx")).Select(h => h.Id));
        Assert.Empty(await cloudFiles.HandlersForAsync("Notiz.txt"));
        Assert.Equal(["note.markdown"], (await cloudFiles.HandlersForAsync("Notiz.md")).Select(h => h.Id));

        // the own drive of an account for another module (1.7): only for the apps the Drive names, only for an account there is
        var drives = services.GetRequiredService<ICloudDrives>();
        Assert.Null(await drives.OpenAsync(anna.Id, CloudApps.Komma));
        Assert.Null(await drives.OpenAsync(anna.Id + 1000, CloudApps.Note));
        var own = (await drives.OpenAsync(anna.Id, CloudApps.Note))!;
        Assert.Empty((await own.ListAsync(null))!);
        Assert.StartsWith("/Office/Open?file=", await cloudFiles.OpenUrlAsync(new Actor(anna.Id, false), new CloudFileRef(CloudApps.Drive, "1"), "Bericht.docx"), StringComparison.Ordinal);
        Assert.Null(await cloudFiles.InfoAsync(new Actor(anna.Id, false), new CloudFileRef(CloudApps.Drive, "1")));

        // the shell around the pages
        var shell = services.GetRequiredService<IModuleShell>();
        Assert.Equal("_Layout", shell.Layout);
        Assert.Equal("de", shell.Language);

        // the general sync of an app, as a module's pages use it: push, read, change under the lock, usage, delete – and the signal of the stream
        var sync = services.GetRequiredService<IGeneralSync>();
        var signals = services.GetRequiredService<IRevisionSignals>();
        var browser = new Actor(anna.Id, false);
        var stream = signals.Stream(CloudApps.Komma, anna.Id);
        Assert.Equal(Revisions.Stream(CloudApps.Komma, anna.Id), stream);
        var woken = signals.Next(stream);
        var written = await sync.PushAsync(browser, CloudApps.Komma, [new SyncEntry("rules", "a", "{\"x\":1}", null, DateTimeOffset.UtcNow.AddMinutes(-1))]);
        Assert.True(Assert.Single(written).Applied);
        await woken.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(written[0].Revision, await sync.LatestAsync(anna.Id, CloudApps.Komma));

        var changed = await sync.ChangeAsync(browser, CloudApps.Komma, async () =>
        {
            var current = Assert.Single(await sync.ItemsAsync(browser, CloudApps.Komma, "rules"));
            Assert.Equal("Web", current.Source);
            return [current with { Data = "{\"x\":2}", UpdatedAt = current.UpdatedAt.AddSeconds(1) }];
        });
        Assert.True(Assert.Single(changed).Applied);
        Assert.Equal("{\"x\":2}", Assert.Single(await sync.ItemsAsync(browser, CloudApps.Komma, "rules")).Data);
        Assert.Equal(1, (await sync.UsageAsync(anna.Id, CloudApps.Komma)).Items);
        Assert.Equal(1, (await sync.TotalUsageAsync(CloudApps.Komma)).Items);

        // a device of another app may not touch it; a device of the app may
        var otherDevice = CloudModules.DeviceActor(anna.Id, false, 9, "PC", CloudApps.Note);
        await Assert.ThrowsAsync<NotAllowedException>(() => sync.ItemsAsync(otherDevice, CloudApps.Komma, "rules"));
        var device = CloudModules.DeviceActor(anna.Id, false, 9, "PC", CloudApps.Komma);
        Assert.Single(await sync.ItemsAsync(device, CloudApps.Komma, "rules"));

        await sync.DeleteAsync(anna.Id, CloudApps.Komma);
        Assert.Equal(0, await sync.LatestAsync(anna.Id, CloudApps.Komma));
    }

    [DbFact]
    public async Task A_device_carries_the_grants_of_the_modules_to_its_app()
    {
        await using var test = await TestDatabase.CreateAsync();
        await test.AddUserAsync("anna", password: "anna-password");
        await using var app = TestApp.Create(test);
        var (_, login) = await TestApp.DeviceAsync(app, CloudApps.Mail, "PC");

        var device = await DeviceService.AuthenticateAsync(test.NewContext(), login.Token);
        var actor = device!.Actor;
        Assert.Contains(CloudApps.Contacts, actor.GuestOf);
        Assert.True(actor.MayUse(CloudApps.Contacts));
        Assert.False(actor.MayUse(CloudApps.Clip));
        Assert.False(actor.IsOwnApp(CloudApps.Contacts));

        var calendar = CloudModules.DeviceActor(1, false, 2, "PC", CloudApps.Calendar);
        Assert.Contains(CloudApps.Contacts, calendar.ReadingGuestOf);
        Assert.True(calendar.MayRead(CloudApps.Contacts));
        Assert.False(calendar.MayUse(CloudApps.Contacts));
    }
}
