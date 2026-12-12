namespace MatCloud.Tests;

/// <summary>
/// MatUi has one source: the NuGet package MatUi (MatDesign docs/RAZOR.md). MatCloud keeps no copy of the toolkit, and the two static files that cannot ask
/// UiAssets (the service worker's shell and the offline page) name exactly its files.
/// </summary>
public sealed class MatUiPackageTests
{
    private static string Root { get; } = FindRoot();

    private static string FindRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "MatCloud.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("The repository (MatCloud.slnx) was not found above the tests.");
    }

    private static string WebRoot => Path.Combine(Root, "src", "MatCloud", "wwwroot");

    [Fact]
    public void MatCloud_keeps_no_copy_of_MatUi()
    {
        Assert.False(Directory.Exists(Path.Combine(WebRoot, "matui")), "src/MatCloud/wwwroot/matui: MatUi comes from the package (UiAssets).");
        var copies = Directory.EnumerateFiles(Path.Combine(Root, "src"), "matui*", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                        && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal));
        Assert.Empty(copies);
    }

    [Fact]
    public void The_service_worker_and_the_offline_page_name_exactly_the_files_of_the_package()
    {
        var worker = File.ReadAllText(Path.Combine(WebRoot, "sw.js"));
        foreach (var file in UiAssets.Stylesheets.Append(UiAssets.Script).Append(UiAssets.BootScript))
        {
            Assert.Contains($"'{file}'", worker, StringComparison.Ordinal);
        }

        var offline = File.ReadAllText(Path.Combine(WebRoot, "offline.html"));
        var linked = System.Text.RegularExpressions.Regex.Matches(offline, "href=\"(/_content/MatUi/[^\"]+)\"").Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(UiAssets.Stylesheets, linked);
        Assert.Contains($"<script src=\"{UiAssets.BootScript}\"></script>", offline, StringComparison.Ordinal);
        Assert.DoesNotContain("/matui/", worker + offline, StringComparison.Ordinal);
    }

    [Fact]
    public void The_sprite_of_the_package_has_the_icons()
    {
        var sprite = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "MatUi", "matui-icons.svg"));
        Assert.Contains("id=\"mat-i-check\"", sprite, StringComparison.Ordinal);
        Assert.Equal("_content/MatUi/img/matui-icons.svg", UiAssets.Sprite);
    }
}
