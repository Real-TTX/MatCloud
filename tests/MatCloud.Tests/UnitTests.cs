using System.Text.Json;
using MatCloud.Core.Business;
using MatCloud.Core.Web;
using MatCloud.Contract;
using MatCloud.Contract.Clip;

namespace MatCloud.Tests;

/// <summary>What needs no database: the contract's JSON, user names, passwords, the list tools (the rules of the clips are tested in ThixClip, ThixClip.Web.Tests).</summary>
public sealed class UnitTests
{
    [Fact]
    public void TheContractSpeaksCamelCaseWithEnumsAsText()
    {
        var dto = Samples.Text("https://example.com");
        var json = JsonSerializer.Serialize(dto, CloudContract.Json);
        Assert.Contains("\"syncId\"", json);
        Assert.Contains("\"kind\":\"Link\"", json);
        Assert.DoesNotContain("\"ocrText\"", json); // nulls are left out

        var back = JsonSerializer.Deserialize<ClipDto>(json, CloudContract.Json)!;
        Assert.Equal(dto, back);
    }

    [Theory]
    [InlineData("anna", true)]
    [InlineData("anna.meier@example.com", true)]
    [InlineData("a", false)]
    [InlineData("Anna", false)] // the business layer lowers it first
    [InlineData("-anna", false)]
    [InlineData("an na", false)]
    public void UserNames(string name, bool ok) => Assert.Equal(ok, UserService.UserNameProblem(name) is null);

    [Fact]
    public void PasswordRules()
    {
        Assert.NotNull(Passwords.Problem("short"));
        Assert.NotNull(Passwords.Problem("long-enough", "different"));
        Assert.Null(Passwords.Problem("long-enough", "long-enough"));
    }

    [Fact]
    public void ToolbarKeepsEveryToolButTheOneRemoved()
    {
        var toolbar = new ToolbarModel
        {
            Id = "clips",
            Action = "/Clip",
            Search = "meeting",
            Filters = [new FilterField("kind", "Typ", [new("image", "Bild")], "image")],
            SortOptions = [new SortOption("copied", "Kopiert")],
            Sort = "copied",
            Descending = false,
            DefaultSort = "copied",
            DefaultDescending = true,
        };
        Assert.Equal("/Clip?q=meeting&kind=image&sort=copied&dir=asc", toolbar.UrlWithout(string.Empty));
        Assert.Equal("/Clip?kind=image&sort=copied&dir=asc", toolbar.UrlWithout("q"));
        Assert.Equal("/Clip?q=meeting&kind=image&sort=copied&dir=asc&page=3", toolbar.UrlWithPage(3));
        Assert.Equal("/Clip", toolbar.UrlReset());
    }

    [Fact]
    public void NumbersAndSizesAreGerman()
    {
        Assert.Equal("12.345", UiHtml.Number(12345));
        Assert.Equal("1,5 MB", UiHtml.Bytes(1536 * 1024));
        Assert.Equal("2,0 GB", UiHtml.Bytes(2L * 1024 * 1024 * 1024));
        Assert.Equal("512 B", UiHtml.Bytes(512));
    }

    [Fact]
    public void AnAppFromBeforeMatCloudIsToldToUpdateItselfAndAnUnknownAppToUpdateTheCloud()
    {
        Assert.Contains("App aktualisieren", DeviceService.Problem(new DeviceFacts("", "ANNA-PC", "Windows", "0.1.9"))!.Value.Message);
        Assert.Contains("MatCloud aktualisieren", DeviceService.Problem(new DeviceFacts("paint", "ANNA-PC", "Windows", "1.0"))!.Value.Message);
        Assert.Null(DeviceService.Problem(new DeviceFacts(CloudApps.Clip, "ANNA-PC", "Windows", "1.0")));
    }
}
