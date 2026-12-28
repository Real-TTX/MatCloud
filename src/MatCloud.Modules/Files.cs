namespace MatCloud.Modules;

// Files one module offers and another opens (since 1.3, docs/OFFICE-IN-MATCLOUD.md section 3). A module may OFFER files (a file source: the Drive) and
// a module may OPEN files (a file handler: an editor). The host joins the two: no module ever references another, and the SDK knows no product. A
// handler reaches a file only through the host (ICloudFiles), which asks the offering module (ICloudFileSource) with the person in the browser; the
// offering module checks its own rights again.

/// <summary>
/// A file one module offers and another may open: the app of the offering module (<see cref="ICloudModule.AppId"/>, e.g. <c>drive</c>) and its id
/// there. Opaque to a handler: it only hands it back to <see cref="ICloudFiles"/>. Never put it into an address yourself; take
/// <see cref="ICloudFiles.OpenUrlAsync"/>.
/// </summary>
public sealed record CloudFileRef(string Source, string Id);

/// <summary>What a file source tells about a file.</summary>
/// <param name="Ref">The file.</param>
/// <param name="Name">Its name with the extension ("Bericht.docx").</param>
/// <param name="Size">Its size in bytes.</param>
/// <param name="ETag">The version a save must name (<see cref="ICloudFiles.SaveAsync"/>): it changes with every new content.</param>
/// <param name="CanWrite">Whether the person may save a new version.</param>
/// <param name="Place">Where it is, for people ("Meine Dateien › Berichte"), or null.</param>
/// <param name="PlaceUrl">The page of that place in the browser (the folder), or null.</param>
public sealed record CloudFileInfo(CloudFileRef Ref, string Name, long Size, string ETag, bool CanWrite, string? Place = null, string? PlaceUrl = null);

/// <summary>
/// Which files of a person a handler asks for (<see cref="ICloudFiles.FilesAsync"/>, since 1.6): its own kinds of files, the ones used last first, or
/// those whose name holds <see cref="Search"/>. A start page of an editor ("Zuletzt verwendet") or its search.
/// </summary>
/// <param name="Extensions">The extensions asked for: lower case, without the dot ("docx"); an empty list finds nothing.</param>
/// <param name="Search">Only names that contain it (case ignored), or null for all.</param>
/// <param name="Limit">At most this many (the host keeps it between 1 and 100).</param>
public sealed record CloudFileQuery(IReadOnlyList<string> Extensions, string? Search = null, int Limit = 20);

/// <summary>A file of a list (<see cref="ICloudFiles.FilesAsync"/>, since 1.6).</summary>
/// <param name="Ref">The file, to open (<see cref="ICloudFiles.OpenUrlAsync"/>).</param>
/// <param name="Name">Its name with the extension.</param>
/// <param name="Size">Its size in bytes.</param>
/// <param name="Modified">When its content changed last.</param>
/// <param name="Opened">When the person opened it last, or null.</param>
/// <param name="Place">Where it is, for people ("Meine Dateien › Berichte"), or null.</param>
public sealed record CloudFileEntry(CloudFileRef Ref, string Name, long Size, DateTimeOffset Modified, DateTimeOffset? Opened = null, string? Place = null)
{
    /// <summary>When the person last had to do with it: opened or changed, whichever is later.</summary>
    public DateTimeOffset LastUsed => Opened is { } opened && opened > Modified ? opened : Modified;
}

/// <summary>
/// Where a new file of a person goes when nothing else is named (<see cref="ICloudFiles.HomeAsync"/>, since 1.6): the top of their own files in the
/// Drive. A handler hands <see cref="Ref"/> to <see cref="ICloudFiles.CreateAsync"/>.
/// </summary>
/// <param name="Ref">The place (a folder of the source) to make the file in.</param>
/// <param name="Name">Its name for people ("Meine Dateien").</param>
/// <param name="Url">Its page in the browser, or null.</param>
public sealed record CloudFilePlace(CloudFileRef Ref, string Name, string? Url = null);

/// <summary>What a file handler can do with a file.</summary>
[Flags]
public enum FileAction
{
    /// <summary>Show it.</summary>
    View = 1,

    /// <summary>Change it and save a new version.</summary>
    Edit = 2,

    /// <summary>Make a new, empty one (<see cref="FileHandler.NewLabel"/>, <see cref="FileHandler.NewExtension"/>).</summary>
    Create = 4,
}

/// <summary>
/// A kind of file a module opens (<see cref="ICloudModule.FileHandlers"/>). The host lists it where a file of one of its <see cref="Extensions"/> is
/// shown ("Öffnen in …"), and a click opens <see cref="OpenPath"/> of the module with <c>?file=</c> and a token for the file
/// (<see cref="ICloudFiles.Resolve"/>). The start refuses a handler that is not well-formed (see the parameters).
/// </summary>
/// <param name="Id">Unique among all modules, starting with the module's app id and a dot ("office.text").</param>
/// <param name="Label">What the person reads in the menu ("Texte"; German like the pages).</param>
/// <param name="Extensions">The extensions it opens: lower case, without the dot ("docx", "odt"); at least one.</param>
/// <param name="Actions">What it can do with them (<see cref="FileAction.View"/> at least).</param>
/// <param name="OpenPath">Its page that opens a file: under the module's <see cref="ICloudModule.Home"/> ("/Office/Open"), no query.</param>
/// <param name="Icon">An icon of the host's sprite for the menu, or null for the module's <see cref="ICloudModule.Icon"/>.</param>
/// <param name="Rank">The handler with the highest rank opens a file on a click; the others are listed under "Öffnen in". A file source's own view
/// (its preview) counts as 0: a handler that should win a click over it takes more.</param>
/// <param name="NewLabel">With <see cref="FileAction.Create"/>: the entry of the "Neu" menu ("Dokument").</param>
/// <param name="NewExtension">With <see cref="FileAction.Create"/>: the extension of a new file, one of <see cref="Extensions"/>.</param>
public sealed record FileHandler(
    string Id,
    string Label,
    IReadOnlyList<string> Extensions,
    FileAction Actions,
    string OpenPath,
    string? Icon = null,
    int Rank = 0,
    string? NewLabel = null,
    string? NewExtension = null)
{
    /// <summary>True when it opens a file of this name (by its extension, case ignored).</summary>
    public bool Opens(string fileName) => CloudFileNames.Extension(fileName) is { Length: > 0 } extension
                                          && Extensions.Contains(extension, StringComparer.Ordinal);

    /// <summary>True when it can do <paramref name="action"/>.</summary>
    public bool Can(FileAction action) => (Actions & action) == action;
}

/// <summary>
/// The files a module offers to the handlers of other modules (the Drive). The host calls it, never a handler: with the person in the browser
/// (<see cref="Actor"/> without a device), after it checked that the offering app is switched on. The source checks its own rights on every call and
/// answers a file the person may not see like a missing one. Made by <see cref="ICloudModule.FileSource"/> on the request's services.
/// </summary>
public interface ICloudFileSource
{
    /// <summary>What it tells about the file, or null when it does not exist or the person may not see it.</summary>
    Task<CloudFileInfo?> InfoAsync(Actor actor, string id, CancellationToken ct);

    /// <summary>The current content, or null (like <see cref="InfoAsync"/>). The caller disposes it.</summary>
    Task<Stream?> OpenReadAsync(Actor actor, string id, CancellationToken ct);

    /// <summary>
    /// Saves <paramref name="content"/> as the new version of the file, only when its version is still <paramref name="ifMatch"/>
    /// (<see cref="CloudFileInfo.ETag"/>); else <see cref="CloudFileSave.Changed"/> with the file as it is now. <paramref name="app"/> is the app of the
    /// handler that saves (kept with the version, like the app of a device).
    /// </summary>
    Task<CloudFileSave> SaveAsync(Actor actor, string id, Stream content, string ifMatch, string app, CancellationToken ct);

    /// <summary>
    /// Makes a new file named <paramref name="name"/> at <paramref name="placeId"/>: into it when it is a folder, next to it when it is a file. A name that
    /// is taken there gets a free one ("Bericht (2).docx"). <paramref name="app"/> as in <see cref="SaveAsync"/>.
    /// </summary>
    Task<CloudFileSave> CreateAsync(Actor actor, string placeId, string name, Stream content, string app, CancellationToken ct);

    /// <summary>
    /// The person's files of <see cref="CloudFileQuery.Extensions"/> (no folders, nothing in a trash), the ones used last first
    /// (<see cref="CloudFileEntry.LastUsed"/>), at most <see cref="CloudFileQuery.Limit"/>; only those the person may see. Empty by default. Since 1.6.
    /// </summary>
    Task<IReadOnlyList<CloudFileEntry>> FilesAsync(Actor actor, CloudFileQuery query, CancellationToken ct) => Task.FromResult<IReadOnlyList<CloudFileEntry>>([]);

    /// <summary>
    /// Where a new file of the person goes (<see cref="CreateAsync"/> takes the id of its <see cref="CloudFilePlace.Ref"/> as the place): the top of their
    /// own files. Asking makes nothing; making a file there may make what it needs (the person's drive). Null by default. Since 1.6.
    /// </summary>
    Task<CloudFilePlace?> HomeAsync(Actor actor, CancellationToken ct) => Task.FromResult<CloudFilePlace?>(null);
}

/// <summary>The answer of saving a file: the file as saved, or why not.</summary>
/// <param name="Saved">The file after the save (with its new <see cref="CloudFileInfo.ETag"/>); null when it was not saved.</param>
/// <param name="Current">With <see cref="IsConflict"/>: the file as it is now (someone saved in between).</param>
/// <param name="Error">What is wrong, worded for the person (German): no room left, no right to write, a name that is not allowed …</param>
/// <param name="NotFound">The file (or the place) does not exist or the person may not see it.</param>
public sealed record CloudFileSave(CloudFileInfo? Saved, CloudFileInfo? Current = null, string? Error = null, bool NotFound = false)
{
    /// <summary>True when it was saved.</summary>
    public bool Ok => Saved is not null;

    /// <summary>True when the file changed since the version the save named.</summary>
    public bool IsConflict => Saved is null && Current is not null;

    /// <summary>Saved.</summary>
    public static CloudFileSave Success(CloudFileInfo saved) => new(saved);

    /// <summary>Not saved: the file changed meanwhile; this is it now.</summary>
    public static CloudFileSave Changed(CloudFileInfo current) => new(null, current);

    /// <summary>Not saved, for this reason (German).</summary>
    public static CloudFileSave Fail(string error) => new(null, null, error);

    /// <summary>Not saved: no such file, or the person may not see it.</summary>
    public static CloudFileSave Missing() => new(null, null, null, true);
}

/// <summary>
/// The files of other modules as a handler sees them, and the handlers as a file source sees them: a host service (scoped). Only for the person in the
/// browser: an actor of a device is refused (<see cref="NotAllowedException"/>; a device reaches another app's files through that module's grant). The
/// switch of the apps holds: a source or a handler whose app is off is not there.
/// </summary>
public interface ICloudFiles
{
    /// <summary>
    /// The handlers of the installed, switched-on modules that open a file of this name and can do <paramref name="action"/>, the default first
    /// (<see cref="FileHandler.Rank"/>, then the order of the modules).
    /// </summary>
    Task<IReadOnlyList<FileHandler>> HandlersForAsync(string fileName, FileAction action = FileAction.View, CancellationToken ct = default);

    /// <summary>The handlers that make new files (<see cref="FileAction.Create"/>), for a "Neu" menu.</summary>
    Task<IReadOnlyList<FileHandler>> CreatorsAsync(CancellationToken ct = default);

    /// <summary>
    /// The address that opens <paramref name="file"/> in the handler <paramref name="handlerId"/> (the default one when null): its
    /// <see cref="FileHandler.OpenPath"/> with <c>?file=</c> and a token bound to the person, the file and the handler, valid for 12 hours. Null when no
    /// handler opens the file.
    /// </summary>
    Task<string?> OpenUrlAsync(Actor actor, CloudFileRef file, string fileName, string? handlerId = null, CancellationToken ct = default);

    /// <summary>
    /// The file a token of <see cref="OpenUrlAsync"/> names, when it is valid for this person and for a handler of <paramref name="app"/> (the module
    /// that reads its <c>?file=</c>); null otherwise (expired, another person, another module, forged).
    /// </summary>
    CloudFileRef? Resolve(string? token, Actor actor, string app);

    /// <summary>What the source tells about the file, or null.</summary>
    Task<CloudFileInfo?> InfoAsync(Actor actor, CloudFileRef file, CancellationToken ct = default);

    /// <summary>The current content of the file, or null. The caller disposes it.</summary>
    Task<Stream?> OpenReadAsync(Actor actor, CloudFileRef file, CancellationToken ct = default);

    /// <summary>Saves a new version when the file is still at <paramref name="ifMatch"/> (<see cref="ICloudFileSource.SaveAsync"/>); <paramref name="app"/> is the handler's app.</summary>
    Task<CloudFileSave> SaveAsync(Actor actor, CloudFileRef file, Stream content, string ifMatch, string app, CancellationToken ct = default);

    /// <summary>Makes a new file next to <paramref name="nextTo"/> or in that folder (<see cref="ICloudFileSource.CreateAsync"/>): "Als Kopie speichern", a new document.</summary>
    Task<CloudFileSave> CreateAsync(Actor actor, CloudFileRef nextTo, string name, Stream content, string app, CancellationToken ct = default);

    /// <summary>
    /// The person's files of the kinds asked for from every source whose app is on (<see cref="ICloudFileSource.FilesAsync"/>), the ones used last first,
    /// at most <see cref="CloudFileQuery.Limit"/>. The browser only, like the others. Since 1.6 (empty in a host of before).
    /// </summary>
    Task<IReadOnlyList<CloudFileEntry>> FilesAsync(Actor actor, CloudFileQuery query, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<CloudFileEntry>>([]);

    /// <summary>
    /// Where a new file of the person goes: <see cref="ICloudFileSource.HomeAsync"/> of the first source whose app is on and that has one. Hand its
    /// <see cref="CloudFilePlace.Ref"/> to <see cref="CreateAsync"/>. Null when there is none (the Drive is off). Since 1.6 (null in a host of before).
    /// </summary>
    Task<CloudFilePlace?> HomeAsync(Actor actor, CancellationToken ct = default) => Task.FromResult<CloudFilePlace?>(null);
}

/// <summary>The rules of file names the handlers and the host share.</summary>
public static class CloudFileNames
{
    /// <summary>The extension of a name: lower case, without the dot; empty when it has none ("Makefile", ".hidden" has "hidden").</summary>
    public static string Extension(string? fileName)
    {
        var name = fileName ?? string.Empty;
        var dot = name.LastIndexOf('.');
        return dot < 0 || dot == name.Length - 1 ? string.Empty : name[(dot + 1)..].ToLowerInvariant();
    }
}
