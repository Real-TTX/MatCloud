using System.Diagnostics;

namespace MatCloud.Tests;

/// <summary>
/// The browser code of protected notes (note-crypt-core.js) reads and writes exactly what ThixNote's C# code does: it passes the fixtures of the
/// package ThixNote.Domain (fixtures/encryption.json, copied from the restored package into the output – Fixtures/Note), run in Node
/// (Js/note-crypt-fixtures.cjs). Without Node on this computer the test says so and passes; in CI Node is required.
/// </summary>
public sealed class NoteCryptFixtureTests
{
    [Fact]
    public async Task The_browser_code_passes_the_fixtures_of_ThixNote_Domain()
    {
        var fixtures = Path.Combine(AppContext.BaseDirectory, "Fixtures", "Note", "encryption.json");
        Assert.True(File.Exists(fixtures), "fixtures/encryption.json of the package ThixNote.Domain is missing in the output (MatCloud.Tests.csproj copies it).");
        var core = Path.Combine(Root(), "src", "Apps", "MatCloud.Apps.Note", "wwwroot", "js", "note-crypt-core.js");
        var script = Path.Combine(Root(), "tests", "MatCloud.Tests", "Js", "note-crypt-fixtures.cjs");

        Process? node;
        try
        {
            node = Process.Start(new ProcessStartInfo("node") { ArgumentList = { script, core, fixtures }, RedirectStandardOutput = true, RedirectStandardError = true });
        }
        catch (System.ComponentModel.Win32Exception) when (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true")
        {
            return; // no Node here
        }

        Assert.NotNull(node);
        var output = await node.StandardOutput.ReadToEndAsync();
        var errors = await node.StandardError.ReadToEndAsync();
        await node.WaitForExitAsync();
        Assert.True(node.ExitCode == 0, $"note-crypt-core.js does not pass the fixtures of ThixNote.Domain:\n{errors}{output}");
    }

    private static string Root()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "MatCloud.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("MatCloud.slnx not found");
    }
}
