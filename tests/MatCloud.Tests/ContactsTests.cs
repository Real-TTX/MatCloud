using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using MatCloud.Contract;
using MatCloud.Contract.Calendar;
using MatCloud.Contract.Contacts;
using MatCloud.Core.Business;
using MatCloud.Core.Data;
using Microsoft.AspNetCore.Mvc.Testing;
using MatCloud.Core.Modules;

namespace MatCloud.Tests;

/// <summary>
/// ThixContacts in MatCloud against a real PostgreSQL (MATCLOUD_TEST_DB): the module comes from its product's repository (ThixOffice, the packages
/// ThixContacts.CloudModule + ThixContacts.Web by ThixContactsModuleVersion), so these are the tests of MatCloud WITH it – the grants (ThixMail reads and
/// writes contacts and calendar, ThixCalendar only reads the contacts, ThixWrite reaches neither), the pictures through MatCloud's device routes, and the
/// pages in MatCloud's sign-in and layout. The business layer and the pages themselves are tested in ThixOffice (tests/ThixContacts.Web.Tests).
/// </summary>
public sealed class ContactsTests
{
    private static Actor Device(User user, string app = CloudApps.Contacts) => new(user.Id, user.IsAdmin, 7, "ANNA-PC", app);

    [DbFact]
    public async Task The_grants_mail_reads_and_writes_contacts_and_calendar_calendar_only_reads_contacts_others_nothing()
    {
        await using var test = await TestDatabase.CreateAsync();
        await test.AddUserAsync("anna", password: "anna-password");
        await using var app = TestApp.Create(test);
        var ct = CancellationToken.None;
        using var contacts = await ClientAsync(app, CloudApps.Contacts);
        using var mail = await ClientAsync(app, CloudApps.Mail);
        using var calendar = await ClientAsync(app, CloudApps.Calendar);
        using var write = await ClientAsync(app, CloudApps.Write);

        var item = new SyncItemDto { Collection = ContactsContract.Contacts, Key = "k1", Data = ContactsContract.Serialize(new ContactData { GivenName = "Anna" }), UpdatedAt = DateTimeOffset.UtcNow };
        await contacts.PushAsync(new SyncPushRequest([item]), ct);

        // ThixMail: the contacts and the calendar of its account, both ways
        Assert.Equal("k1", (await mail.GetChangesAsync(CloudApps.Contacts, 0, 100, ct)).Items.Single().Key);
        var pushed = await mail.PushAsync(CloudApps.Contacts, new SyncPushRequest([item with { Key = "k2", UpdatedAt = DateTimeOffset.UtcNow }]), ct);
        Assert.True(pushed.Results.Single().Applied);
        Assert.Equal(2, (await contacts.GetChangesAsync(0, 100, ct)).Items.Count);
        await mail.PushAsync(CloudApps.Calendar, new SyncPushRequest([new SyncItemDto { Collection = CalendarContract.Events, Key = "e1", Data = "{}", UpdatedAt = DateTimeOffset.UtcNow }]), ct);
        Assert.Equal("e1", (await calendar.GetChangesAsync(0, 100, ct)).Items.Single().Key);
        Assert.True((await mail.WaitAsync(CloudApps.Contacts, 0, 1, ct)).Latest > 0);
        Assert.Empty((await mail.GetChangesAsync(0, 100, ct)).Items); // its own general sync is still its own

        // ThixCalendar: reads the contacts, never writes them
        Assert.Equal(2, (await calendar.GetChangesAsync(CloudApps.Contacts, 0, 100, ct)).Items.Count);
        var readOnly = await Assert.ThrowsAsync<CloudException>(() => calendar.PushAsync(CloudApps.Contacts, new SyncPushRequest([item with { Key = "k3" }]), ct));
        Assert.True(readOnly.IsForbidden);

        // ThixWrite: neither contacts nor calendar; ThixContacts: not the calendar
        foreach (var (client, target) in new[] { (write, CloudApps.Contacts), (write, CloudApps.Calendar), (contacts, CloudApps.Calendar), (calendar, CloudApps.Mail) })
        {
            var refused = await Assert.ThrowsAsync<CloudException>(() => client.GetChangesAsync(target, 0, 100, ct));
            Assert.True(refused.IsForbidden, target);
        }

        Assert.True((await Assert.ThrowsAsync<CloudException>(() => write.UploadContactPhotoAsync(Samples.Picture(8, 8), "image/png", ct))).IsForbidden);
        Assert.True((await Assert.ThrowsAsync<CloudException>(() => write.DownloadContactPhotoAsync(new string('a', 64), ct))).IsForbidden);

        // pictures: ThixContacts and ThixMail upload, ThixCalendar downloads, nothing that is not a picture
        var photo = Samples.Picture(16, 16);
        var info = await contacts.UploadContactPhotoAsync(photo, "image/png", ct);
        Assert.Equal((64, "image/png", (long)photo.Length), (info.Id.Length, info.ContentType, info.Size));
        Assert.Equal(info.Id, (await mail.UploadContactPhotoAsync(photo, "image/png", ct)).Id);
        Assert.Equal(photo, await calendar.DownloadContactPhotoAsync(info.Id, ct));
        Assert.Null(await calendar.DownloadContactPhotoAsync(new string('b', 64), ct));
        Assert.True((await Assert.ThrowsAsync<CloudException>(() => calendar.UploadContactPhotoAsync(photo, "image/png", ct))).IsForbidden);
        Assert.Equal("photo", (await Assert.ThrowsAsync<CloudException>(() => contacts.UploadContactPhotoAsync("kein Bild"u8.ToArray(), "image/png", ct))).Field);

        // the app switched off: the guests lose it too
        var admin = await test.AddUserAsync("root", admin: true);
        await AppService.SetEnabledAsync(test.NewContext(), new Actor(admin.Id, true), CloudApps.Contacts, false);
        AppService.Forget();
        Assert.True((await Assert.ThrowsAsync<CloudException>(() => mail.GetChangesAsync(CloudApps.Contacts, 0, 100, ct))).IsForbidden);
        Assert.Equal("e1", (await mail.GetChangesAsync(CloudApps.Calendar, 0, 100, ct)).Items.Single().Key);
    }

    [DbFact]
    public async Task A_guest_reaches_the_general_sync_and_the_contact_pictures_never_a_modules_own_routes()
    {
        await using var test = await TestDatabase.CreateAsync();
        var anna = await test.AddUserAsync("anna", password: "anna-password");
        await using var app = TestApp.Create(test);
        var ct = CancellationToken.None;
        using var mail = await ClientAsync(app, CloudApps.Mail);
        using var calendar = await ClientAsync(app, CloudApps.Calendar);
        using var contacts = await ClientAsync(app, CloudApps.Contacts);

        // ThixMail on the calendar: the general sync both ways ...
        var calendarEvent = new SyncItemDto { Collection = CalendarContract.Events, Key = "e1", Data = "{}", UpdatedAt = DateTimeOffset.UtcNow };
        Assert.True((await mail.PushAsync(CloudApps.Calendar, new SyncPushRequest([calendarEvent]), ct)).Results.Single().Applied);
        Assert.Equal("e1", (await mail.GetChangesAsync(CloudApps.Calendar, 0, 100, ct)).Items.Single().Key);

        // ... but none of ThixCalendar's own routes (sign-in handover, disconnect, sync now, event change); neither for ThixContacts
        foreach (var guest in new[] { mail, contacts })
        {
            var calls = new Func<Task>[]
            {
                () => guest.HandOverCalendarAsync(new CalendarHandover("acc1", CalendarAccountKind.Google, "anna@x.de", "refresh"), ct),
                () => guest.DisconnectCalendarAsync("acc1", ct),
                () => guest.SyncCalendarNowAsync("acc1", ct),
                () => guest.ChangeCalendarEventAsync(new CalendarEventChange("e1", null, Delete: true), ct),
            };
            foreach (var call in calls)
            {
                Assert.True((await Assert.ThrowsAsync<CloudException>(call)).IsForbidden);
            }
        }

        await calendar.SyncCalendarNowAsync("acc1", ct); // the app itself still may

        // the business layer says the same: the grant does not reach what only ThixCalendar does
        var mailDevice = Device(anna, CloudApps.Mail);
        await Assert.ThrowsAsync<NotAllowedException>(() => MatCloud.Apps.Calendar.Business.CalendarConnections.SyncNowAsync(test.NewContext(), mailDevice, "acc1", ct));
        await Assert.ThrowsAsync<NotAllowedException>(() => MatCloud.Apps.Calendar.Business.CalendarConnections.DisconnectAsync(test.NewContext(), mailDevice, "acc1", ct));

        // ThixCalendar reads the contacts, writes neither them nor their pictures; ThixMail writes both
        var contact = new SyncItemDto { Collection = ContactsContract.Contacts, Key = "k1", Data = ContactsContract.Serialize(new ContactData { GivenName = "Anna" }), UpdatedAt = DateTimeOffset.UtcNow };
        Assert.True((await mail.PushAsync(CloudApps.Contacts, new SyncPushRequest([contact]), ct)).Results.Single().Applied);
        Assert.Equal("k1", (await calendar.GetChangesAsync(CloudApps.Contacts, 0, 100, ct)).Items.Single().Key);
        Assert.True((await Assert.ThrowsAsync<CloudException>(() => calendar.PushAsync(CloudApps.Contacts, new SyncPushRequest([contact with { Key = "k2" }]), ct))).IsForbidden);

        var photo = Samples.Picture(12, 12);
        var info = await mail.UploadContactPhotoAsync(photo, "image/png", ct);
        Assert.Equal(photo, await calendar.DownloadContactPhotoAsync(info.Id, ct));
        Assert.Equal(photo, await mail.DownloadContactPhotoAsync(info.Id, ct));
        Assert.True((await Assert.ThrowsAsync<CloudException>(() => calendar.UploadContactPhotoAsync(photo, "image/png", ct))).IsForbidden);
    }

    [DbFact]
    public async Task The_pages_list_edit_import_and_export_contacts()
    {
        await using var test = await TestDatabase.CreateAsync();
        await test.AddUserAsync("anna", password: "anna-password");
        await using var app = TestApp.Create(test);
        var browser = await SignInAsync(app);

        var empty = await browser.GetStringAsync("/Contacts");
        Assert.Contains("Noch keine Kontakte", empty);
        Assert.Contains("data-app=\"thixcontacts\"", empty);

        // a new contact through the form
        var form = await browser.GetStringAsync("/Contacts/Contact");
        var created = await browser.PostAsync("/Contacts/Contact", Form(form,
            ("GivenName", "Anna"), ("FamilyName", "Müller"), ("EmailLabels", "work"), ("EmailValues", "anna@x.de"), ("PhoneLabels", "mobile"),
            ("PhoneValues", "0171 1"), ("Birthday", "1.5.1980"), ("Categories", "Kunde, Wichtig"), ("Notes", "Notiz")));
        Assert.Equal(HttpStatusCode.Redirect, created.StatusCode);
        var key = Regex.Match(created.Headers.Location!.OriginalString, "key=([^&]+)").Groups[1].Value;

        var page = await browser.GetStringAsync("/Contacts/Contact?key=" + key);
        Assert.Contains("01.05.1980", page);
        Assert.Contains("anna@x.de", page);

        // a wrong e-mail address is shown at its row
        var wrong = await browser.PostAsync("/Contacts/Contact", Form(page, ("Key", key), ("GivenName", "Anna"), ("EmailLabels", "work"), ("EmailValues", "kaputt")));
        Assert.Equal(HttpStatusCode.OK, wrong.StatusCode);
        Assert.Contains("ist keine E-Mail-Adresse", await wrong.Content.ReadAsStringAsync());

        // the list, the groups, the duplicates, the import page
        var list = await browser.GetStringAsync("/Contacts?q=müller");
        Assert.Contains("Anna Müller", WebUtility.HtmlDecode(list));
        foreach (var path in new[] { "/Contacts/Groups", "/Contacts/Duplicates", "/Contacts/Import" })
        {
            Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync(path)).StatusCode);
        }

        // export of everything as vCard
        var export = await browser.PostAsync("/Contacts?handler=Export", Form(list, ("format", "vcf3")));
        var vcard = await export.Content.ReadAsStringAsync();
        Assert.Contains("FN:Anna Müller", vcard);
        Assert.Equal("text/vcard", export.Content.Headers.ContentType?.MediaType);

        // live: the long poll answers the revision
        var latest = await browser.GetFromJsonAsync<Dictionary<string, long>>("/live/contacts/revision?since=0&timeout=1");
        Assert.True(latest!["latest"] > 0);

        // the files of the product library come from its package (_content/ThixContacts.Web/), linked by its pages
        Assert.Contains("/_content/ThixContacts.Web/css/contacts.css", empty);
        foreach (var file in new[] { "/_content/ThixContacts.Web/css/contacts.css", "/_content/ThixContacts.Web/js/contacts.js" })
        {
            Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync(file)).StatusCode);
        }
    }

    [DbFact]
    public async Task What_the_module_kept_before_it_moved_into_ThixOffice_is_read_as_it_was()
    {
        // the data of the module is where it always was: the items of the general sync (app contacts) and the pictures in <data>/contacts/photos
        await using var test = await TestDatabase.CreateAsync();
        var anna = await test.AddUserAsync("anna", password: "anna-password");
        var data = Directory.CreateTempSubdirectory("matcloud-contacts-").FullName;
        var picture = Samples.Picture(10, 10);
        var id = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(picture));
        var folder = Path.Combine(data, "contacts", "photos", anna.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), id[..2]);
        Directory.CreateDirectory(folder);
        await File.WriteAllBytesAsync(Path.Combine(folder, id), picture);

        await using var app = TestApp.Create(test, data);
        using var contacts = await ClientAsync(app, CloudApps.Contacts);
        var contact = new ContactData { GivenName = "Bestand", FamilyName = "Kontakt", PhotoId = id, Emails = [new ContactValue("work", "bestand@x.de")] };
        await contacts.PushAsync(new SyncPushRequest([
            new SyncItemDto { Collection = ContactsContract.Contacts, Key = "old-1", Data = ContactsContract.Serialize(contact), UpdatedAt = DateTimeOffset.UtcNow.AddDays(-30) },
            new SyncItemDto { Collection = ContactsContract.Groups, Key = "old-g", Data = ContactsContract.Serialize(new ContactGroupData { Name = "Alt", Members = ["old-1"] }), UpdatedAt = DateTimeOffset.UtcNow },
        ]), CancellationToken.None);

        var browser = await SignInAsync(app);
        var list = WebUtility.HtmlDecode(await browser.GetStringAsync("/Contacts"));
        Assert.Contains("Bestand Kontakt", list);
        Assert.Contains("Alt", list);
        Assert.Contains("/live/contacts/photo/" + id, list);
        Assert.Equal(picture, await browser.GetByteArrayAsync("/live/contacts/photo/" + id));
        Assert.Equal(picture, await contacts.DownloadContactPhotoAsync(id, CancellationToken.None));
        Assert.Contains("bestand@x.de", await browser.GetStringAsync("/Contacts/Contact?key=old-1"));
    }

    private static async Task<MatCloudClient> ClientAsync(WebApplicationFactory<Program> app, string appId)
    {
        var (_, login) = await TestApp.DeviceAsync(app, appId, "ANNA-PC");
        return new MatCloudClient(app.Server.BaseAddress.ToString(), login.Token, $"Thix{appId}/1.0.0 (windows)", app.Server.CreateHandler());
    }

    /// <summary>A browser signed in as anna (the cookie stays in the client).</summary>
    private static async Task<HttpClient> SignInAsync(WebApplicationFactory<Program> app)
    {
        var client = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });
        var login = await client.GetStringAsync("/Account/Login");
        var answer = await client.PostAsync("/Account/Login", Form(login, ("UserName", "anna"), ("Password", "anna-password")));
        Assert.Equal(HttpStatusCode.Redirect, answer.StatusCode);
        return client;
    }

    /// <summary>The fields of a post with the anti-forgery token of the page it came from.</summary>
    private static FormUrlEncodedContent Form(string page, params (string Name, string Value)[] fields)
    {
        var token = Regex.Match(page, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;
        return new FormUrlEncodedContent(fields.Select(f => new KeyValuePair<string, string>(f.Name, f.Value)).Append(new("__RequestVerificationToken", token)));
    }
}
