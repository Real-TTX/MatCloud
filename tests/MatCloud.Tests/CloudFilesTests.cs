using System.Text;
using MatCloud.Contract;
using MatCloud.Core.Modules;
using Microsoft.AspNetCore.DataProtection;

namespace MatCloud.Tests;

/// <summary>
/// Files one module offers and another opens (MatCloud.Modules 1.3, docs/OFFICE-IN-MATCLOUD.md): the rules of a file handler, the choice of the
/// handlers for a file, the tokens in <c>?file=</c>, and the host passing a handler's calls to the offering module with the person in the browser.
/// </summary>
public sealed class CloudFilesTests
{
    private static readonly Actor Anna = new(1, false);
    private static readonly Actor Ben = new(2, false);

    private static FileHandler Text(int rank = 10) => new("komma.text", "Texte", ["docx", "odt"], FileAction.View | FileAction.Edit | FileAction.Create,
        "/Komma/Open", Rank: rank, NewLabel: "Dokument", NewExtension: "docx");

    [Fact]
    public void A_file_handler_is_named_after_its_module_and_opens_a_page_of_it()
    {
        Assert.Empty(CloudFiles.Problems(new Handlers(CloudApps.Komma, "/Komma", Text())));

        string[] Problems(FileHandler handler) => [.. CloudFiles.Problems(new Handlers(CloudApps.Komma, "/Komma", handler))];
        Assert.Contains(Problems(Text() with { Id = "office.text" }), p => p.Contains("must be named 'komma.<name>'", StringComparison.Ordinal));
        Assert.Contains(Problems(Text() with { Id = "komma." }), p => p.Contains("must be named", StringComparison.Ordinal));
        Assert.Contains(Problems(Text() with { Label = " " }), p => p.Contains("no label", StringComparison.Ordinal));
        Assert.Contains(Problems(Text() with { Extensions = [] }), p => p.Contains("opens no extension", StringComparison.Ordinal));
        Assert.Contains(Problems(Text() with { Extensions = [".docx"] }), p => p.Contains("is no extension", StringComparison.Ordinal));
        Assert.Contains(Problems(Text() with { Extensions = ["DOCX"] }), p => p.Contains("is no extension", StringComparison.Ordinal));
        Assert.Contains(Problems(Text() with { Actions = FileAction.Edit }), p => p.Contains("cannot view", StringComparison.Ordinal));
        Assert.Contains(Problems(Text() with { OpenPath = "/Drive/Open" }), p => p.Contains("no page of the module", StringComparison.Ordinal));
        Assert.Contains(Problems(Text() with { OpenPath = "/Komma/Open?x=1" }), p => p.Contains("no page of the module", StringComparison.Ordinal));
        Assert.Contains(Problems(Text() with { OpenPath = "/Komma/../Admin" }), p => p.Contains("no page of the module", StringComparison.Ordinal));
        Assert.Contains(Problems(Text() with { NewExtension = "pdf" }), p => p.Contains("NewExtension", StringComparison.Ordinal));
        Assert.Contains(Problems(Text() with { NewLabel = null }), p => p.Contains("NewLabel", StringComparison.Ordinal));
        Assert.Contains(CloudFiles.Problems(new Handlers(CloudApps.Komma, "/Komma", Text(), Text())), p => p.Contains("two file handlers", StringComparison.Ordinal));

        // the module's rules include them
        Assert.Contains(CloudModules.Problems(new Handlers(CloudApps.Komma, "/Komma", Text() with { Extensions = [] })),
            p => p.Contains("opens no extension", StringComparison.Ordinal));

        // and the installed modules keep them
        Assert.All(CloudModules.All, m => Assert.Empty(CloudFiles.Problems(m)));
    }

    [Fact]
    public void A_handler_opens_a_file_by_its_extension_and_the_highest_rank_comes_first()
    {
        Assert.Equal("docx", CloudFileNames.Extension("Bericht.DOCX"));
        Assert.Equal("gz", CloudFileNames.Extension("a.tar.gz"));
        Assert.Equal(string.Empty, CloudFileNames.Extension("Makefile"));
        Assert.Equal(string.Empty, CloudFileNames.Extension("punkt."));
        Assert.Equal(string.Empty, CloudFileNames.Extension(null));

        var text = Text(rank: 5);
        var viewer = new FileHandler("bar.view", "Ansehen", ["docx", "pdf"], FileAction.View, "/Bar/View");
        var better = new FileHandler("bar.edit", "Bearbeiten", ["docx"], FileAction.View | FileAction.Edit, "/Bar/Edit", Rank: 5);
        ICloudModule[] modules = [new Handlers(CloudApps.Komma, "/Komma", text), new Handlers(CloudApps.Bar, "/Bar", viewer, better)];

        Assert.True(text.Opens("Bericht.Docx"));
        Assert.False(text.Opens("Bericht.docx.pdf"));
        Assert.Equal(["komma.text", "bar.edit", "bar.view"], CloudFiles.Choose(modules, "Bericht.docx", FileAction.View).Select(x => x.Handler.Id));
        Assert.Equal(["komma.text", "bar.edit"], CloudFiles.Choose(modules, "Bericht.docx", FileAction.Edit).Select(x => x.Handler.Id));
        Assert.Equal(["bar.view"], CloudFiles.Choose(modules, "a.pdf", FileAction.View).Select(x => x.Handler.Id));
        Assert.Empty(CloudFiles.Choose(modules, "a.png", FileAction.View));
    }

    [Fact]
    public async Task The_host_lists_only_the_handlers_of_apps_that_are_on()
    {
        var switches = new Switches();
        var files = Host(switches, out _);

        Assert.Equal(["komma.text"], (await files.HandlersForAsync("Bericht.odt")).Select(h => h.Id));
        Assert.Equal(["komma.text"], (await files.CreatorsAsync()).Select(h => h.Id));
        Assert.Empty(await files.HandlersForAsync("Bild.png"));

        switches.Off.Add(CloudApps.Komma);
        Assert.Empty(await files.HandlersForAsync("Bericht.odt"));
        Assert.Empty(await files.CreatorsAsync());
        Assert.Null(await files.OpenUrlAsync(Anna, new CloudFileRef(CloudApps.Drive, "7"), "Bericht.odt"));
    }

    [Fact]
    public async Task The_token_opens_the_file_only_for_its_person_and_its_module()
    {
        var files = Host(new Switches(), out _);
        var file = new CloudFileRef(CloudApps.Drive, "7");

        var url = await files.OpenUrlAsync(Anna, file, "Bericht.docx");
        Assert.NotNull(url);
        Assert.StartsWith("/Komma/Open?file=", url, StringComparison.Ordinal);
        Assert.DoesNotContain("7", url.Split('=')[0], StringComparison.Ordinal);
        var token = Uri.UnescapeDataString(url["/Komma/Open?file=".Length..]);

        Assert.Equal(file, files.Resolve(token, Anna, CloudApps.Komma));
        Assert.Null(files.Resolve(token, Ben, CloudApps.Komma));                       // another person
        Assert.Null(files.Resolve(token, Anna, CloudApps.Bar));                        // another module
        Assert.Null(files.Resolve(token, Anna with { DeviceId = 3, App = CloudApps.Komma }, CloudApps.Komma));   // a device
        Assert.Null(files.Resolve(token[..^2] + "xx", Anna, CloudApps.Komma));         // forged
        Assert.Null(files.Resolve(null, Anna, CloudApps.Komma));
        Assert.Null(files.Resolve("kein-token", Anna, CloudApps.Komma));

        // another installation's keys never open it
        var other = Host(new Switches(), out _);
        Assert.Null(other.Resolve(token, Anna, CloudApps.Komma));

        // a handler that is not there, a file nobody opens
        Assert.Null(await files.OpenUrlAsync(Anna, file, "Bericht.docx", "komma.nichts"));
        Assert.Null(await files.OpenUrlAsync(Anna, file, "Bild.png"));
        Assert.Equal(url.Split('?')[0], (await files.OpenUrlAsync(Anna, file, "Bericht.docx", "komma.text"))!.Split('?')[0]);
    }

    [Fact]
    public async Task The_host_passes_the_calls_to_the_offering_module_with_the_person()
    {
        var switches = new Switches();
        var files = Host(switches, out var source);
        var file = new CloudFileRef(CloudApps.Drive, "7");

        var info = await files.InfoAsync(Anna, file);
        Assert.Equal("Bericht.docx", info!.Name);
        Assert.Equal("\"1\"", info.ETag);
        await using (var read = await files.OpenReadAsync(Anna, file))
        {
            Assert.Equal("eins", await new StreamReader(read!).ReadToEndAsync());
        }

        // the source checks its own rights: Ben does not see Anna's file
        Assert.Null(await files.InfoAsync(Ben, file));
        Assert.True((await files.SaveAsync(Ben, file, Bytes("x"), "\"1\"", CloudApps.Komma)).NotFound);

        // a save names the version it started from; a stale one gets the file as it is now
        var saved = await files.SaveAsync(Anna, file, Bytes("zwei"), "\"1\"", CloudApps.Komma);
        Assert.True(saved.Ok);
        Assert.Equal("\"2\"", saved.Saved!.ETag);
        Assert.Equal(CloudApps.Komma, source.LastApp);
        var stale = await files.SaveAsync(Anna, file, Bytes("drei"), "\"1\"", CloudApps.Komma);
        Assert.True(stale.IsConflict);
        Assert.Equal("\"2\"", stale.Current!.ETag);

        // a copy next to it
        var copy = await files.CreateAsync(Anna, file, "Bericht (Konflikt).docx", Bytes("drei"), CloudApps.Komma);
        Assert.Equal("Bericht (Konflikt).docx", copy.Saved!.Name);

        // a source that is not there, or whose app is off, has no files
        Assert.Null(await files.InfoAsync(Anna, new CloudFileRef("nirgends", "7")));
        Assert.Null(await files.InfoAsync(Anna, new CloudFileRef(CloudApps.Komma, "7")));    // a module that offers none
        switches.Off.Add(CloudApps.Drive);
        Assert.Null(await files.InfoAsync(Anna, file));
        Assert.Null(await files.OpenReadAsync(Anna, file));
        Assert.True((await files.SaveAsync(Anna, file, Bytes("x"), "\"2\"", CloudApps.Komma)).NotFound);
        Assert.True((await files.CreateAsync(Anna, file, "x.docx", Bytes("x"), CloudApps.Komma)).NotFound);
    }

    [Fact]
    public async Task A_handler_lists_the_persons_files_of_its_kinds_and_finds_the_place_for_a_new_one()
    {
        var switches = new Switches();
        var files = Host(switches, out var source);

        // the query reaches the source cleaned: lower case, no dot, once each; the search trimmed; 1 to 100
        var listed = await files.FilesAsync(Anna, new CloudFileQuery([".DOCX", "docx", " xlsx ", ""], "  ", 500));
        Assert.Equal(["docx", "xlsx"], source.LastQuery!.Extensions);
        Assert.Null(source.LastQuery.Search);
        Assert.Equal(CloudFiles.MaxFiles, source.LastQuery.Limit);

        // used last first (opened or changed, whichever is later); never a kind that was not asked for, even when a source sends it
        Assert.Equal(["Plan.xlsx", "Bericht.docx"], listed.Select(e => e.Name));
        Assert.Equal(["Bericht.docx"], (await files.FilesAsync(Anna, new CloudFileQuery(["docx"]))).Select(e => e.Name));
        Assert.Single(await files.FilesAsync(Anna, new CloudFileQuery(["docx", "xlsx"], Limit: 1)));
        Assert.Empty(await files.FilesAsync(Anna, new CloudFileQuery([])));
        Assert.Empty(await files.FilesAsync(Ben, new CloudFileQuery(["docx"])));

        // the place of a new file, and a new file made there
        var home = await files.HomeAsync(Anna);
        Assert.Equal(new CloudFileRef(CloudApps.Drive, "7"), home!.Ref);
        Assert.Equal("Meine Dateien", home.Name);
        Assert.True((await files.CreateAsync(Anna, home.Ref, "Neu.docx", Bytes("x"), CloudApps.Komma)).Ok);
        Assert.Null(await files.HomeAsync(Ben));

        // the Drive switched off: no files, no place
        switches.Off.Add(CloudApps.Drive);
        Assert.Empty(await files.FilesAsync(Anna, new CloudFileQuery(["docx"])));
        Assert.Null(await files.HomeAsync(Anna));

        // the entry's last use
        var at = new DateTimeOffset(2026, 12, 15, 9, 0, 0, TimeSpan.Zero);
        Assert.Equal(at, new CloudFileEntry(new CloudFileRef("drive", "1"), "a.docx", 1, at, at.AddDays(-1)).LastUsed);
        Assert.Equal(at.AddDays(1), new CloudFileEntry(new CloudFileRef("drive", "1"), "a.docx", 1, at, at.AddDays(1)).LastUsed);
    }

    [Fact]
    public async Task A_device_never_reaches_another_apps_files_this_way()
    {
        var files = Host(new Switches(), out _);
        var device = new Actor(1, false, 3, "Laptop", CloudApps.Write) { GuestOf = [CloudApps.Drive] };
        var file = new CloudFileRef(CloudApps.Drive, "7");
        await Assert.ThrowsAsync<NotAllowedException>(() => files.FilesAsync(device, new CloudFileQuery(["docx"])));
        await Assert.ThrowsAsync<NotAllowedException>(() => files.HomeAsync(device));

        await Assert.ThrowsAsync<NotAllowedException>(() => files.InfoAsync(device, file));
        await Assert.ThrowsAsync<NotAllowedException>(() => files.OpenReadAsync(device, file));
        await Assert.ThrowsAsync<NotAllowedException>(() => files.SaveAsync(device, file, Bytes("x"), "\"1\"", CloudApps.Write));
        await Assert.ThrowsAsync<NotAllowedException>(() => files.OpenUrlAsync(device, file, "Bericht.docx"));
    }

    [Fact]
    public void Only_the_editor_pages_a_module_names_allow_inline_styles()
    {
        var office = new Handlers(CloudApps.Komma, "/Komma", Text()) { Editors = ["/Komma/Open"] };
        ICloudModule[] modules = [office, new Handlers(CloudApps.Drive, "/Drive")];

        Assert.DoesNotContain(CloudModules.Problems(office), p => p.Contains("editor page", StringComparison.Ordinal));
        Assert.True(CloudModules.IsEditorPage(modules, "/Komma/Open"));
        Assert.True(CloudModules.IsEditorPage(modules, "/komma/open"));
        Assert.False(CloudModules.IsEditorPage(modules, "/Komma"));
        Assert.False(CloudModules.IsEditorPage(modules, "/Komma/OpenX"));
        Assert.False(CloudModules.IsEditorPage(modules, "/Drive"));
        Assert.False(CloudModules.IsEditorPage(modules, null));

        // a page outside the module is refused at the start and never loosens the policy
        var greedy = new Handlers(CloudApps.Komma, "/Komma") { Editors = ["/Drive", "/Komma/../Admin", "/Komma/Open?x=1"] };
        Assert.Equal(3, CloudModules.Problems(greedy).Count(p => p.Contains("editor page", StringComparison.Ordinal)));
        Assert.False(CloudModules.IsEditorPage([greedy], "/Drive"));

        // the policies: the editor's allows inline styles, never inline scripts; the installed modules name no other page
        Assert.Contains("style-src 'self' 'unsafe-inline'", SecurityHeaders.EditorPolicy, StringComparison.Ordinal);
        Assert.Contains("script-src 'self';", SecurityHeaders.EditorPolicy, StringComparison.Ordinal);
        Assert.All(CloudModules.All, m => Assert.All(m.EditorPages, p => Assert.True(CloudModules.IsPageOf(m, p))));
    }

    private static CloudFiles.Host Host(Switches switches, out FakeSource source)
    {
        source = new FakeSource();
        ICloudModule[] modules = [new Handlers(CloudApps.Drive, "/Drive") { Source = source }, new Handlers(CloudApps.Komma, "/Komma", Text())];
        return new CloudFiles.Host(modules, new EmptyServices(), switches, new EphemeralDataProtectionProvider());
    }

    private static MemoryStream Bytes(string text) => new(Encoding.UTF8.GetBytes(text));

    /// <summary>One file of Anna's, its versions counted.</summary>
    private sealed class FakeSource : ICloudFileSource
    {
        private string _content = "eins";
        private int _version = 1;

        public string? LastApp { get; private set; }

        public Task<CloudFileInfo?> InfoAsync(Actor actor, string id, CancellationToken ct) => Task.FromResult(Info(actor, id));

        public Task<Stream?> OpenReadAsync(Actor actor, string id, CancellationToken ct)
            => Task.FromResult<Stream?>(Info(actor, id) is null ? null : Bytes(_content));

        public async Task<CloudFileSave> SaveAsync(Actor actor, string id, Stream content, string ifMatch, string app, CancellationToken ct)
        {
            if (Info(actor, id) is not { } info)
            {
                return CloudFileSave.Missing();
            }

            if (ifMatch != info.ETag)
            {
                return CloudFileSave.Changed(info);
            }

            _content = await new StreamReader(content).ReadToEndAsync(ct);
            _version++;
            LastApp = app;
            return CloudFileSave.Success(Info(actor, id)!);
        }

        public Task<CloudFileSave> CreateAsync(Actor actor, string placeId, string name, Stream content, string app, CancellationToken ct)
            => Task.FromResult(Info(actor, placeId) is null
                ? CloudFileSave.Missing()
                : CloudFileSave.Success(new CloudFileInfo(new CloudFileRef(CloudApps.Drive, "8"), name, content.Length, "\"1\"", true)));

        public CloudFileQuery? LastQuery { get; private set; }

        public Task<IReadOnlyList<CloudFileEntry>> FilesAsync(Actor actor, CloudFileQuery query, CancellationToken ct)
        {
            LastQuery = query;
            var at = new DateTimeOffset(2026, 12, 15, 9, 0, 0, TimeSpan.Zero);
            IReadOnlyList<CloudFileEntry> all = actor.UserId != Anna.UserId ? [] :
            [
                new(new CloudFileRef(CloudApps.Drive, "7"), "Bericht.docx", 4, at.AddDays(-3), at.AddDays(-1), "Meine Dateien"),
                new(new CloudFileRef(CloudApps.Drive, "9"), "Plan.xlsx", 4, at, null, "Meine Dateien"),
                new(new CloudFileRef(CloudApps.Drive, "10"), "Bild.png", 4, at.AddDays(1)),
            ];
            return Task.FromResult(all);
        }

        public Task<CloudFilePlace?> HomeAsync(Actor actor, CancellationToken ct)
            => Task.FromResult(actor.UserId == Anna.UserId ? new CloudFilePlace(new CloudFileRef(CloudApps.Drive, "7"), "Meine Dateien", "/Drive") : null);

        private CloudFileInfo? Info(Actor actor, string id) => actor.UserId == Anna.UserId && id == "7"
            ? new CloudFileInfo(new CloudFileRef(CloudApps.Drive, id), "Bericht.docx", _content.Length, $"\"{_version}\"", true, "Meine Dateien", "/Drive")
            : null;
    }

    private sealed class Switches : ICloudAppSwitch
    {
        public HashSet<string> Off { get; } = [];

        public Task<bool> IsEnabledAsync(string appId, CancellationToken ct = default) => Task.FromResult(!Off.Contains(appId));

        public string SwitchedOffText(string appId) => "aus";
    }

    private sealed class EmptyServices : IServiceProvider
    {
        public object? GetService(Type serviceType) => null;
    }

    /// <summary>A module that opens files (its handlers) or offers them (<see cref="Source"/>).</summary>
    private sealed class Handlers(string appId, string home, params FileHandler[] handlers) : ICloudModule
    {
        public ICloudFileSource? Source { get; init; }

        public IReadOnlyList<string> Editors { get; init; } = [];

        public IReadOnlyList<string> EditorPages => Editors;

        public string AppId => appId;

        public string Home => home;

        public string Icon => "file";

        public string MenuTitle => "Test";

        public string MenuPartial => "_TestMenu";

        public IReadOnlyList<FileHandler> FileHandlers => handlers;

        public ICloudFileSource? FileSource(IServiceProvider services) => Source;

        public void AddServices(Microsoft.Extensions.DependencyInjection.IServiceCollection services)
        {
        }

        public void MapEndpoints(Microsoft.AspNetCore.Routing.IEndpointRouteBuilder routes)
        {
        }

        public Task<int> MaintainAsync(IServiceProvider services, CancellationToken ct) => Task.FromResult(0);

        public Task DeleteDataAsync(IServiceProvider services, long userId, CancellationToken ct) => Task.CompletedTask;

        public Task<AppUsage> UsageAsync(IServiceProvider services, long userId, CancellationToken ct) => Task.FromResult(AppUsage.None);

        public Task<AppUsage> TotalUsageAsync(IServiceProvider services, CancellationToken ct) => Task.FromResult(AppUsage.None);
    }
}
