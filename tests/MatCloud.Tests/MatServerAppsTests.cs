using MatCloud.Contract;
using MatCloud.Core.Business;

namespace MatCloud.Tests;

/// <summary>
/// Contract 1.30.0: MatBill and MatPaper as web apps on a server (MatPlatform's MatCloudConnection, MatDesign docs/CLOUD.md section 4) have ids of their own, so their
/// backups and mails never mix with those of the desktop apps, and their devices are shown as servers.
/// </summary>
public sealed class MatServerAppsTests
{
    [Theory]
    [InlineData("matbill", "MatBill (Server)")]
    [InlineData("matpaper", "MatPaper (Server)")]
    [InlineData("matnote", "MatNote (Server)")]
    public void The_web_apps_have_ids_of_their_own(string id, string name)
    {
        Assert.True(CloudApps.IsKnown(id));
        Assert.Equal(name, CloudApps.NameOf(id));
        Assert.NotEqual(CloudApps.Bill, CloudApps.MatBillServer);
        Assert.NotEqual(CloudApps.Paper, CloudApps.MatPaperServer);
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
}
