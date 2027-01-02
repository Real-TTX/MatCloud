using MatCloud.Apps.Drive.Business;
using MatCloud.Contract;
using MatCloud.Contract.Drive;
using MatCloud.Core.Business;
using MatCloud.Core.Modules;
using MatCloud.Core.Web;

namespace MatCloud.Tests;

/// <summary>The rules of the Drive that need no database: names, ETags, types, the grant to the office apps.</summary>
public sealed class DriveUnitTests
{
    [Theory]
    [InlineData("Angebot.docx", "Angebot.docx")]
    [InlineData("  Leerzeichen vorn.txt", "Leerzeichen vorn.txt")]
    [InlineData("Umlaute äöü ß.odt", "Umlaute äöü ß.odt")]
    [InlineData(".bashrc", ".bashrc")]
    [InlineData("CONSOLE.txt", "CONSOLE.txt")]
    public void Good_names_are_kept(string name, string kept) => Assert.Equal(kept, DriveNames.Check(name).Name);

    [Theory]
    [InlineData("../x")]
    [InlineData("a/b")]
    [InlineData("a\b")]
    [InlineData("..")]
    [InlineData("x:y")]
    [InlineData("frage?")]
    [InlineData("ende.")]
    [InlineData("ende ")]
    [InlineData("COM1.txt")]
    [InlineData("aux")]
    [InlineData("")]
    public void Bad_names_are_refused_never_changed(string name)
    {
        var (kept, problem) = DriveNames.Check(name);
        Assert.Null(kept);
        Assert.False(string.IsNullOrEmpty(problem));
    }

    [Fact]
    public void A_numbered_name_keeps_its_extension_and_its_length()
    {
        Assert.Equal("Brief (2).docx", DriveNames.Numbered("Brief.docx", DriveItemKind.File, 2));
        Assert.Equal("Ordner.alt (3)", DriveNames.Numbered("Ordner.alt", DriveItemKind.Folder, 3));
        Assert.Equal(DriveContract.MaxNameLength, DriveNames.Numbered(new string('a', 250) + ".docx", DriveItemKind.File, 12).Length);
    }

    [Theory]
    [InlineData("\"42\"", true)]
    [InlineData("W/\"42\"", true)]
    [InlineData("42", true)]
    [InlineData("\"7\", \"42\"", true)]
    [InlineData("*", true)]
    [InlineData("\"41\"", false)]
    [InlineData("\"420\"", false)]
    public void If_match_names_the_current_version(string header, bool matches) => Assert.Equal(matches, DriveFiles.Matches(header, 42));

    [Fact]
    public void Office_files_are_documents_tables_and_presentations_of_the_office_apps()
    {
        Assert.Equal(CloudApps.Write, DriveTypes.OfficeAppOf(DriveTypes.CategoryOf(DriveItemKind.File, "a.DOCX")));
        Assert.Equal(CloudApps.Write, DriveTypes.OfficeAppOf(DriveTypes.CategoryOf(DriveItemKind.File, "a.odt")));
        Assert.Equal(CloudApps.Calc, DriveTypes.OfficeAppOf(DriveTypes.CategoryOf(DriveItemKind.File, "a.xlsx")));
        Assert.Equal(CloudApps.Show, DriveTypes.OfficeAppOf(DriveTypes.CategoryOf(DriveItemKind.File, "a.pptx")));
        Assert.Equal("application/vnd.oasis.opendocument.text", DriveTypes.ContentTypeOf("a.odt"));
        Assert.Equal("application/octet-stream", DriveTypes.ContentTypeOf("a.unbekannt"));
        Assert.Equal(DriveTypes.Folder, DriveTypes.CategoryOf(DriveItemKind.Folder, "a.docx"));
        Assert.Empty(DriveOpeners.For(1, "a.docx"));
    }

    [Fact]
    public void The_grant_lets_exactly_the_office_apps_ThixSync_ThixPdf_ThixShred_ThixData_MatPixel_and_a_MatNote_server_into_the_Drive_and_nowhere_else()
    {
        Assert.Equal([CloudApps.Write, CloudApps.Calc, CloudApps.Show, CloudApps.Sync, CloudApps.Pdf, CloudApps.MatNoteServer, CloudApps.Shred, CloudApps.Data, CloudApps.Pixel], DriveContract.GuestApps);
        foreach (var app in CloudApps.All.Select(a => a.Id))
        {
            var device = CloudModules.DeviceActor(1, false, 2, "PC", app);
            Assert.Equal(app is CloudApps.Drive or CloudApps.Write or CloudApps.Calc or CloudApps.Show or CloudApps.Sync or CloudApps.Pdf or CloudApps.MatNoteServer or CloudApps.Shred or CloudApps.Data or CloudApps.Pixel, device.MayUse(CloudApps.Drive));
            Assert.Equal(app == CloudApps.Clip, device.MayUse(CloudApps.Clip));
            Assert.Equal(app == CloudApps.Note, device.MayUse(CloudApps.Note));
        }

        Assert.True(new Actor(1, false).MayUse(CloudApps.Drive));
        Assert.False(CloudModules.IsGuest(CloudApps.Clip, CloudApps.Write));
    }

    [Fact]
    public void The_sharing_of_contract_1_34_0_has_its_routes_and_names()
    {
        Assert.Equal(("/api/v1/drive/items/7/shares", "/api/v1/drive/items/7/links", "/api/v1/drive/items/7/links/3", "/api/v1/drive/items/7/people", "/api/v1/drive/items/7/people/4"),
            (DriveContract.Shares(7), DriveContract.Links(7), DriveContract.Link(7, 3), DriveContract.People(7), DriveContract.Person(7, 4)));
        static string[] Names<T>(T value) => [.. System.Text.Json.JsonSerializer.SerializeToElement(value, CloudContract.Json).EnumerateObject().Select(p => p.Name)];
        var link = new DriveLink(1, "https://x/Drive/l/abc", true, DateTimeOffset.UnixEpoch, true, true, "n", 2, 3, DateTimeOffset.UnixEpoch);
        var person = new DriveSharePerson(4, "bert", "Bert", DriveShareRole.Editor, DateTimeOffset.UnixEpoch);
        Assert.Equal(["webUrl", "links", "people", "canShare"], Names(new DriveShares("https://x", [link], [person], true)));
        Assert.Equal(["id", "url", "hasPassword", "expiresAt", "allowUpload", "allowDownload", "note", "visits", "downloads", "createdAt"], Names(link));
        Assert.Equal(["id", "email", "name", "role", "createdAt"], Names(person));
        Assert.Equal("Editor", System.Text.Json.JsonSerializer.SerializeToElement(person, CloudContract.Json).GetProperty("role").GetString());
        Assert.Equal(["password", "removePassword", "expiresAt", "allowUpload", "allowDownload", "note"],
            Names(new DriveLinkRequest("secret", false, DateTimeOffset.UnixEpoch, true, true, "n")));
        Assert.Equal(["email", "role"], Names(new DriveShareRequest("bert")));
        Assert.Equal(["id", "number", "size", "eTag", "sha256", "createdAt", "source", "app", "isCurrent", "modifiedAt", "origin", "createdBy", "keepForever"],
            Names(new DriveVersion(1, 1, 1, "\"1\"", "s", DateTimeOffset.UnixEpoch, "PC", "drive", true, DateTimeOffset.UnixEpoch, "app", "Anna", false)));
        Assert.Contains("webUrl", Names(new DriveItem { Id = 1, Kind = DriveItemKind.File, Name = "a", CreatedAt = DateTimeOffset.UnixEpoch, ModifiedAt = DateTimeOffset.UnixEpoch, WebUrl = "https://x" }));
    }

    [Fact]
    public void Every_new_app_has_its_brand()
    {
        foreach (var app in new[] { CloudApps.Drive, CloudApps.Write, CloudApps.Calc, CloudApps.Show, CloudApps.Space, CloudApps.Sync, CloudApps.Pdf, CloudApps.Scribe, CloudApps.Dock, CloudApps.Komma, CloudApps.Photo, CloudApps.Flash, CloudApps.Clean, CloudApps.Sense, CloudApps.Bar, CloudApps.Glide, CloudApps.Paper, CloudApps.Bill, CloudApps.Desk, CloudApps.Do, CloudApps.Biz, CloudApps.MatBizServer, CloudApps.Git, CloudApps.Shred, CloudApps.Data, CloudApps.MatGame, CloudApps.TapSale, CloudApps.Pixel, CloudApps.Family, CloudApps.MatMail, CloudApps.Study, CloudApps.Health })
        {
            var brand = AppBrands.Of(app);
            Assert.False(brand.IsCloud);
            // the desktop clients of a Mat web app carry its name (Matthix.Apps docs/NAMING.md): MatPhoto, MatPaper, MatBill, MatDesk, MatDo, MatBiz, MatPixel; the Drive is MatDrive; MatGame is a Mat web app itself
            var prefix = app == CloudApps.Komma ? "Kommas" : app == CloudApps.TapSale ? "Tap" : app is CloudApps.Drive or CloudApps.Photo or CloudApps.Paper or CloudApps.Bill or CloudApps.Desk or CloudApps.Do or CloudApps.Biz or CloudApps.MatBizServer or CloudApps.MatGame or CloudApps.Pixel or CloudApps.Family or CloudApps.MatMail or CloudApps.Study or CloudApps.Health ? "Mat" : "Thix";
            Assert.StartsWith(prefix, brand.Name);
            Assert.Equal(app == CloudApps.Komma ? "Korrektus" : brand.Name[prefix.Length..], brand.Suffix);
            Assert.True(File.Exists(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "MatCloud", "wwwroot", brand.Logo.TrimStart('/'))), brand.Logo);
        }

        Assert.Equal("/Drive", AppBrands.Of(CloudApps.Drive).Home);
    }
}
